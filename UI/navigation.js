'use strict';
let savedList, savedLength;
function drawSavedBar(){
    $('saved-bar').hidden=!prefs.bookmarkBar;
    if(!prefs.bookmarkBar||savedList===bookmarks&&savedLength===bookmarks.length)return;
    savedList=bookmarks;savedLength=bookmarks.length;
    const bar=[],seen=new Set();
    for(const [i,b] of bookmarks.entries()){
        const name=b.folder?.[0];
        if(name){
            if(seen.has(name))continue;
            seen.add(name);
            bar.push(`<button data-book-folder="${esc(name)}" title="${esc(name)}">${icon('FolderOpen')}<span class="ell" dir="auto">${esc(name)}</span></button>`);
        }else bar.push(`<button data-saved="${i}" title="${esc(b.title+'\n'+b.url)}">${icon('Star')}<span class="ell" dir="auto">${esc(b.title||b.url)}</span></button>`);
        if(bar.length===50)break;
    }
    $('saved-items').innerHTML=bar.join('')||'<span class="save-tip">Press Ctrl+D on a page to bookmark it.</span>';
}
function followLink(url,e){
    if(!url)return;
    if((e.ctrlKey||e.button===1)&&!e.shiftKey){
        send('backgroundLink',{url});
    } else go(url,e.ctrlKey||e.shiftKey);
}
$('saved-items').addEventListener('click',e=>{
    const folder=e.target.closest('[data-book-folder]');
    if(folder){openFolder=[folder.dataset.bookFolder];show('bookmarks');return}
    const b=e.target.closest('[data-saved]');
    if(b)followLink(bookmarks[+b.dataset.saved]?.url,e);
});
$('saved-items').addEventListener('wheel',e=>{
    if(e.deltaY){e.preventDefault();$('saved-items').scrollLeft+=e.deltaY}
},{passive:false});
document.addEventListener('auxclick',e=>{
    if(e.button!==1)return;
    const el=e.target.closest('[data-saved],[data-link],[data-visit]');
    if(!el||e.target.closest('[data-edit]'))return;
    e.preventDefault();
    const d=el.dataset;
    const url=d.saved!==undefined?bookmarks[+d.saved]?.url:d.link!==undefined?shortcuts[+d.link]?.[1]:
        (pane==='history'?historyLog:bookmarks)[+d.visit]?.url;
    followLink(url,e);
});
function bindLibraryKeys(){
    const filter=$('filter');
    filter.focus();
    function move(e){
        if(e.isComposing||e.altKey)return;
        const links=[...$('results').querySelectorAll('[data-visit],[data-folder-id]')];
        if(e.key==='Enter'&&e.target===filter&&links[0]){
            e.preventDefault();links[0].click();return;
        }
        if(!['ArrowDown','ArrowUp'].includes(e.key))return;
        const list=[filter,...links],i=list.indexOf(e.target);
        if(i<0)return;
        e.preventDefault();
        list[(i+list.length+(e.key==='ArrowDown'?1:-1))%list.length].focus();
    }
    filter.onkeydown=$('results').onkeydown=move;
}
// A different window can reorder the saved list while this panel is open.
// Refresh the row indexes, retaining an in-progress edit if one is visible.
function refreshBookmarkResults(){
    const edit=document.querySelector('#results .bookmark-edit');
    const focus=edit?.contains(document.activeElement)?document.activeElement:null;
    drawResults();
    if(!edit)return;
    const index=bookmarks.findIndex(b=>b.url===edit.dataset.original);
    const record=document.querySelector('[data-rename="'+index+'"]')?.closest('.record');
    if(record)record.replaceWith(edit);
    else $('results').prepend(edit);
    focus?.focus({preventScroll:true});
}
function editBookmark(index){
    const old=bookmarks[index];
    if(!old||pane!=='bookmarks')return;
    drawResults();
    const line=document.querySelector('[data-rename="'+index+'"]')?.closest('.record');
    if(!line)return;
    const edit=document.createElement('form');
    edit.className='bookmark-edit';
    const paths=folderChoices();
    edit.dataset.original=old.url;
    edit.innerHTML=`<label>Name<input class="field" maxlength="240" autocomplete="off" required></label>
        <label>Address<input class="field" type="url" maxlength="8192" autocomplete="off" spellcheck="false" required></label>
        <label>Folder<select>${paths.map((path,i)=>`<option value="${i}" ${sameFolder(path,old.folder)?'selected':''}>${esc(folderLabel(path)||'All bookmarks')}</option>`).join('')}</select></label>
        <span role="status"></span><div><button type="button" class="secondary">Cancel</button><button class="primary">Save</button></div>`;
    line.replaceWith(edit);
    const [name,href]=edit.querySelectorAll('input');
    name.value=old.title;href.value=old.url;
    name.select();
    function finish(url){
        drawResults();
        const i=bookmarks.findIndex(b=>b.url===url);
        (document.querySelector('[data-rename="'+i+'"]')||$('filter')).focus();
    }
    edit.querySelector('.secondary').onclick=()=>finish(old.url);
    edit.onkeydown=e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();finish(old.url)}};
    edit.onsubmit=e=>{
        e.preventDefault();
        const note=edit.querySelector('span');
        const current=bookmarks.findIndex(b=>b.url===old.url&&b.title===old.title&&sameFolder(b.folder,old.folder));
        if(current<0){note.textContent='This bookmark changed in another window. Cancel to see the current list.';return}
        let url;
        try{
            url=new URL(href.value.trim());
            if(!/^https?:$/.test(url.protocol)||url.username||url.password)throw Error();
        }catch{note.textContent='Enter an HTTP or HTTPS web address.';return}
        if(!name.value.trim()){note.textContent='Give this bookmark a name.';return}
        if(bookmarks.some((b,i)=>i!==current&&b.url===url.href)){note.textContent='That page is already bookmarked.';return}
        const next=bookmarks.slice();
        const folder=paths[+edit.querySelector('select').value];
        next[current]={title:name.value.trim(),url:url.href,...(folder.length?{folder}:{})};
        if(!save('bookmarks',next))return;
        bookmarks=next;mark();finish(url.href);toast('Bookmark updated');
    };
}
