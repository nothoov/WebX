(function applyGuard(rules){
    'use strict';
    const {origin,hide,extra,actions}=rules;
    if(window!==top||location.origin!==origin||!document.documentElement)return;
    // The native matcher supplies selectors, never markup. CSSOM isolates an
    // invalid selector from the rest of the list. Preserve discoveries on load.
    const key='webx-guard-style',existing=document.getElementById(key);
    const style=existing||document.createElement('style');
    const selectors=Symbol.for('WebX.guard.selectors');
    let observer, timer=0;
    const marker='data-webx-guard-hidden';
    if(!existing){
        style.id=key;
        style[selectors]=new Set();
        style.addEventListener('webx-stop',()=>{
            clearTimeout(timer);
            observer?.disconnect();
            document.removeEventListener('visibilitychange',schedule);
            for(const node of document.querySelectorAll('['+marker+']'))node.removeAttribute(marker);
            style.remove();
        });
        (document.head||document.documentElement).append(style);
    }
    const sheet=style.sheet;
    if(!sheet||!style[selectors])return;
    function insert(selector,body){
        if(!selector||/[{}]/.test(selector)||selector.trimStart().startsWith('@'))return;
        try{sheet.insertRule(selector+'{'+body+'}',sheet.cssRules.length)}catch{}
    }
    const conceal='display:none!important';
    if(!existing)for(const selector of hide||[])insert(selector,conceal);
    for(const selector of extra||[]){
        if(style[selectors].has(selector))continue;
        style[selectors].add(selector);
        insert(selector,conceal);
    }
    if(existing||!actions?.length)return;

    function match(text,pattern){
        const re=/^\/(.*)\/([imu]*)$/.exec(pattern);
        return re?new RegExp(re[1],re[2]).test(text):text.includes(pattern);
    }
    function select(nodes,{type,arg}){
        switch(type){
        case 'css-selector':{
            const result=[];
            for(const node of nodes){
                const prefix=/^\s*[>+~]/.test(arg)?':scope ':'';
                for(const el of node.querySelectorAll(prefix+arg)){
                    result.push(el);if(result.length===256)return result;
                }
            }
            return result;
        }
        case 'has-text':return nodes.filter(n=>match(n.textContent.slice(0,32768),arg));
        case 'min-text-length':return nodes.filter(n=>n.textContent.length>=Number(arg));
        case 'matches-path':return match(location.pathname+location.search,arg)?nodes:[];
        case 'matches-attr':{
            const [name,value]=arg.split('=');
            return nodes.filter(n=>n.getAttributeNames().some(k=>match(k,name)&&(!value||match(n.getAttribute(k),value))));
        }
        case 'matches-css':case 'matches-css-before':case 'matches-css-after':{
            const colon=arg.indexOf(':');
            if(colon<1)return [];
            const pseudo=type==='matches-css'?null:'::'+type.slice(12);
            return nodes.filter(n=>match(getComputedStyle(n,pseudo).getPropertyValue(arg.slice(0,colon).trim()),arg.slice(colon+1).trim()));
        }
        case 'upward':return nodes.map(n=>{
            if(!/^\d+$/.test(arg))return n.parentElement?.closest(arg);
            for(let i=0;i<Number(arg)&&n;i++)n=n.parentElement;
            return n;
        }).filter(Boolean);
        case 'xpath':{
            const result=[];
            for(const n of nodes){
                const set=document.evaluate(arg,n,null,XPathResult.ORDERED_NODE_SNAPSHOT_TYPE,null);
                for(let i=0;i<set.snapshotLength&&result.length<256;i++)result.push(set.snapshotItem(i));
            }
            return result;
        }
        default:return [];
        }
    }
    const procedural=[];
    for(const encoded of actions){
        try{
            const rule=JSON.parse(encoded),action=rule.action;
            if(action?.type==='style'&&rule.selector.length===1&&rule.selector[0].type==='css-selector')
                insert(rule.selector[0].arg,action.arg);
            else procedural.push(rule);
        }catch{}
    }
    if(!procedural.length)return;
    insert('['+marker+']',conceal);
    function run(){
        for(const rule of procedural){
            try{
                let nodes=[document];
                for(const step of rule.selector){nodes=select(nodes,step);if(!nodes.length)break}
                for(const node of nodes){
                    if(!(node instanceof Element)||node===document.body||node===document.documentElement)continue;
                    const action=rule.action;
                    if(!action)node.setAttribute(marker,'');
                    else if(action.type==='remove')node.remove();
                    else if(action.type==='remove-class')node.classList.remove(action.arg);
                    else if(action.type==='remove-attr')node.removeAttribute(action.arg);
                    else if(action.type==='style'){
                        const properties=document.createElement('span').style;
                        properties.cssText=action.arg;
                        for(const k of properties)node.style.setProperty(k,properties.getPropertyValue(k),'important');
                    }
                }
            }catch{}
        }
    }
    run();
    // Observe only sites with actual procedural filters. Batch mutations, skip
    // hidden tabs, and let page destruction reclaim the observer.
    function schedule(){
        if(timer||document.hidden)return;
        timer=setTimeout(()=>{timer=0;if(!document.hidden)run()},500);
    }
    observer=new MutationObserver(schedule);
    observer.observe(document.documentElement,{subtree:true,childList:true});
    document.addEventListener('visibilitychange',schedule);
})
