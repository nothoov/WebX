// Extension-origin compatibility for WebView2's one-window-per-view model.
// The native API still decides which tab properties can be read and
// whether a script or message may be sent.
((target,extension,action)=>{
    'use strict';
    if(location.protocol!=='chrome-extension:'||!chrome.runtime?.id||!chrome.tabs?.query)return;
    const popup=typeof document!=='undefined';
    if(popup&&(self!==top||location.hostname!==extension||!Number.isSafeInteger(target)))return;
    const tabs=chrome.tabs, query=tabs.query.bind(tabs), windows=chrome.windows;
    const current=windows?.WINDOW_ID_CURRENT??-2;
    function relevant(q){
        if(!q||typeof q!=='object'||(q.windowId!=null&&q.windowId!==current))return false;
        if(q.windowType&&!['normal','popup'].includes(q.windowType))return false;
        if(q.currentWindow===false||q.lastFocusedWindow===false)return false;
        return q.active===true||q.currentWindow===true||q.lastFocusedWindow===true||q.windowId===current;
    }
    function scope(q,id){
        const options={...q,windowId:id};
        delete options.currentWindow;
        delete options.lastFocusedWindow;
        // WebView2 labels regular website controllers as popup windows.
        if(options.windowType==='normal')delete options.windowType;
        return options;
    }
    function run(q,cb){
        return typeof cb==='function'?query(q,cb):query(q);
    }
    const channelName='webx.extension.target.v1';
    const actionPort='webx.extension.action.v1';
    const actionUrl=chrome.runtime.getURL('webx-action.html');
    let dispatchWindow=null;
    if(action&&popup&&location.href===actionUrl){
        // This page is inert until the browser handles an explicit toolbar click.
        window.webxRunAction=async()=>{
            delete window.webxRunAction;
            try{
                const [tab]=await query({active:true,windowId:target});
                if(!tab)throw Error();
                const port=chrome.runtime.connect({name:actionPort});
                let done=false;
                port.onMessage.addListener(status=>{
                    done=true;
                    document.title=status;
                    port.disconnect();
                });
                port.onDisconnect.addListener(()=>{if(!done)document.title='failed'});
                port.postMessage({windowId:target,tabId:tab.id});
            }catch{document.title='failed'}
        };
    }
    if(action&&!popup&&chrome.action?.onClicked){
        // Preserve native registration and removal. Track the same listeners
        // for WebView2, which has no native toolbar event to dispatch.
        const click=chrome.action.onClicked, listeners=new Set();
        const add=click.addListener.bind(click),remove=click.removeListener.bind(click);
        click.addListener=fn=>{add(fn);listeners.add(fn)};
        click.removeListener=fn=>{remove(fn);listeners.delete(fn)};
        chrome.runtime.onConnect.addListener(port=>{
            const s=port.sender;
            if(port.name!==actionPort || s?.id!==chrome.runtime.id || s.url!==actionUrl || s.frameId!==0)return;
            let connected=true;
            port.onDisconnect.addListener(()=>{connected=false});
            async function dispatch({windowId,tabId}){
                if(!Number.isSafeInteger(windowId)||!Number.isSafeInteger(tabId))return 'failed';
                if(!listeners.size)return 'missing';
                if(await chrome.action.getPopup({tabId}))return 'missing';
                if(chrome.action.isEnabled&&!await chrome.action.isEnabled(tabId))return 'disabled';
                // Pass the extension's own native Tab, never a host-supplied URL.
                const [tab]=await query({active:true,windowId});
                if(!connected || tab?.id!==tabId)return 'failed';
                // Some handlers issue a callback-style query and return
                // immediately. Scope that query before the hidden page closes.
                let tasks;
                dispatchWindow=windowId;
                try{tasks=[...listeners].map(async fn=>fn(tab))}
                finally{dispatchWindow=null}
                const results=await Promise.allSettled(tasks);
                return results.some(r=>r.status==='rejected')?'failed':'done';
            }
            function once(message){
                port.onMessage.removeListener(once);
                dispatch(message).catch(()=>'failed').then(status=>{if(connected)port.postMessage(status)});
            }
            port.onMessage.addListener(once);
        });
    }
    if(popup){
        tabs.query=(q,cb)=>run(relevant(q)?scope(q,target):q,cb);
        tabs.getCurrent=cb=>{
            const q={active:true,windowId:target};
            if(typeof cb==='function')return query(q,rows=>cb(rows?.[0]));
            return query(q).then(rows=>rows[0]);
        };
        if(windows?.get){
            const get=windows.get.bind(windows);
            windows.getCurrent=windows.getLastFocused=(...args)=>get(target,...args);
        }
        if(typeof BroadcastChannel!=='undefined'){
            const channel=new BroadcastChannel(channelName);
            channel.onmessage=({data})=>{
                if(typeof data?.request==='string')channel.postMessage({response:data.request,id:target});
            };
            addEventListener('pagehide',()=>channel.close(),{once:true});
        }
    }else if(typeof BroadcastChannel!=='undefined'){
        // A worker may wake only after the popup opened. Ask on demand within
        // this extension's origin. Never cache a target after its popup closes.
        const channel=new BroadcastChannel(channelName);
        let pending;
        function ask(){
            if(pending)return pending;
            pending=new Promise(resolve=>{
                const request=crypto.randomUUID(), replies=new Set();
                channel.onmessage=({data})=>{
                    if(data?.response===request&&Number.isSafeInteger(data.id))replies.add(data.id);
                };
                channel.postMessage({request});
                setTimeout(()=>{
                    channel.onmessage=null;
                    pending=null;
                    resolve([...replies]);
                },60);
            });
            return pending;
        }
        tabs.query=(q,cb)=>{
            if(!relevant(q))return run(q,cb);
            if(dispatchWindow!==null)return run(scope(q,dispatchWindow),cb);
            const result=ask().then(ids=>{
                if(ids.length>1)return typeof cb==='function'?cb([]):[];
                return run(ids.length?scope(q,ids[0]):q,cb);
            });
            if(typeof cb!=='function')return result;
        };
    }
})(/*window*/null,/*extension*/null,/*action*/false);
