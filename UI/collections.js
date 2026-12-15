'use strict';

// Keep complete path components, so an imported slash is part of the name.
let openFolder=[],folderTargets=[];
const folderLabel=path=>path?.join(' › ')||'';
const inFolder=(path,base)=>base.every((name,i)=>path?.[i]===name);
const sameFolder=(a=[],b=[])=>a.length===b.length&&inFolder(a,b);
function collectionTabs(){
    const tab=(key,text)=>pane===key?'<button aria-current="page" disabled>'+text+'</button>':
        '<button data-pane="'+key+'">'+text+'</button>';
    return '<div class="collection-tabs">'+tab('bookmarks','Bookmarks')+tab('reading','Reading list')+'</div>';
}
function folderChoices(){
    const paths=new Map();
    const collect=path=>{
        for(let n=path?.length||0;n>0;n--){
            const branch=path.slice(0,n),key=JSON.stringify(branch);
            if(paths.has(key))break;
            paths.set(key,branch);
        }
    };
    for(const path of read('bookmarkFolders',[]))collect(path);
    for(const b of bookmarks)collect(b.folder);
    return [[],...[...paths.values()].sort((a,b)=>folderLabel(a).localeCompare(folderLabel(b)))];
}

function bookmarkFolders(query){
    folderTargets=folderChoices();
    if(!folderTargets.some(path=>sameFolder(path,openFolder)))openFolder=[];
    const tools=$('folder-tools');
    const parent=openFolder.slice(0,-1);
    const back=folderTargets.findIndex(path=>sameFolder(path,parent));
    const action=(id,label,glyph)=>'<button class="btn" id="'+id+'" title="'+label+'" aria-label="'+label+'">'+icon(glyph)+'</button>';
    tools.innerHTML='<div class="folder-crumb">'+
        (openFolder.length?'<button class="btn" data-folder-id="'+back+'" aria-label="Parent folder" title="Parent folder">'+icon('ArrowLeft')+'</button>':'')+
        '<span class="ell" dir="auto" title="'+esc(folderLabel(openFolder))+'">'+esc(openFolder.at(-1)||'All bookmarks')+'</span>'+
        (openFolder.length?action('folder-rename','Rename folder','Pencil'):'')+
        (openFolder.length<24?action('folder-new','New folder','Plus'):'')+
        (openFolder.length&&!bookmarks.some(b=>inFolder(b.folder,openFolder))&&!folderTargets.some(path=>path.length>openFolder.length&&inFolder(path,openFolder))?
            action('folder-delete','Remove empty folder','X'):'')+'</div>';
    if(query)return '';
    let html='';
    for(const [i,path] of folderTargets.entries()){
        if(path.length!==openFolder.length+1||!inFolder(path,openFolder))continue;
        html+='<button class="item folder-row" data-folder-id="'+i+'" title="'+esc(path.at(-1))+'">'+
            icon('FolderOpen')+'<span class="ell" dir="auto">'+esc(path.at(-1))+'</span>'+icon('ChevronRight')+'</button>';
    }
    return html;
}
function openBookmarks(path){
    openFolder=path;
    resultLimit=100;
    $('filter').value='';
    drawResults();
    $('content').scrollTop=0;
    $('filter').focus();
}

function folderForm(rename){
    const box=$('folder-tools');
    box.innerHTML='<form class="bookmark-edit"><label>'+(rename?'Rename folder':'New folder')+
        '<input autocomplete="off" required class="field" maxlength="96"></label>'+
        '<span role="status"></span><div><button type="button" class="secondary">Cancel</button>'+
        '<button class="primary">'+(rename?'Rename':'Create')+'</button></div></form>';
    const form=box.firstChild, input=form.querySelector('input');
    if(rename)input.value=openFolder.at(-1);
    input.select();
    form.querySelector('.secondary').onclick=()=>openBookmarks(openFolder);
    form.onkeydown=e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();openBookmarks(openFolder)}};
    form.onsubmit=e=>{
        e.preventDefault();
        const [name]=cleanFolder([input.value]);
        const next=(rename?openFolder.slice(0,-1):openFolder).concat(name);
        const note=form.querySelector('span');
        if(!name){note.textContent='Enter a folder name.';return}
        if(rename&&sameFolder(next,openFolder)){openBookmarks(openFolder);return}
        if(folderChoices().some(path=>sameFolder(path,next))){note.textContent='That name is already in use.';return}
        const move=path=>rename&&inFolder(path,openFolder)?next.concat(path.slice(openFolder.length)):path;
        const previous=read('bookmarkFolders',[]);
        const folders=previous.map(move);
        if(!folders.some(p=>sameFolder(p,next)))folders.push(next);
        if(!save('bookmarkFolders',folders))return;
        if(rename){
            const list=bookmarks.map(b=>inFolder(b.folder,openFolder)?{...b,folder:move(b.folder)}:b);
            if(!save('bookmarks',list)){save('bookmarkFolders',previous);return}
            bookmarks=list;
            mark();
        }
        openBookmarks(rename?next:openFolder);
        toast(rename?'Folder renamed':'Folder created');
    };
}

