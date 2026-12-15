
'use strict';
let editingTarget, contextSequence=0, pendingContext=0;
function dismissContext(){
    if(!pendingContext)return false;
    pendingContext=0;
    send('dismissContext');
    return true;
}
// Only the trusted interface sends these signals. The host separately watches
// for focus moving to a site, another browser window, or another application.
document.addEventListener('pointerdown',dismissContext,true);
document.addEventListener('wheel',dismissContext,{capture:true,passive:true});
document.addEventListener('keydown',e=>{
    if(e.key==='Escape'&&dismissContext()){
        e.preventDefault();
        e.stopImmediatePropagation();
    }
},true);
function displayAddress(url){
    if(!url||prefs.fullurl) return url||'';
    return url.replace(/^https:\/\//,'').replace(/^([^/?#]+)\/$/,'$1');
}
document.addEventListener('contextmenu',e=>{
    e.preventDefault();
    const field=e.target.closest('input:not([type=range]):not([type=checkbox]),textarea');
    const tab=e.target.closest('[data-tab]');
    const arrow=e.target.closest('#back,#forward');
    if(arrow&&(arrow.disabled||pane==='settings'||document.body.classList.contains('downloads-wide')))return;
    if(!field&&!tab&&!e.target.closest('#start,#toolbar,#titlebar,#rail'))return;
    const input=field||(!tab&&e.target.closest('#address')?$('url'):null);
    const data={x:Math.round(e.clientX*devicePixelRatio),y:Math.round(e.clientY*devicePixelRatio),light:prefs.light,showFull:!!prefs.fullurl};
    if(input){
        if(document.activeElement!==input){input.focus();if(input===$('url'))input.select()}
        const start=input.selectionStart??0,end=input.selectionEnd??start;
        editingTarget={input,start,end};
        Object.assign(data,{field:input.id||'text',selection:input.value.slice(start,end),value:input.value,undo:document.queryCommandEnabled('undo')});
    }else if(arrow){data.field=arrow.id;data.id=active.id}
    else if(tab){data.field='tab';data.id=+tab.dataset.tab}
    else data.field='start';
    pendingContext=++contextSequence;
    send('context',{...data,index:pendingContext});
});
document.addEventListener('keydown',e=>{
    if(e.ctrlKey&&e.shiftKey&&e.code==='KeyC'&&(e.target===$('url')||e.target===$('search'))){
        e.preventDefault();
        const el=e.target;send('copyClean',{value:el.value.slice(el.selectionStart,el.selectionEnd)||el.value});
    }
});
function editText(action,text){
    if(action==='go'){go(text);return}
    if(action==='engines'||action==='emoji'){show(action);return}
    if(action==='fullurl'){
        change('fullurl',!prefs.fullurl);$('url').blur();
        $('url').value=displayAddress(currentAddress());
        toast(prefs.fullurl?'Full URLs enabled':'Compact URLs enabled');
        return;
    }
    if(!editingTarget?.input.isConnected)return;
    const {input,start,end}=editingTarget;
    input.focus();input.setSelectionRange(start,end);
    if(action==='select')input.select();
    if(action==='insert')document.execCommand('insertText',false,text);
    if(action==='delete'&&end>start)document.execCommand('delete');
    if(action==='undo')document.execCommand('undo');
}
function emojiPicker(box){
    const emojis="😀 😃 😄 😁 😆 🥹 😂 🤣 🥰 😍 🤩 😘 😊 😉 🙃 🥳 😇 😎 🤓 🧐 😤 😭 🤯 🫠 🫡 🤫 🫣 🤔 😅 😴 🙄 🤗 😱 💀 👻 🤖 👽 😸 👍 👎 👋 🙌 ✌️ 🤝 👌 🙏 💪 🤞 💙 💜 🩷 ❤️ 🖤 💚 🥶 💯 ✨ ⚡ 🔥 ⭐ 🌙 ☀️ 🦊 🐱 🐶 🐉 🌍 🌊 🎉 🎵 🏆 🎮 💻 📸 🚀 🛸 ✅ ❌ 💎 💡";
    box.innerHTML=`<div class="emojis">${emojis.split(' ').map(x=>`<button>${x}</button>`).join('')}</div><p>Use Windows + period for more emoji.</p>`;
    for(const b of box.querySelectorAll('button'))b.onclick=()=>{show('');editText('insert',b.textContent)};
}
function restoreStart(){
    if(state.privateWindow||active.hidden||active.url||state.tabs.length>1)return;
    if(typeof requestRecovery==='function')requestRecovery();
    else restoreNormalStart(false);
}
function restoreNormalStart(live){
    if(state.privateWindow||active.hidden||active.url||state.tabs.length>1)return;
    if(prefs.startup==='url'&&/^https?:\/\//.test(prefs.startUrl||''))go(prefs.startUrl);
    if(prefs.saveHistory&&!live&&prefs.startup==='resume'){
        const stored=read('session',[]);
        if(!Array.isArray(stored))return;
        const previous=stored.filter(x=>typeof x==='string'&&x.length<8192&&/^https?:\/\//.test(x)).slice(0,24);
        const index=read('sessionIndex',0);
        const pins=read('sessionPins',0);
        const pinned=Number.isInteger(pins)&&pins>0&&pins<=previous.length?{pinnedCount:pins}:{};
        if(previous.length)send('restore',{links:previous,index:Number.isInteger(index)&&index>=0&&index<previous.length?index:0,...pinned});
    }
}
let lastRegularId=0;
function saveSession(){
    if(state.privateWindow||!active.id)return;
    if(!prefs.saveHistory||prefs.startup!=='resume'){
        clearSession();
        return;
    }
    const regular=state.tabs.filter(t=>!t.hidden&&t.url&&t.url.length<8192);
    if(!active.hidden&&active.url)lastRegularId=active.id;
    let selected=regular.findIndex(t=>t.id===lastRegularId);
    if(selected<0){
        const previous=read('session',[]),index=read('sessionIndex',0);
        const url=previous?.[index];
        selected=regular.findIndex(t=>t.url===url);
        if(selected<0)selected=0;
        lastRegularId=regular[selected]?.id||0;
    }
    // Reserve a slot for the selected page even beyond the 24-page limit.
    const keep=Math.min(23,regular.filter(t=>t.pinned).length);
    const offset=Math.max(keep,selected-23+keep);
    const pages=regular.slice(0,keep).concat(regular.slice(offset,offset+24-keep));
    if(save('session',pages.map(t=>t.url))){
        save('sessionIndex',Math.max(0,pages.indexOf(regular[selected])));
        const count=pages.filter(t=>t.pinned).length;
        if(count)save('sessionPins',count);
        else localStorage.removeItem('sessionPins');
    }
}
function clearSession(){
    lastRegularId=0;
    localStorage.removeItem('session');
    localStorage.removeItem('sessionIndex');
    localStorage.removeItem('sessionPins');
}
// A late title change must never recreate a cleared visit or reorder history.
window.chrome.webview.addEventListener('message',({data:m})=>{
    if(m.kind!=='visitTitle'||!prefs.saveHistory)return;
    const visit=recentVisits.find(h=>h.url===m.url);
    if(!visit||visit.title===m.title)return;
    visit.title=m.title;
    save('history',recentVisits);
    if(pane==='history'&&!active.hidden)drawResults();
});
window.addEventListener('storage',e=>{
    if(e.key==='preferences'){
        Object.assign(prefs,read('preferences',{}));
        chromePrefs();send('memory',{index:prefs.memory});
        if(pane==='settings')syncSettings();
        if(pane==='history'&&!active.hidden)drawResults();
    }
    if(e.key==='bookmarks'){
        bookmarks=read('bookmarks',[]);
        mark();
        if(pane==='bookmarks')refreshBookmarkResults();
    }
    if(e.key==='history'||e.key==='importedHistory'){
        recentVisits=read('history',[]);
        importedVisits=read('importedHistory',[]);
        historyLog=combineVisits(recentVisits,importedVisits);
        if(pane==='history'&&!active.hidden)drawPane();
    }
    if(e.key==='shortcuts'){shortcuts=read('shortcuts',[]);drawLinks()}
});

