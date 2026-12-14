'use strict';

// Run with node Tests/ExtensionUpdatesUI.cjs. No store, browser or user profile needed.
const assert=require('node:assert/strict');
const fs=require('node:fs'), path=require('node:path'), vm=require('node:vm');
const source=file=>fs.readFileSync(path.join(__dirname,'..',file),'utf8');
const script=new vm.Script(source('UI/extension-updates.js'),{filename:'extension-updates.js'});
assert.ok(source('Browser.cs').includes('case "extension-updates.js":'));
assert.ok(source('UI/index.html').includes('src="extension-updates.js"'));
const id='a'.repeat(32), minute=60000, hour=60*minute;

function fixture(storage=new Map()){
    let now=Date.UTC(2026,11,14), ready, mounted=false;
    const commands=[],toasts=[],timers=[],check={},toggle={},status={},review={dataset:{review:id}};
    const controls={'extension-check':check,'extension-update-status':status,addons:{
        querySelectorAll(selector){assert.equal(selector,'[data-review]');return [review]}
    }};
    const env=vm.createContext({
        active:{hidden:false,id:1},state:{extensionsReady:true},prefs:{extensionUpdates:true},
        extensionList:[{id,store:true,enabled:true}],storeBusy:'',
        Date:class extends Date {
            constructor(...args){super(...(args.length?args:[now]))}
            static now(){return now}
        },
        document:{
            addEventListener(type,fn){assert.equal(type,'DOMContentLoaded');ready=fn},
            querySelector(selector){assert.equal(selector,'[data-pref=extensionUpdates]');return toggle}
        },
        $:key=>mounted?controls[key]:null,
        setTimeout:(fn,ms)=>timers.push({fn,at:now+ms}),
        setInterval:(fn,ms)=>timers.push({fn,at:now+ms,period:ms}),
        send(cmd,{field,value}){assert.equal(cmd,'extensionUpdates');commands.push([field,value])},
        read:(key,fallback)=>storage.get(key)??fallback,
        save(key,value){storage.set(key,value);return true},
        toast:text=>toasts.push(text)
    });
    script.runInContext(env);
    ready();
    return {
        env,commands,storage,toasts,check,toggle,status,review,now:()=>now,
        open(){mounted=true;env.bindExtensionUpdates()},
        result:env.extensionCheckResult,
        preference(on){env.prefs.extensionUpdates=on;env.extensionUpdatePreference()},
        tick(ms){
            const end=now+ms;
            while(timers.length){
                timers.sort((a,b)=>a.at-b.at);
                if(timers[0].at>end)break;
                const t=timers.shift();
                now=t.at;
                if(t.period)timers.push({...t,at:now+t.period});
                t.fn();
            }
            now=end;
        }
    };
}

// Background checks work before settings opens, without querying missing controls.
const first=fixture(), second=fixture(first.storage);
first.tick(17999);
assert.equal(first.commands.length,0);
first.tick(1);
assert.deepEqual(first.commands,[['auto',undefined]]);
assert.equal(first.storage.get('extensionAttempt'),first.now());
second.tick(18000);
assert.equal(second.commands.length,0,'shared attempt blocks a second window');
first.result({action:'auto',checkedCount:2,updated:1,review:1});
assert.equal(first.storage.get('extensionLastCheck'),first.now());
assert.equal(first.storage.get('extensionsChanged'),first.now());
assert.match(first.toasts[0],/Updated 1.*1 awaiting review/);
second.open();
assert.match(second.status.textContent,/Last checked/);
first.tick(6*hour-1);
first.env.checkExtensions('auto');
assert.equal(first.commands.length,1);
first.tick(1);
first.env.checkExtensions('auto');
assert.equal(first.commands.length,2,'six hours since successful check');

// Unavailable, private and disabled states never trigger a background request.
for(const muted of [
    e=>e.active.hidden=true,e=>e.active.id=0,e=>e.state.privateWindow=true,e=>e.state.full=true,
    e=>e.state.extensionsReady=false,e=>e.storeBusy=id,e=>e.prefs.extensionUpdates=false,
    e=>e.extensionList=[],e=>e.extensionList=[{enabled:true,store:false},{enabled:false,store:true}]
]){
    const f=fixture();
    muted(f.env);f.open();f.tick(15*minute);
    if(!f.env.state.extensionsReady||f.env.active.hidden||f.env.state.privateWindow||f.env.storeBusy){
        assert.ok(f.review.disabled&&f.check.disabled);
        f.check.onclick();f.review.onclick();
    }
    assert.equal(f.commands.length,0);
    assert.equal(f.storage.size,0);
}
const deferred=fixture();
deferred.env.state.full=true;
deferred.tick(15*minute-1);
deferred.env.state.full=false;
assert.equal(deferred.commands.length,0);
deferred.tick(1);
assert.deepEqual(deferred.commands,[['auto',undefined]],'retry on the next periodic check after leaving fullscreen');
deferred.env.state.full=true;
deferred.result({action:'auto',checkedCount:1,updated:1});
assert.equal(deferred.toasts.length,0);

const retry=fixture();
retry.open();retry.tick(18000);
retry.result({action:'auto',checkedCount:2,updated:1,failed:1});
assert.equal(retry.storage.has('extensionLastCheck'),false);
assert.match(retry.status.textContent,/Try again/);
retry.tick(5*minute-1);retry.env.checkExtensions('auto');
assert.equal(retry.commands.length,1);
retry.tick(1);retry.env.checkExtensions('auto');
assert.equal(retry.commands.length,2);
retry.preference(false);
assert.equal(retry.commands.at(-1)[0],'cancel');
retry.result({action:'auto',paused:true});
assert.match(retry.status.textContent,/paused/i);
retry.tick(15*minute);
assert.equal(retry.commands.length,3);
retry.preference(true);retry.tick(499);
assert.equal(retry.commands.length,3);
retry.tick(1);
assert.equal(retry.commands.at(-1)[0],'auto');
retry.env.active.hidden=true;
retry.result({action:'auto',checkedCount:1,review:1});
assert.equal(retry.toasts.length,1,'no toast after switching to a private tab');
assert.ok(retry.toggle.disabled&&retry.check.disabled);

// Manual checks and individual permission reviews stay available with auto off.
const manual=fixture();
manual.open();manual.preference(false);manual.check.onclick();
manual.result({action:'check',busy:true});
manual.check.onclick();manual.review.onclick();manual.preference(false);
assert.deepEqual(manual.commands,[['check',undefined]]);
assert.ok(manual.check.disabled&&manual.review.disabled);
manual.result({action:'check',checkedCount:1,review:1});
assert.ok(!manual.check.disabled&&!manual.review.disabled);
const last=manual.storage.get('extensionLastCheck');
manual.tick(minute);manual.review.onclick();
assert.deepEqual(manual.commands.at(-1),['review',id]);
manual.result({action:'review',checkedCount:1,updated:1});
assert.equal(manual.storage.get('extensionLastCheck'),last,'one review cannot postpone a full check');
manual.check.onclick();
manual.result({action:'check',checkedCount:0});
assert.match(manual.status.textContent,/No enabled store extensions/);
assert.equal(manual.storage.get('extensionLastCheck'),last);
console.log('Passed extension update timers, retries, shared cooldown, review, opt-out and private tab checks.');