function bindBookmarkFolders(){
    const results=$('results');
    for(const b of $('content').querySelectorAll('[data-folder-id]')){
        b.onclick=()=>openBookmarks(folderTargets[+b.dataset.folderId]);
    }
    if($('folder-new'))$('folder-new').onclick=()=>folderForm(false);
    if($('folder-rename'))$('folder-rename').onclick=()=>folderForm(true);
    if($('folder-delete'))$('folder-delete').onclick=()=>{
        const next=read('bookmarkFolders',[]).filter(path=>!sameFolder(path,openFolder));
        if(save('bookmarkFolders',next))openBookmarks(openFolder.slice(0,-1));
    };
    // A drag never exports a page address as plain text. Drops must originate
    // inside this exact list, and can never import a URL from a web page.
    let source,highlighted;
    function reset(){
        source=null;
        highlighted?.classList.remove('book-target');
        highlighted=null;
    }
    results.ondragstart=e=>{
        const link=e.target.closest('.record')?.querySelector('[data-visit]');
        if(!link)return;
        source=bookmarks[+link.dataset.visit];
        e.dataTransfer.effectAllowed='move';
        e.dataTransfer.setData('application/x-webx-bookmark','bookmark');
    };
    results.ondragend=reset;
    for(const host of [results,$('folder-tools')]){
        host.ondragover=e=>{
            if(!source)return;
            highlighted?.classList.remove('book-target');
            highlighted=e.target.closest('[data-folder-id],.record');
            if(!highlighted)return;
            e.preventDefault();
            highlighted.classList.add('book-target');
            e.dataTransfer.dropEffect='move';
        };
        host.ondrop=e=>{
            if(!source)return;
            e.preventDefault();
            const target=e.target.closest('[data-folder-id],.record');
            const link=source;
            reset();
            if(!target||!bookmarks.includes(link))return;
            const destination=target.querySelector('[data-visit]');
            const before=destination?bookmarks[+destination.dataset.visit]:null;
            if(link===before)return;
            const folder=before?(before.folder||[]):folderTargets[+target.dataset.folderId];
            if(!folder)return;
            const list=bookmarks.slice();
            const index=before?list.indexOf(before):list.length;
            list.splice(list.indexOf(link),1);
            const moved={title:link.title,url:link.url};
            if(folder.length)moved.folder=folder;
            list.splice(index,0,moved);
            if(!save('bookmarks',list))return;
            bookmarks=list;
            mark();
            drawResults();
            if(!sameFolder(folder,link.folder))toast('Moved to '+(folder.at(-1)||'All bookmarks'));
        };
    }
}
window.addEventListener('storage',e=>{
    if(e.key==='bookmarkFolders'&&pane==='bookmarks')refreshBookmarkResults();
});

// The reading list is deliberately separate from bookmarks and sync. Only
// manually saved regular pages are sampled, and only with history enabled.
function readingRows(){
    return read('readingList',[]);
}
function readingPercent(row){
    return row.done?100:row.percent||0;
}
function saveReading(rows){
    if(!save('readingList',rows))return;
    if(pane==='reading')drawReadingList($('content'));
    refreshReading();
}
let readingSample=null,readingTimer,readingJump,lastReadingState='';
function trackReading(){
    const key=[active.id,active.busy,active.hidden,prefs.saveHistory,active.url].join('|');
    if(lastReadingState===key)return;
    lastReadingState=key;
    if(pane==='reading')drawReadingList($('content'));
    if(readingJump?.id!==active.id)readingJump=null;
    scheduleReading();
}
function scheduleReading(){
    const url=profileUrl(active.url);
    const available=url&&active.id&&!active.hidden&&!state.privateWindow&&!active.busy&&prefs.saveHistory;
    if(available&&readingSample?.url===url&&readingSample.id===active.id)return;
    clearTimeout(readingTimer);
    readingSample=null;
    if(!available)return;
    const row=readingRows().find(r=>r.url===url);
    if(!row||row.done)return;
    const owner=readingSample={id:active.id,url};
    const jumping=readingJump?.url===url&&readingJump.id===active.id&&Date.now()<readingJump.until;
    readingJump=null;
    function sample(){
        if(owner!==readingSample)return;
        if(!document.hidden && active.id===owner.id && !active.hidden && !active.busy &&
            profileUrl(active.url)===owner.url && prefs.saveHistory){
            send('readProgress',{id:owner.id,url:active.url});
        }
        readingTimer=setTimeout(sample,5000);
    }
    if(jumping && row.percent>0 && row.percent<100){
        send('readProgress',{id:owner.id,url:active.url,field:'resume',index:row.percent});
    }
    readingTimer=setTimeout(sample,jumping?5000:1000);
}
function refreshReading(){
    clearTimeout(readingTimer);
    readingSample=null;
    scheduleReading();
}

