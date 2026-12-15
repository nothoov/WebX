(() => {
    'use strict';
    const current=document.querySelector('[data-webx-cinema]');
    if(current){current.dispatchEvent(new Event('webx-close'));return 'closed'}
    const bounds=el=>el.getBoundingClientRect();
    const size=el=>{const b=bounds(el);return Math.max(0,Math.min(innerWidth,b.right)-Math.max(0,b.left))*
        Math.max(0,Math.min(innerHeight,b.bottom)-Math.max(0,b.top))};
    const find=selector=>[...document.querySelectorAll(selector)].filter(el=>el.checkVisibility()&&size(el)>18000)
        .sort((a,b)=>size(b)-size(a))[0];
    const video=find('video')||find('iframe[allowfullscreen],iframe[allow*="fullscreen"]');
    if(!video)return 'empty';
    const player=video.closest('#movie_player,.video-js,.plyr,.jwplayer')||video;
    const root=document.createElement('div');
    root.dataset.webxCinema='';
    const shadow=root.attachShadow({mode:'open'});
    const css=new CSSStyleSheet();
    css.replaceSync(':host{all:initial!important;display:block!important;position:fixed!important;inset:0!important;z-index:2147483647!important;pointer-events:none!important}div{position:absolute;background:rgba(0,2,9,.90)}button{pointer-events:auto;position:absolute;top:14px;right:18px;border:1px solid #ffffff35;border-radius:7px;background:#141928;color:#eef2ff;padding:8px 14px;font:14px Segoe UI,sans-serif;cursor:pointer}button:hover{background:#273856}');
    shadow.adoptedStyleSheets=[css];
    const masks=Array.from({length:4},()=>shadow.appendChild(document.createElement('div')));
    const close=shadow.appendChild(document.createElement('button'));
    close.textContent='Exit Cinema  ·  Esc';
    const paint=(index,x,y,w,h)=>Object.assign(masks[index].style,
        {left:x+'px',top:y+'px',width:Math.max(w,0)+'px',height:Math.max(h,0)+'px'});
    let last='';
    function layout(){
        if(!root.isConnected||!player.isConnected||!size(video)){stop();return}
        const b=bounds(player), width=innerWidth, height=innerHeight;
        const key=[b.x,b.y,b.width,b.height,width,height].join();
        if(last===key)return;
        last=key;
        paint(0,0,0,width,b.top);paint(1,0,b.bottom,width,height-b.bottom);
        paint(2,0,b.top,b.left,b.height);paint(3,b.right,b.top,width-b.right,b.height);
    }
    function key(e){if(e.key==='Escape'){e.stopPropagation();stop()}}
    function stop(){
        clearInterval(timer); root.remove();
        window.removeEventListener('keydown',key,true);
        window.removeEventListener('scroll',layout,true);
        window.removeEventListener('resize',layout);
        window.removeEventListener('pagehide',stop);
    }
    close.onclick=stop;
    root.addEventListener('webx-close',stop);
    document.documentElement.append(root);
    window.addEventListener('keydown',key,true);
    window.addEventListener('scroll',layout,true);
    window.addEventListener('resize',layout);
    window.addEventListener('pagehide',stop);
    const timer=setInterval(layout,750);
    layout();
    return 'open';
})();
