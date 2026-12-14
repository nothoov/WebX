'use strict';

// Exercise the trusted shell with simulated native extension messages.
const assert=require('node:assert/strict');
const fs=require('node:fs'), path=require('node:path'), vm=require('node:vm');
const source=file=>fs.readFileSync(path.join(__dirname,'..',file),'utf8');
assert.ok(source('Browser.cs').includes('case "extensions.js":'));
assert.ok(source('UI/index.html').includes('src="extensions.js"'));
const nodes={},commands=[],storage=new Map(),listeners={};
function node(){
    return {children:[],setAttribute(){},append(child){this.children.push(child)},replaceChildren(){this.children=[]},
        getBoundingClientRect(){return {right:400,bottom:80}}};
}
for(const name of ['pinned-addons','store-install','extension-menu'])nodes[name]=node();
const id='a'.repeat(32), ext={id,name:'Example',enabled:true,popup:true,icon:'iVBORw0KGgo='};
const env=vm.createContext({
    refreshExtensionUpdates() {},
    window:{addEventListener:(event,handler)=>{listeners[event]=handler}},document:{createElement:node},
    active:{id:12,hidden:false},state:{extensionsReady:true,storeId:null},pane:'',devicePixelRatio:1.5,
    $:id=>nodes[id],read:(key,fallback)=>storage.get(key)??fallback,
    save:(key,value)=>{storage.set(key,value);return true},
    send:(cmd,data)=>commands.push({cmd,...data}),esc:s=>String(s).replaceAll('<','&lt;'),
    navigateSettings:url=>commands.push({url}),go:(url,tab)=>commands.push({url,tab})
});
vm.runInContext(source('UI/extensions.js'),env);
env.syncExtensionBar(true);
assert.deepEqual(commands.pop(),{cmd:'extensions',field:'toolbar'});
const bar=nodes['pinned-addons'], add=nodes['store-install'];
assert.ok(add.hidden && bar.hidden && !nodes['extension-menu'].hidden);
env.openExtensionStore();
assert.deepEqual(commands.pop(),{url:'https://chromewebstore.google.com/category/extensions',tab:true});
env.state.storeId=id;
env.syncExtensionBar(false);
assert.equal(add.hidden,false);
assert.equal(add.textContent,'Add to WebX');
add.onclick();
assert.deepEqual(commands.pop(),{cmd:'extensions',id:12,field:'store',value:id});
env.storeProgress(id);
add.onclick();
assert.equal(commands.pop().field,'cancelStore');
env.storeProgress('');
env.updateExtensionList([ext],'store');
assert.equal(add.textContent,'Reinstall');
assert.equal(bar.children.length,1);
assert.ok(bar.children[0].innerHTML.includes('data:image/png;base64,'));
bar.children[0].onclick();
assert.deepEqual(commands.pop(),{cmd:'extensions',id:12,field:'popup',value:id,x:600,y:129});
storage.set('unpinnedExtensions',[id]);
listeners.storage({key:'unpinnedExtensions'});
assert.ok(bar.hidden);
storage.set('unpinnedExtensions',[]);
listeners.storage({key:'unpinnedExtensions'});
assert.equal(bar.children.length,1);
env.active.hidden=true;
env.syncExtensionBar(true);
assert.ok(bar.hidden&&add.hidden&&nodes['extension-menu'].hidden);
env.active.hidden=false;
env.state.storeId=null;
env.syncExtensionBar(true);
assert.equal(bar.hidden,false);
env.updateExtensionList([{...ext,enabled:false}],'disable');
assert.ok(bar.hidden);
env.updateExtensionList([{...ext,popup:false,options:true}],'enable');
bar.children[0].onclick();
assert.equal(commands.pop().field,'options');
env.updateExtensionList([{...ext,popup:false,action:true,options:true}],'list');
bar.children[0].onclick();
assert.deepEqual(commands.pop(),{cmd:'extensions',field:'click',value:id,id:12,x:600,y:129});
env.updateExtensionList([{...ext,popup:false}],'list');
bar.children[0].onclick();
assert.equal(commands.pop().url,'webx://settings/extensions');
env.updateExtensionList([{...ext,reviewVersion:'2.0'}],'list');
assert.match(nodes['extension-menu'].title,/1 update awaiting review/);
env.updateExtensionList([],'remove');
assert.equal(nodes['extension-menu'].title,'Extensions');
assert.ok(bar.hidden);
console.log('Passed extension store, pinning, privacy and toolbar action checks.');
