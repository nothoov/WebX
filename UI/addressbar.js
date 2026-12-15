'use strict';

// Sources in the local list never depend on the network. The opt-in search
// provider adds plain search terms separately, only after typing stops.
function localAddressMatches(query,limit=5){
    const q=query.trim().toLowerCase(),rows=[],seen=new Set();
    if(!active.id||active.hidden||state.privateWindow||q.startsWith('@')||limit<1)return rows;
    function add(title,url,glyph,label,tab){
        if(!url||seen.has(url)||!/^https?:\/\//i.test(url))return;
        const text=displayAddress(url);
        if(q&&!(title+' '+text+' '+url).toLowerCase().includes(q))return;
        try{
            const u=new URL(url);
            if(u.username||u.password)return;
        }catch{return}
        seen.add(url);
        rows.push({title:title||text,url,text,glyph,label,tab});
    }
    // A blank field is a request for recent visits. Don't fill that space
    // with the default shortcuts that are already visible on the new tab.
    if(q)for(const t of state.tabs){
        if(!t.hidden&&t.id!==active.id)add(t.title,t.url,'AppWindow','Switch tab',t.id);
        if(rows.length>=limit)return rows;
    }
    if(prefs.saveHistory){
        const matches=[];
        for(const h of historyLog){
            if(!q){
                add(h.title,h.url,'History','History');
                if(rows.length>=limit)return rows;
                continue;
            }
            const text=h.url.toLowerCase();
            if(!(h.title+' '+text).toLowerCase().includes(q))continue;
            const host=text.replace(/^https?:\/\/(www\.)?/,'').split('/')[0];
            const score=(host.startsWith(q)?12:0)+Math.min(8,Number(h.visits)||1);
            (matches[score]??=[]).push(h);
        }
        // Equal scores retain recent-first ordering.
        for(let i=matches.length-1;i>=0;i--)for(const h of matches[i]||[]){
            add(h.title,h.url,'History','History');
            if(rows.length>=limit)return rows;
        }
    }
    if(!q)return rows;
    for(const b of bookmarks){
        add(b.title,b.url,'Bookmark','Bookmark');
        if(rows.length>=limit)return rows;
    }
    for(const [title,url] of shortcuts){
        add(title,url,'ArrowUpRight','Shortcut');
        if(rows.length>=limit)break;
    }
    return rows;
}

(()=>{
    const input=$('url'), list=document.createElement('div');
    // The visible list is native so it can appear over a website WebView.
    // Keep an accessible copy in the interface next to the focused input.
    list.id='address-results';
    list.setAttribute('role','listbox');
    Object.assign(list.style,{position:'fixed',left:'-10000px',width:'1px',height:'1px',overflow:'hidden'});
    document.body.append(list);
    input.setAttribute('role','combobox');
    input.setAttribute('aria-controls',list.id);
    input.setAttribute('aria-autocomplete','both');
    input.setAttribute('aria-expanded','false');
    let rows=[],selected=-1,owner=0,sequence=0,pending=0,timer;

    function hide(notify=true){
        pending++;
        clearTimeout(timer);
        if(!rows.length)return;
        if(notify)send('cancelSuggest');
        rows=[];selected=-1;owner=0;
        list.replaceChildren();
        input.setAttribute('aria-expanded','false');
        input.removeAttribute('aria-activedescendant');
    }
    function highlight(i){
        if(selected>=0)list.children[selected]?.setAttribute('aria-selected','false');
        selected=i;
        if(i<0)input.removeAttribute('aria-activedescendant');
        else{
            list.children[i].setAttribute('aria-selected','true');
            input.setAttribute('aria-activedescendant',list.children[i].id);
        }
    }
    function showMatches(direction=0,explicit=false,event=null,online=[]){
        clearTimeout(timer);
        pending++;
        const selectedAddress=input.selectionEnd-input.selectionStart===input.value.length;
        const query=selectedAddress&&(direction||explicit)?'':input.value.trim();
        if(state.full||document.activeElement!==input){hide();return}
        const rect=$('address').getBoundingClientRect(),d=devicePixelRatio;
        const row=prefs.large?54:46, y=rect.bottom+5;
        const limit=Math.min(5,Math.floor((innerHeight-y-22)/row));
        const next=localAddressMatches(query,limit);
        if(rect.width<100||limit<=0){hide();return}
        // Complete only familiar origins. Never append a path, query, or a
        // credential. The highlighted suffix is replaceable on the next key.
        if(event?.inputType==='insertText' && input.selectionStart===input.value.length &&
            /^[a-z0-9-][a-z0-9.-]+$/i.test(query) && prefs.saveHistory){
            const best=next[0];
            if(best?.label==='History' && best.url.startsWith('https://') &&
                historyLog.find(h=>h.url===best.url)?.visits>=2){
                const url=new URL(best.url);
                if(url.host.startsWith(query.toLowerCase()) && !url.port && url.host.length>query.length){
                    input.value=query+url.host.slice(query.length);
                    input.setSelectionRange(query.length,input.value.length);
                }
            }
        }
        for(const term of online.slice(0,Math.max(0,limit-next.length))){
            next.push({label:'Search',title:term,text:'Search with '+prefs.engine,term});
        }
        if(!next.length)hide();
        if(event && prefs.webSuggestions===true && next.length<limit && !active.hidden && !state.privateWindow &&
            query===input.value && /^[\p{L}][\p{L}\p{M}\p{N} '\-]{2,99}$/u.test(query)){
            const id=active.id,index=pending;
            timer=setTimeout(()=>{
                if(prefs.webSuggestions===true && id===active.id && index===pending && !active.hidden &&
                    !state.privateWindow && selected===-1 && input.value===query && document.activeElement===input)
                    send('webSuggest',{id,index,value:query});
            },320);
        }
        if(!next.length)return;
        rows=next;owner=active.id;
        list.replaceChildren(...rows.map((r,i)=>{
            const el=document.createElement('div');
            el.id='address-option-'+i;
            el.setAttribute('role','option');
            el.setAttribute('aria-selected','false');
            el.textContent=r.title+', '+r.text+', '+r.label;
            return el;
        }));
        input.setAttribute('aria-expanded','true');
        highlight(direction===1?0:direction===-1?rows.length-1:-1);
        send('suggest',{id:owner,top:++sequence,index:selected,light:prefs.light,
            x:Math.round(rect.left*d),y:Math.round(y*d),right:Math.round(rect.width*d),left:Math.round(row*d),
            links:rows.flatMap(r=>[r.label,r.title.slice(0,240),r.text.slice(0,512)])});
    }
    function open(i,newTab){
        const r=rows[i];
        if(!r||owner!==active.id||active.hidden||state.privateWindow||document.activeElement!==input)return;
        hide();
        if(r.tab&&!newTab&&state.tabs.some(t=>t.id===r.tab&&t.url===r.url&&!t.hidden)){
            input.blur();
            send('select',{id:r.tab});
        }else go(r.term||r.url,newTab);
    }

    // New tabs focus the field automatically. Only reveal visits on user input.
    input.addEventListener('click',()=>showMatches(0,true));
    input.addEventListener('input',e=>{if(!e.isComposing)showMatches(0,false,e)});
    input.addEventListener('keydown',e=>{
        if(e.isComposing)return;
        if((e.key==='ArrowUp'||e.key==='ArrowDown')&&!e.altKey&&!e.shiftKey&&!e.ctrlKey){
            const step=e.key==='ArrowDown'?1:-1;
            if(!rows.length)showMatches(step);
            else{
                const next=selected+step;
                highlight(next===rows.length?-1:next< -1?rows.length-1:next);
                send('suggest',{id:owner,index:selected,top:sequence});
            }
            if(!rows.length)return;
        }else if(rows.length&&e.key==='Escape')hide();
        else if(selected>=0&&e.key==='Enter')open(selected,e.altKey||e.ctrlKey);
        else return;
        e.preventDefault();e.stopPropagation();
    });
    for(const event of ['blur','compositionstart'])input.addEventListener(event,()=>hide());
    for(const event of ['blur','resize'])window.addEventListener(event,()=>hide());
    document.addEventListener('pointerdown',e=>{if(e.target!==input||e.button!==0)hide()},true);
    document.addEventListener('wheel',()=>hide(),{capture:true,passive:true});
    window.chrome.webview.addEventListener('message',({data:m})=>{
        if(m.kind==='key'&&m.action==='address'){showMatches(0,true);return}
        if(m.kind==='webSuggestions' && prefs.webSuggestions===true && m.index===pending && m.id===active.id &&
            !active.hidden && !state.privateWindow && m.query===input.value && document.activeElement===input &&
            selected===-1 && m.words.length){showMatches(0,false,null,m.words);return}
        if(m.kind==='state'&&(m.active!==(owner||active.id)||m.full||active.hidden)||m.kind==='cleared'||m.kind==='key'){hide();return}
        if(!rows.length)return;
        if(m.kind==='pickedSuggestion'&&m.sequence===sequence)open(m.index,m.newTab);
        if(m.kind==='suggestionsClosed'&&m.sequence===sequence)hide(false);
    });
})();
