'use strict';
let savedList, savedLength;
function drawSavedBar(){
    $('saved-bar').hidden=!prefs.bookmarkBar;
    if(!prefs.bookmarkBar||savedList===bookmarks&&savedLength===bookmarks.length)return;
    savedList=bookmarks;savedLength=bookmarks.length;
    const matches=bookmarks.slice(0,50);
    $('saved-items').innerHTML=matches.length?matches.map((b,i)=>
        `<button data-saved="${i}" title="${esc(b.title+'\n'+b.url)}">${icon('Star')}<span class="ell" dir="auto">${esc(b.title||b.url)}</span></button>`
    ).join(''):'<span class="save-tip">Press Ctrl+D on a page to bookmark it.</span>';
}
function followLink(url,e){
    if(!url)return;
    if((e.ctrlKey||e.button===1)&&!e.shiftKey){
        send('backgroundLink',{url});
    } else go(url,e.ctrlKey||e.shiftKey);
}
$('saved-items').addEventListener('click',e=>{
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
        const links=[...$('results').querySelectorAll('[data-visit]')];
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
function editBookmark(index){
    const old=bookmarks[index];
    if(!old||pane!=='bookmarks')return;
    drawResults();
    const line=document.querySelector('[data-rename="'+index+'"]')?.closest('.record');
    if(!line)return;
    const edit=document.createElement('form');
    edit.className='bookmark-edit';
    edit.innerHTML=`<label>Name<input class="field" maxlength="240" autocomplete="off" required></label>
        <label>Address<input class="field" type="url" maxlength="8192" autocomplete="off" spellcheck="false" required></label>
        <span role="status"></span><div><button type="button" class="secondary">Cancel</button><button class="primary">Save</button></div>`;
    line.replaceWith(edit);
    const [name,href]=edit.querySelectorAll('input');
    name.value=old.title;href.value=old.url;
    name.select();
    edit.querySelector('.secondary').onclick=drawResults;
    edit.onkeydown=e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();drawResults()}};
    edit.onsubmit=e=>{
        e.preventDefault();
        const note=edit.querySelector('span');
        if(bookmarks[index]!==old){drawResults();toast('Bookmarks changed in another window');return}
        let url;
        try{
            url=new URL(href.value.trim());
            if(!/^https?:$/.test(url.protocol)||url.username||url.password)throw Error();
        }catch{note.textContent='Enter an HTTP or HTTPS web address.';return}
        if(!name.value.trim()){note.textContent='Give this bookmark a name.';return}
        if(bookmarks.some(b=>b!==old&&b.url===url.href)){note.textContent='That page is already bookmarked.';return}
        bookmarks[index]={title:name.value.trim(),url:url.href};
        savedList=null;save('bookmarks',bookmarks);mark();drawResults();toast('Bookmark updated');
    };
}
