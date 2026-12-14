// Extension-origin compatibility for WebView2's one-window-per-view model.
// Only change which window is queried. The native API still decides which
// tab properties can be read and whether a script or message may be sent.
((target,extension)=>{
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
            const result=ask().then(ids=>{
                if(ids.length>1)return typeof cb==='function'?cb([]):[];
                return run(ids.length?scope(q,ids[0]):q,cb);
            });
            if(typeof cb!=='function')return result;
        };
    }
})(/*window*/null,/*extension*/null);
