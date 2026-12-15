// Runs only on request in the active document. Copy rendered text, never page markup.
(() => {
    'use strict';
    const existing=document.querySelector('[data-webx-reader]')?.shadowRoot?.querySelector('dialog[open]');
    if(existing){existing.dispatchEvent(new Event('webx-dismiss'));return 'closed'}
    if(!document.body || document.querySelector('dialog:modal'))return 'unavailable';

    const hidden='nav,aside,footer,form,button,dialog,script,style,template,[hidden],[inert],[aria-hidden="true"],[contenteditable="true"],[role="navigation"],[role="complementary"]';
    // A preview may mask or clip an entire section above its paragraphs.
    // Skip those sections instead of surfacing text from behind the mask.
    const masked=new WeakMap();
    function obscured(el){
        if(!el || el===document.documentElement)return false;
        if(masked.has(el))return masked.get(el);
        const s=getComputedStyle(el);
        const skip=s.filter!=='none' || s.clipPath!=='none' || s.clip!=='auto' || s.maskImage!=='none' ||
            (s.overflowY==='hidden'||s.overflowY==='clip') && el.scrollHeight>el.clientHeight+1 ||
            obscured(el.parentElement);
        masked.set(el,skip);
        return skip;
    }
    function visible(el){
        if(el.closest(hidden) || !el.checkVisibility({opacityProperty:true,visibilityProperty:true}))return false;
        const r=el.getBoundingClientRect();
        if(r.width<=1 || r.height<=1 || r.right<0 || r.bottom+scrollY<0)return false;
        return !obscured(el);
    }
    function textOf(el){
        if(!el || !visible(el))return '';
        const parts=[],walk=document.createTreeWalker(el,NodeFilter.SHOW_TEXT);
        while(walk.nextNode()){
            const node=walk.currentNode;
            if(node.parentElement===el || visible(node.parentElement))parts.push(node.data);
        }
        const value=parts.join('');
        return (el.matches('pre')?value:value.replace(/\s+/g,' ')).trim();
    }
    function extract(root){
        const blocks=[];
        let length=0;
        for(const el of root.querySelectorAll('p,h2,h3,h4,li,blockquote,pre')){
            if(blocks.length>=1800 || length>600000)break;
            if(el.parentElement.closest('li,blockquote,pre') || !el.matches('h2,h3,h4') && el.closest('header'))continue;
            const text=textOf(el);
            if(!text)continue;
            const tag=el.localName;
            if(tag==='p'||tag==='blockquote')length+=text.length;
            blocks.push({tag,text});
        }
        return {root,blocks,length};
    }
    let article;
    const candidates=document.querySelectorAll('[itemprop="articleBody"],article');
    const roots=candidates.length?candidates:document.querySelectorAll('main,[role="main"]');
    for(const root of Array.from(roots).slice(0,30)){
        if(!visible(root))continue;
        const item=extract(root);
        if(!article || item.length>article.length)article=item;
        if(item.length>=200 && root.matches('article,[itemprop="articleBody"]'))break;
    }
    if(!article && !roots.length)article=extract(document.body);
    if(!article || article.length<180)return 'empty';
    const title=textOf(article.root.querySelector('h1'))||textOf(document.querySelector('h1'))||document.title;
    const host=document.createElement('div');
    host.dataset.webxReader='';
    const shadow=host.attachShadow({mode:'open'});
    const sheet=new CSSStyleSheet();
    sheet.replaceSync(`
        :host{all:initial!important}
        *{box-sizing:border-box}
        dialog{
            --bg:#131622;--ink:#e7e9f2;--muted:#abb8d2;--line:#333a50;--accent:#93baff;
            width:100vw;height:100dvh;max-width:none;max-height:none;inset:0;border:0;padding:0;margin:0;
            background:var(--bg);color:var(--ink);overflow:auto;overscroll-behavior:contain;
            font:15px "Segoe UI",sans-serif;color-scheme:dark;direction:ltr;scrollbar-gutter:stable
        }
        dialog[data-theme="Paper"]{--bg:#fbfcff;--ink:#151c29;--muted:#51627a;--line:#d4dbe7;--accent:#2658ae;color-scheme:light}
        dialog[data-theme="Sepia"]{--bg:#f5eddb;--ink:#392e25;--muted:#775d44;--line:#d6c9b5;--accent:#82471d;color-scheme:light}
        header{
            position:sticky;top:0;display:flex;align-items:center;justify-content:center;gap:6px;flex-wrap:wrap;
            padding:10px 12px;background:var(--bg);border-bottom:1px solid var(--line)
        }
        b{font-weight:600;margin-inline-end:24px}
        button{font:inherit;color:var(--ink);border:1px solid var(--line);border-radius:7px;background:var(--bg);min-height:34px;min-width:38px;padding:4px 9px;cursor:pointer}
        button:last-child{color:var(--accent);margin-inline-start:8px}
        button:hover,button:focus-visible{border-color:var(--accent)}
        button:disabled{opacity:.42;cursor:default}
        output{color:var(--muted);font-size:13px;font-variant-numeric:tabular-nums}
        article{width:min(36em,90%);margin:clamp(24px,6vh,75px) auto 20vh;font:20px/1.72 Georgia,serif;overflow-wrap:anywhere}
        small{font:600 14px "Segoe UI",sans-serif;color:var(--accent)}
        h1,h2,h3,h4{font-family:"Segoe UI",sans-serif;line-height:1.25;letter-spacing:-.02em}
        h1{font-size:clamp(1.45em,4vw,2.1em);margin:.32em 0 .85em}
        h2,h3,h4{margin:1.6em 0 .55em;font-size:1.29em}
        blockquote{border-inline-start:3px solid var(--accent);padding-inline-start:1.1em;margin:1.2em 0;color:var(--muted)}
        pre{white-space:pre-wrap;font-size:.85em}
        @media(max-width:495px){b{display:none}header{gap:4px;padding:6px}button:last-child{margin:0}}
    `);
    shadow.adoptedStyleSheets=[sheet];
    function add(parent,tag,text){
        const node=document.createElement(tag);
        if(text)node.textContent=text;
        parent.append(node);
        return node;
    }
    const dialog=add(shadow,'dialog');
    dialog.setAttribute('aria-label','Reader view');
    const bar=add(dialog,'header');
    add(bar,'b','Reader view');
    function control(text,label,action){
        const button=add(bar,'button',text);
        button.type='button';
        button.title=label;
        button.setAttribute('aria-label',label);
        button.onclick=action;
        return button;
    }
    let size=20;
    function resize(step){
        size=Math.min(32,Math.max(16,size+step));
        content.style.fontSize=size+'px';
        smaller.disabled=size===16;
        larger.disabled=size===32;
        readout.textContent=size+' px';
    }
    const smaller=control('A−','Decrease text size',()=>resize(-2));
    const readout=add(bar,'output','20 px');
    const larger=control('A+','Increase text size',()=>resize(2));
    const themes=['Night','Paper','Sepia'];
    let choice=matchMedia('(prefers-color-scheme: light)').matches?1:0;
    const theme=control(themes[choice],'Change reading theme, currently '+themes[choice],()=>{
        choice=(choice+1)%themes.length;
        dialog.dataset.theme=theme.textContent=themes[choice];
        theme.title='Change reading theme, currently '+themes[choice];
        theme.setAttribute('aria-label',theme.title);
    });
    dialog.dataset.theme=themes[choice];
    const close=control('Close','Close Reader view (Esc)',dismiss);
    close.autofocus=true;
    const content=add(dialog,'article');
    content.dir='auto';
    add(content,'small',location.hostname);
    add(content,'h1',title);
    let list;
    for(const {tag,text} of article.blocks){
        if(tag!=='li')list=null;
        else if(!list)list=add(content,'ul');
        add(list||content,tag,text);
    }
    // Keep focus and scrolling within the dialog. The source page stays in place.
    const x=scrollX,y=scrollY;
    function dismiss(){
        if(dialog.open)dialog.close();
        finish();
    }
    function finish(){
        dialog.removeEventListener('close',finish);
        window.removeEventListener('pagehide',dismiss);
        window.removeEventListener('popstate',dismiss);
        host.remove();
        if(scrollX!==x || scrollY!==y)window.scrollTo({left:x,top:y,behavior:'instant'});
    }
    dialog.addEventListener('close',finish,{once:true});
    dialog.addEventListener('webx-dismiss',dismiss);
    dialog.addEventListener('cancel',e=>{e.preventDefault();dismiss()});
    dialog.addEventListener('keydown',e=>{
        if(e.key==='Escape'){e.preventDefault();dismiss()}
        e.stopPropagation();
    });
    window.addEventListener('pagehide',dismiss);
    window.addEventListener('popstate',dismiss);
    try{
        document.body.append(host);
        dialog.showModal();
        if(!dialog.checkVisibility())throw new Error();
        dialog.scrollTop=0;
        return 'open';
    }catch{
        finish();
        return 'unavailable';
    }
})();
