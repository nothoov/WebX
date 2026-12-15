'use strict';

// Run with node Tests/BookmarkUI.cjs. The host, storage and clock are in memory.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
for(const file of ['profile.js','bookmark-sync.js']){
    assert.ok(fs.readFileSync(path.join(__dirname,'../UI/index.html'),'utf8').includes('src="'+file+'"'));
    assert.ok(fs.readFileSync(path.join(__dirname,'../Browser.cs'),'utf8').includes('case "'+file+'":'));
}
const folder = 'C:\\Fixture';
const link = title => ({title, url:'https://example.test/'+title});
const a = link('first'), b = link('second'), c = link('third'), d = link('fourth');

function fixture(rows, hidden = false) {
    const timers = new Map(), sent = [], controls = {};
    for (const id of ['connect','now','stop','status']) {
        controls[id] = {set innerHTML(value) { assert.fail('Sync must use plain text'); }};
    }
    let stored = JSON.stringify(rows), refreshes = 0;
    const env = vm.createContext({
        URL, active:{hidden}, pane:'bookmarks', bookmarks:rows,
        $: id => controls[id.slice(5)],
        mark() {}, refreshBookmarkResults() { refreshes++; },
        localStorage:{
            getItem(key) { assert.equal(key,'bookmarks'); return stored; },
            setItem(key,value) { assert.equal(key,'bookmarks'); stored = value; }
        },
        setTimeout(fn,ms) { timers.set(fn,ms); return fn; },
        clearTimeout(fn) { timers.delete(fn); },
        send(cmd,data) {
            assert.equal(cmd,'bookmarkSync');
            sent.push(JSON.parse(JSON.stringify(data)));
        }
    });
    for (const file of ['profile.js','bookmark-sync.js']) {
        vm.runInContext(fs.readFileSync(path.join(__dirname,'../UI',file),'utf8'),env,{filename:file});
    }
    env.bindBookmarkSync();
    return {
        controls, env, sent, timers, rows:()=>JSON.parse(stored), refreshes:()=>refreshes,
        edit(next) {
            env.bookmarks = next;
            env.localStorage.setItem('bookmarks',JSON.stringify(next));
            env.bookmarkEdited();
        },
        reply(items,path = folder,error = '') {
            env.receiveBookmarkSync({items,path,error});
        },
        tick(ms) {
            assert.equal(timers.size,1,'Expected one live timer');
            const [[fn,delay]] = timers;
            assert.equal(delay,ms);
            timers.delete(fn);
            fn();
        }
    };
}

// Only HTTP(S) links leave the device. Unsafe incoming links are discarded.
const local = {url:'file:///local.txt',title:'Local'};
const unsafe = ['javascript:void(0)','data:text/html,test','https://user:pass@example.test/','webx://settings']
    .map(url=>({url,title:'Invalid'}));
const s = fixture([a,b,local]);
assert.equal(s.sent[0].field,'status');
assert.equal(s.controls.connect.disabled,true);
s.reply(null,'');
s.controls.connect.onclick();
assert.equal(s.sent[1].field,'connect');
assert.deepEqual(s.sent[1].items,[a,b]);
s.controls.connect.onclick();
assert.equal(s.sent.length,2);

// A folder read may race with local renames, deletions and additions.
const renamed = {...a,title:'Updated'};
s.edit([renamed,d,local]);
s.reply([a,b,c,c,...unsafe]);
assert.deepEqual(s.rows(),[renamed,c,d,local]);
assert.equal(s.refreshes(),1);
assert.equal(s.controls.connect.hidden,true);
s.tick(0);
assert.equal(s.sent.at(-1).field,'sync');
assert.deepEqual(s.sent.at(-1).items,[renamed,c,d]);
assert.equal(s.sent.at(-1).bookmarks,true);
s.reply([renamed,c,d]);
s.edit([d,local]);
s.edit([d,b,local]);
s.tick(750);
assert.deepEqual(s.sent.at(-1).items,[d,b]);
s.reply(null,null,'<b>Folder unavailable</b>');
assert.match(s.controls.status.textContent,/<b>Folder unavailable<\/b>/);
assert.deepEqual(s.rows(),[d,b,local]);
s.tick(60000);
s.reply([d,b]);
s.controls.now.onclick();
assert.equal(s.sent.at(-1).field,'sync');
s.env.localStorage.setItem = () => { throw new Error('Storage full'); };
s.reply([d,b,c]);
assert.match(s.controls.status.textContent,/storage/i);
assert.deepEqual(s.rows(),[d,b,local]);
s.controls.stop.onclick();
assert.equal(s.sent.at(-1).field,'disconnect');
s.reply(null,'');
assert.equal(s.timers.size,0);
assert.deepEqual(s.rows(),[d,b,local]);

// An existing connection runs on start. Private tabs cannot manage the folder.
const p = fixture([a],true);
p.controls.connect.onclick();
assert.equal(p.controls.connect.disabled,true);
assert.equal(p.sent.length,0);
p.env.active.hidden = false;
p.env.checkBookmarkSync();
assert.equal(p.sent[0].field,'status');
p.reply(null);
p.tick(0);
p.reply([a]);
p.env.active.hidden = true;
p.env.drawBookmarkSync();
assert.ok(!p.controls.status.textContent.includes(folder));
p.tick(60000);
assert.equal(p.sent.length,2);
p.env.active.hidden = false;
p.env.checkBookmarkSync();
assert.equal(p.sent[2].field,'sync');
p.env.checkBookmarkSync();
assert.equal(p.sent.length,3);
p.env.active.hidden=true;
p.env.receiveBookmarkSync({skipped:true});
p.env.active.hidden=false;
p.env.checkBookmarkSync();
assert.equal(p.sent.at(-1).field,'status');
console.log('Passed bookmark sync, concurrent edits, filtering, timers and private tab checks.');

const grouped=fixture([{...a,folder:['Clips','Favorites']}]);
grouped.reply(null,folder);
grouped.tick(0);
assert.deepEqual(grouped.sent.at(-1).items,[a]);
grouped.reply([renamed]);
assert.deepEqual(grouped.rows(),[{...renamed,folder:['Clips','Favorites']}]);
console.log('Passed local folder privacy and synced bookmark rename.');
