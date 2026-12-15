'use strict';

const bookmarkSync = {folder:'', note:'', pending:null, edited:false, checked:false};
let syncTimer;
function bindBookmarkSync(){
    $('sync-connect').onclick=()=>startBookmarkSync('connect');
    $('sync-now').onclick=()=>startBookmarkSync('sync');
    $('sync-stop').onclick=()=>startBookmarkSync('disconnect');
    drawBookmarkSync();
    if(!active.hidden)startBookmarkSync('status');
}

function drawBookmarkSync(){
    if(!$('sync-status'))return;
    const {folder,note,pending,checked}=bookmarkSync;
    const busy=!!pending||!checked||active.hidden;
    $('sync-connect').hidden=!!folder&&!active.hidden;
    $('sync-connect').disabled=busy;
    for(const id of ['sync-now','sync-stop']){
        $(id).hidden=!folder||active.hidden;
        $(id).disabled=busy;
    }
    const info=pending && pending.action!=='status'?'Working…':note;
    $('sync-status').textContent=active.hidden?'Open a regular tab to manage sync.':
        [folder,info].filter(Boolean).join(' · ')||(checked?'Off':'Checking…');
}

function checkBookmarkSync(){
    if(active.hidden||bookmarkSync.pending)return;
    if(!bookmarkSync.checked)startBookmarkSync('status');
    else if(bookmarkSync.folder&&!syncTimer)startBookmarkSync('sync');
    else if(bookmarkSync.edited)bookmarkEdited();
}

function bookmarkEdited(){
    const s=bookmarkSync;
    if(!s.folder)return;
    s.edited=true;
    clearTimeout(syncTimer);
    syncTimer=setTimeout(syncOnTimer,750);
}

function syncOnTimer(){
    syncTimer=null;
    startBookmarkSync('sync');
}

function startBookmarkSync(action){
    const s=bookmarkSync;
    if(active.hidden||s.pending)return;
    let items, source;
    if(action==='sync'||action==='connect'){
        try{
            source=JSON.parse(localStorage.getItem('bookmarks')||'[]');
            // Sync shares only titles and links. Folder names stay on this device.
            items=profileLinks(source).map(({url,title})=>({title,url}));
            if(items.length>10000||JSON.stringify(items).length>4000000)throw new Error();
        }catch{
            s.note='Check your bookmarks. Sync supports up to 10,000 links and 4 MB.';
            drawBookmarkSync();
            return;
        }
    }
    clearTimeout(syncTimer);
    s.pending={action,source,items};
    drawBookmarkSync();
    send('bookmarkSync',{field:action,items,bookmarks:s.edited});
}

// Other windows can edit localStorage during a folder read. Keep those changes
// while applying remote updates and never interpret shared text as markup.
function mergeSyncedBookmarks({source,items},incoming){
    const latest=JSON.parse(localStorage.getItem('bookmarks')||'[]');
    const original=new Map(items.map(b=>[b.url,b.title]));
    const changed=JSON.stringify(source)!==JSON.stringify(latest);
    const next=profileLinks(incoming);
    if(changed){
        const current=new Map(profileLinks(latest).map(b=>[b.url,b]));
        for(let i=next.length-1;i>=0;i--){
            const url=next[i].url, b=current.get(url);
            if(!b&&original.has(url))next.splice(i,1);
            else if(b&&b.title!==original.get(url))next[i]=b;
        }
        next.push(...profileLinks([...current.values()].filter(b=>!original.has(b.url)||original.get(b.url)!==b.title),next));
    }
    const extra=latest.filter(b=>!profileUrl(b.url));
    // Preserve local titles and unshareable URLs even when sync has trimmed a title.
    const local=new Map(latest.map(b=>[profileUrl(b.url),b]));
    for(let i=0;i<next.length;i++){
        const b=local.get(next[i].url);
        if(b&&profileLinks([b])[0]?.title===next[i].title)next[i]=b;
        else if(b?.folder)next[i]={...next[i],folder:b.folder};
    }
    next.push(...extra);
    if(JSON.stringify(next)!==JSON.stringify(latest)){
        localStorage.setItem('bookmarks',JSON.stringify(next));
        bookmarks=next;
        mark();
        if(pane==='bookmarks')refreshBookmarkResults();
    }
    return changed;
}

function receiveBookmarkSync(m){
    const s=bookmarkSync, request=s.pending;
    if(!request)return;
    s.pending=null;
    if(m.skipped){
        s.checked=false;
        drawBookmarkSync();
        checkBookmarkSync();
        return;
    }
    s.checked=true;
    const previous=s.folder;
    if(m.path!==null)s.folder=m.path;
    if(!s.folder){s.edited=false;s.note=''}
    let retry=false;
    if(m.error)s.note=m.error;
    else if(m.items){
        try{
            s.edited=retry=mergeSyncedBookmarks(request,m.items);
            s.note='Last synced '+new Date().toLocaleTimeString();
        }catch{s.note='Couldn’t save synced bookmarks. Check local storage.'}
    }else if(request.action==='disconnect')s.note='Disconnected. Your bookmarks and the shared files are still available.';
    drawBookmarkSync();
    clearTimeout(syncTimer);
    if(s.folder){
        const immediate=retry||(!previous&&request.action==='status')||(request.action==='status'&&s.edited);
        syncTimer=setTimeout(syncOnTimer,immediate?0:60000);
    }
}
