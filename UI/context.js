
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
    if(!field&&!tab&&!e.target.closest('#start,#toolbar,#titlebar,#rail'))return;
    const input=field||(!tab&&e.target.closest('#address')?$('url'):null);
    const data={x:Math.round(e.clientX*devicePixelRatio),y:Math.round(e.clientY*devicePixelRatio),light:prefs.light,showFull:!!prefs.fullurl};
    if(input){
        if(document.activeElement!==input){input.focus();if(input===$('url'))input.select()}
        const start=input.selectionStart??0,end=input.selectionEnd??start;
        editingTarget={input,start,end};
        Object.assign(data,{field:input.id||'text',selection:input.value.slice(start,end),value:input.value,undo:document.queryCommandEnabled('undo')});
    }else if(tab){data.field='tab';data.id=+tab.dataset.tab}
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
        if(previous.length) send('restore',{links:previous});
    }
}
function saveSession(){
    if(state.privateWindow||!active.id)return;
    const urls=state.tabs.filter(t=>!t.hidden&&t.url&&t.url.length<8192).map(t=>t.url);
    if(prefs.saveHistory&&prefs.startup==='resume')save('session',urls.slice(0,24));
    else if(localStorage.getItem('session'))localStorage.removeItem('session');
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