function drawReadingList(box){
    box.innerHTML=collectionTabs();
    if(state.privateWindow||active.hidden){
        box.insertAdjacentHTML('beforeend',empty('EyeOff','Private browsing','Open a regular tab to use your reading list.'));
        return;
    }
    const rows=readingRows(),url=profileUrl(active.url);
    const saved=rows.some(r=>r.url===url);
    const add=document.createElement('button');
    add.className='item reading-add';
    add.disabled=!url||saved||active.busy||url.length>8192;
    add.innerHTML=icon(saved?'Check':'Plus')+(saved?'Saved to reading list':'Save current page');
    add.onclick=()=>{
        if(profileUrl(active.url)!==url||active.hidden||state.privateWindow||!url)return;
        const list=readingRows();
        if(list.some(r=>r.url===url))return;
        if(list.length>=1000){toast('Remove a page before saving another.');return}
        list.unshift({title:active.title||new URL(url).hostname,url,percent:0});
        saveReading(list);
    };
    box.append(add);
    if(!prefs.saveHistory)box.insertAdjacentHTML('beforeend','<p>Turn on Save browsing history to remember reading progress.</p>');
    if(!rows.length){
        box.insertAdjacentHTML('beforeend',empty('BookOpen','Nothing saved yet','Save an article here to pick up where you left off.'));
        return;
    }
    const body=document.createElement('div');
    body.className='reading-items';
    box.append(body);
    for(const [done,title] of [[false,'To read'],[true,'Finished']]){
        const group=rows.filter(row=>!!row.done===done);
        if(!group.length)continue;
        const heading=document.createElement('h3');
        heading.textContent=title+' · '+group.length;
        body.append(heading);
        for(const row of group){
            const title=esc(row.title), host=esc(new URL(row.url).hostname), percent=readingPercent(row);
            const mark=done?'Mark unread':'Mark as read';
            const item=document.createElement('div');
            item.className='record';
            item.innerHTML='<button class="item" title="'+esc(row.url)+'"><span class="ell" dir="auto">'+title+
                '<small dir="ltr">'+host+' · <span>'+percent+'%</span></small><progress aria-label="Reading progress" max="100" value="'+percent+'"></progress></span></button>'+
                '<button class="btn" title="'+mark+'" aria-label="'+mark+' '+title+'">'+icon(done?'ListRestart':'CircleCheck')+'</button>'+
                '<button class="btn" title="Remove" aria-label="Remove '+title+'">'+icon('X')+'</button>';
            const [visit,toggle,remove]=item.querySelectorAll('button');
            visit.onauxclick=e=>{
                if(e.button!==1||active.hidden||state.privateWindow)return;
                e.preventDefault();
                followLink(row.url,e);
            };
            visit.onclick=e=>{
                if(active.hidden||state.privateWindow)return;
                if(!e.ctrlKey&&!e.shiftKey&&!e.altKey){
                    if(profileUrl(active.url)===row.url){
                        show('');
                        if(prefs.saveHistory&&!row.done && row.percent>0 && row.percent<100)
                            send('readProgress',{id:active.id,url:active.url,field:'resume',index:row.percent});
                        return;
                    }
                    readingJump={id:active.id,url:row.url,until:Date.now()+45000};
                }
                followLink(row.url,e);
            };
            toggle.onclick=()=>{
                const list=readingRows();
                const found=list.find(r=>r.url===row.url);
                if(!found)return;
                found.done=!found.done;
                found.percent=0;
                saveReading(list);
            };
            remove.onclick=()=>saveReading(readingRows().filter(r=>r.url!==row.url));
            body.append(item);
        }
    }
}
window.chrome.webview.addEventListener('message',({data:m})=>{
    if(m.kind==='readingProgress' && prefs.saveHistory && !active.hidden && active.id===m.id &&
        m.url===active.url && readingSample?.url===profileUrl(m.url)){
        const list=readingRows(), row=list.find(r=>r.url===readingSample.url);
        if(!row||row.done||!Number.isInteger(m.percent)||m.percent<=row.percent||m.percent>100)return;
        row.percent=m.percent;
        if(save('readingList',list)&&pane==='reading'){
            for(const entry of document.querySelectorAll('.reading-items .item')){
                if(entry.title!==row.url)continue;
                entry.querySelector('progress').value=m.percent;
                entry.querySelector('small span').textContent=m.percent+'%';
            }
        }
    }
    if(m.kind==='cleared'||m.kind==='recoveryCleared'){
        const list=readingRows();
        for(const row of list)row.percent=0;
        if(list.length&&save('readingList',list)&&pane==='reading')drawReadingList($('content'));
        clearTimeout(readingTimer);readingSample=null;readingJump=null;
    }
});
window.addEventListener('storage',e=>{
    if(e.key==='readingList'||e.key==='preferences'){
        refreshReading();
        if(pane==='reading')drawReadingList($('content'));
    }
});
