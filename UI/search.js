'use strict';

// The new-tab page searches only data already on this device. No query
// leaves the browser until the user submits it or chooses a result.
const hideHomeMatches=(()=>{
    const input=$('search'), matches=$('matches');
    let selection=-1, rows=[];
    function hide(){
        if(matches.hidden)return;
        matches.hidden=true;
        matches.replaceChildren();
        input.setAttribute('aria-expanded','false');
        input.removeAttribute('aria-activedescendant');
        rows=[];selection=-1;
    }
    function select(at){
        if(selection>=0) matches.children[selection]?.setAttribute('aria-selected','false');
        selection=at;
        const el=matches.children[at];
        if(!el){input.removeAttribute('aria-activedescendant');return}
        el.setAttribute('aria-selected','true');
        input.setAttribute('aria-activedescendant',el.id);
        el.scrollIntoView({block:'nearest'});
    }
    function find(){
        hide();
        const query=input.value.trim().toLowerCase();
        if(document.activeElement!==input||active.url||active.hidden||state.privateWindow||query[0]==='@')return;
        rows=localAddressMatches(query);
        if(!rows.length)return;
        $('engines').hidden=true;
        matches.innerHTML=rows.map((r,i)=>`<button type="button" tabindex="-1" id="match-${i}" data-match-index="${i}" role="option" aria-selected="false">
            ${icon(r.glyph)}<span class="ell"><strong dir="auto">${esc(r.title)}</strong><small dir="ltr">${esc(r.text)}</small></span>
            <span class="match-kind">${r.label}</span></button>`).join('');
        matches.hidden=false;
        input.setAttribute('aria-expanded','true');
    }
    function open(at,newTab){
        const r=rows[at];
        if(!r)return;
        hide();
        if(r.tab&&!newTab&&state.tabs.some(t=>t.id===r.tab&&t.url===r.url&&!t.hidden))send('select',{id:r.tab});
        else go(r.url,newTab);
    }
    input.addEventListener('input',find);
    input.addEventListener('focus',()=>{if(input.value.trim())find()});
    input.addEventListener('click',find);
    input.addEventListener('blur',hide);
    window.addEventListener('blur',hide);
    document.addEventListener('pointerdown',e=>{if(!e.target.closest('#search,#matches'))hide()},true);
    input.addEventListener('keydown',e=>{
        if(matches.hidden && !e.isComposing && (e.key==='ArrowDown'||e.key==='ArrowUp'))find();
        if(matches.hidden||e.isComposing)return;
        if(e.key==='Escape')hide();
        else if(e.key==='ArrowDown')select(selection===rows.length-1?-1:selection+1);
        else if(e.key==='ArrowUp')select(selection<0?rows.length-1:selection-1);
        else if(e.key==='Enter'&&selection>=0)open(selection,e.altKey||e.ctrlKey);
        else return;
        e.stopPropagation();e.preventDefault();
    });
    matches.addEventListener('mousedown',e=>e.preventDefault());
    matches.addEventListener('click',e=>{
        const item=e.target.closest('[data-match-index]');
        if(item)open(+item.dataset.matchIndex,e.ctrlKey||e.altKey);
    });
    return hide;
})();
