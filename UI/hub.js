'use strict';

function volumeBox(){
    return `<div class="sound">
        <div class="line">${icon('AudioLines')}<b><span>Tab volume</span><span>Volume</span></b>
            <button id="level" aria-label="Reset tab volume to 100%" title="Reset to 100%">${state.gain}%</button>
        </div>
        <input type="range" id="gain" min="0" max="300" step="5" value="${state.gain}" aria-label="Tab volume" list="steps">
        <datalist id="steps"><option value="100"></option></datalist>
        <div class="scale" aria-hidden="true"><span>Mute</span><span>100%</span><span>300%</span></div>
    </div>`;
}
function linkGain(){
    const slider=$('gain');
    if(!slider)return;
    const display=()=>{
        $('level').textContent=slider.value+'%';
        slider.setAttribute('aria-valuetext',slider.value+'%');
        slider.style.setProperty('--fill',slider.value/3+'%');
    };
    display();
    slider.oninput=()=>{
        display();
        send('gain',{id:active.id,index:+slider.value});
        if ($('direct-area') && +slider.value !== 100) $('direct-area').hidden=false;
    };
    slider.onchange=()=>{if(pane==='audio'&&active.url)send('mediaInfo')};
    $('level').onclick=()=>{slider.value=100;slider.oninput();slider.onchange()};
}

function syncZoom(){
    const value=state.zoom||100;
    if(!active.url)$('start').style.zoom=String(value/100);
    const reset=$('zoom');
    if(!reset)return;
    const label=value+'%';
    if(reset.textContent!==label){
        reset.textContent=label;
        reset.setAttribute('aria-label','Zoom '+label+', reset to 100%');
    }
    const row=reset.parentNode;
    row.querySelector('[data-zoom="-1"]').disabled=value<=(active.url?30:50);
    row.querySelector('[data-zoom="1"]').disabled=value>=(active.url?400:200);
}

function syncGuardSummary(){
    const label=$('hub-guard-summary');
    if(!label)return;
    const value=!state.enabled?'Paused':!active.url?'Ready':state.options?.ads===0?'Ads allowed':
        state.hits?state.hits.toLocaleString()+' blocked':'Active';
    if(label.textContent!==value)label.textContent=value;
    label.closest('button').classList.toggle('paused',!state.enabled);
}

function drawHub(box){
    const grid=(name,label,attr,title)=>`<button ${attr} title="${title}">${icon(name)}<span>${label}</span></button>`;
    box.innerHTML=`
        <div id="hub-commands">
        <button id="update-notice" hidden>${icon('Download')}Update available${icon('ChevronRight')}</button>
        <button class="guardlink ${state.enabled?'':'paused'}" data-pane="guard">
            ${icon(state.enabled?'ShieldCheck':'ShieldOff')}<b>WebX Guard</b>
            <span id="hub-guard-summary"></span>${icon('ChevronRight')}
        </button>
        <div class="quickgrid" role="group" aria-label="Quick actions">
          ${grid('Plus',active.hidden?'Private tab':'New tab','data-cmd="new"','New tab (Ctrl+T)')}
          ${grid('AppWindow',active.hidden?'Regular window':'Window','data-cmd="window"','New regular window (Ctrl+N)')}
          ${grid('EyeOff','Private window','data-cmd="privateWindow"','New private window (Ctrl+Shift+N)')}
          ${active.hidden?grid('Search','Search tabs','data-pane="tabsearch"','Search tabs (Ctrl+Shift+A)'):grid('History','History','data-pane="history"','History (Ctrl+H)')}
          ${grid('Bookmark','Bookmarks','data-pane="bookmarks"','Bookmarks (Ctrl+B)')}
          ${grid('Download','Downloads','data-pane="downloads"','Downloads (Ctrl+J)')}
        </div>
        <div class="view-controls">
          ${volumeBox()}
          <div class="line zoomline" role="group" aria-label="Page zoom and full screen">${icon('Search')}<b>Zoom</b>
            <button class="btn" data-zoom="-1" aria-label="Zoom out" title="Zoom out (Ctrl+-)">${icon('Minus')}</button>
            <button id="zoom" data-zoom="0" aria-live="polite" title="Reset zoom to 100% (Ctrl+0)"></button>
            <button class="btn" data-zoom="1" aria-label="Zoom in" title="Zoom in (Ctrl++)">${icon('Plus')}</button>
            <button class="btn" data-cmd="full" aria-label="Full screen" title="Full screen (F11)">${icon('Maximize')}</button>
          </div>
        </div>
        ${active.url?item('Search','Find in page','data-cmd="find"','Ctrl+F')+item('Printer','Print','data-cmd="print"','Ctrl+P')+item('Share2','Save and share','data-pane="share"',icon('ChevronRight'))+'<hr>':''}
        ${item('Gauge','Memory saver','data-pane="memory"',['Off','Balanced','Maximum'][prefs.memory])}
        ${item('Eraser','Delete browsing data','data-pane="erase"','Ctrl+Shift+Del')}
        ${item('SlidersHorizontal','More tools','data-pane="tools"',icon('ChevronRight'))}
        </div>
        <div class="hubfoot">
            ${item('Settings','Settings','data-pane="settings"')}
            <button title="Close this WebX window" data-cmd="quit">Exit</button>
        </div>`;
    linkGain();
    syncZoom();
    syncGuardSummary();
}

// New requests should change the count without interrupting a focused switch or dropdown.
function guardPane(box){
    const o=state.options||{},site=!!active.url;
    const root=$('guard-site');
    // The previous panel may have closed with the same counter on another tab.
    if(site && !root)lastGuard='';
    const controls=JSON.stringify([active.id,state.host,state.enabled,o]);
    if(site && root && root.dataset.controls===controls){
        updateGuardCount();
        return;
    }
    const rulesOpen=$('advanced')?.open??true;
    const select=(field,name,options,value)=>`<label class="guard-select">${name}<select data-option="${field}" aria-label="${name}">${options.map(([i,text])=>`<option value="${i}" ${+value===i?'selected':''}>${text}</option>`).join('')}</select></label>`;
    const sw=(label,key)=>`<div class="line"><b>${label}</b><button role="switch" aria-label="${label}" class="switch" aria-checked="${!!o[key]}" data-opt="${key}"></button></div>`;
    box.innerHTML=(site?`
        <div id="guard-site" class="${state.enabled?'':'paused'}">
            <div class="guardhead">
                <span>${active.icon?`<img alt="" width="23" src="${esc(active.icon)}">`:icon('Globe')}</span>
                <div class="ell"><b class="ell" dir="ltr" title="${esc(state.host)}">${esc(state.host)}</b><small>${!state.enabled?'Protection paused':o.ads===0?'Ads and trackers allowed':'Protection on'}</small></div>
                <button class="switch" role="switch" data-toggle="guard" aria-label="WebX Guard on this site" aria-checked="${state.enabled}"></button>
            </div>
            <div class="guardstat">${icon(state.enabled?'ShieldCheck':'ShieldOff')}<strong id="guard-count"></strong><span id="guard-label"></span></div>
        </div>
        ${state.enabled?`<details id="advanced" ${rulesOpen?'open':''}><summary>Site controls ${icon('ChevronDown')}</summary>
            ${select('ads','Ads and trackers',[[1,'Block ads and trackers'],[2,'Block more ad requests'],[0,'Allow ads and trackers']],o.ads)}
            ${select('cookies','Cookies',[[0,'Use browser cookie settings'],[1,'Restrict third-party cookies']],o.cookies)}
            ${o.cookies?'<p>Embedded pages can still read their own cookies.</p>':''}
            ${sw('Block scripts','scripts')}
            ${sw('Block known fingerprint scripts','fingerprints')}
            ${sw('Forget site data on close','forget')}
            <p>Changes reload this page. Blocking scripts can break video and sign-in.</p>
        </details>`:'<p>Turn on WebX Guard to restore your protection settings for this site.</p>'}`:
        `<div class="guardstat guard-ready">${icon('ShieldCheck')}<span>WebX Guard is ready</span></div><p>Open a site to see blocked requests and adjust protection for that site.</p>`)+
        `<div class="choices guard-actions">
          <button data-pane="filters">${icon('ListFilter')}Filter lists</button>
          <button id="guard-settings" data-pane="settings">${icon('Settings')}Settings</button>
        </div>
        <details id="guard-domains" hidden><summary>Sources of blocked requests ${icon('ChevronDown')}</summary><div id="guard-list"></div></details>`;
    if(site){
        $('guard-site').dataset.controls=controls;
        updateGuardCount();
    }
    $('guard-settings').onclick=e=>{e.stopPropagation();navigateSettings('webx://settings/guard')};
    box.querySelectorAll('[data-option]').forEach(el=>el.onchange=()=>send('option',{field:el.dataset.option,index:+el.value,id:active.id}));
    box.querySelectorAll('[data-opt]').forEach(el=>el.onclick=()=>send('option',{field:el.dataset.opt,index:o[el.dataset.opt]?0:1,id:active.id}));
}
function updateGuardCount(){
    $('guard-count').textContent=state.hits.toLocaleString();
    $('guard-label').textContent=state.hits===1?'request blocked on this page':'requests blocked on this page';
    const list=$('guard-list');
    $('guard-domains').hidden=!state.domains.length;
    if(list.dataset.domains!==state.domains.join(',')){
        list.dataset.domains=state.domains.join(',');
        list.innerHTML=state.domains.map(d=>`<div class="domain">${icon('ShieldCheck')}${esc(d)}</div>`).join('');
    }
}

function drawAudio(box){
    box.innerHTML=volumeBox()+`<p>Click the percentage to reset. Some players control their own volume. High gain can distort sound.</p>`+
        (active.url?`<hr><div class="line playback-heading"><b>Playback</b><button class="btn" title="Refresh video details" data-cmd="mediaInfo">${icon('RotateCw')}</button></div>
            <div class="play-info" id="play-info" role="status">Checking for video…</div>
            ${item('AudioLines','Resync playback','data-cmd="resync"','Ctrl+Shift+Y')}
            <p>A short seek can bring audio and video back in sync, even in fullscreen.</p>
            <div id="direct-area" hidden><hr><p>Reload at 100% to bypass WebX audio processing. You may lose your place.</p>
            <button class="secondary" id="direct-audio">Reload with direct audio</button></div>
            <hr>${item('Monitor','Hardware acceleration','id="graphics-link"',icon('ChevronRight'))}`:'');
    linkGain();
    if (active.url) {
        $('direct-audio').onclick=()=>{send('directAudio',{id:active.id});show('')};
        $('graphics-link').onclick=()=>navigateSettings('webx://settings/system');
        send('mediaInfo');
    }
}
function extraPane(box){
    switch(pane){
    case 'hub':drawHub(box);break;
    case 'guard':guardPane(box);break;
    case 'settings':drawSettings(box);break;
    case 'engines':drawSearchSettings(box);break;
    case 'emoji':emojiPicker(box);break;
    case 'audio':drawAudio(box);break;
    case 'share':
        box.innerHTML=item('Save','Save page as…','data-cmd="save"','Ctrl+S')+item('Copy','Copy link','data-cmd="copyUrl"')+item('Link','Copy clean link','id="clean"')+item('Star','<span id="share-bookmark-label"></span>','id="savestar"','Ctrl+D');
        mark();
        $('clean').onclick=()=>{send('copyClean',{value:active.url});show('')};
        $('savestar').onclick=star;break;
    case 'tools':
        box.innerHTML=`
          ${item('Search','Search tabs','data-pane="tabsearch"','Ctrl+Shift+A')}
          ${item('EyeOff','New private tab','data-cmd="private"')}
          ${item('Undo2','Reopen closed tab','data-cmd="reopen"','Ctrl+Shift+T')}
          ${item('SquarePen','Name this window','id="rename"')}
          <hr>${toggle('Vertical tabs','side',prefs.side)}
          ${item('Gauge','Performance','data-pane="memory"')}
          ${item('Monitor','Task manager','data-pane="tasks"','Shift+Esc')}
          ${item('Settings2','Search engines and site search','data-pane="engines"')}
          ${item('Palette','Customize new tab','data-pane="custom"')}
          ${active.url?item('AppWindow','Developer tools','data-cmd="tools"','F12'):''}
          <hr>${item('LayoutGrid','WebX menu','data-pane="hub"')}`;
        $('rename').onclick=()=>{
            box.innerHTML=`<label for="winname">Window name</label><input id="winname" class="field" maxlength="40" value="${esc(sessionStorage.getItem('window')||'')}"><button class="primary" id="settitle">Save name</button>`;
            $('winname').focus();
            $('settitle').onclick=()=>{
                const name=$('winname').value.trim();sessionStorage.setItem('window',name);
                send('title',{value:name});show('');
            };
        };
        break;
    case 'tabsearch':
    case 'tasks':{
        const tasks=pane==='tasks';
        box.innerHTML=tasks?'<p>Memory committed by each tab’s main renderer. Shared renderers may appear more than once.</p><div id="tablist"></div><button class="secondary" data-cmd="stats">Refresh</button>':'<input id="tabfilter" class="field" placeholder="Find a tab" aria-label="Find a tab"><div id="tablist"></div>';
        if(tasks)send('stats');
        function list(){
            const q=$('tabfilter')?.value.trim().toLowerCase()||'';
            const matches=state.tabs.filter(t=>(tasks||t.hidden===active.hidden) &&
                (t.title+' '+t.url).toLowerCase().includes(q));
            $('tablist').innerHTML=matches.map(t=>`<div class="record">
                <button class="item" data-wake="${t.id}">${icon(t.hidden?'EyeOff':t.sleeping?'Moon':'Globe')}
                    <span class="ell">${esc(t.title)}<small id="mem${t.id}">${tasks?'…':esc(t.url)}</small></span>
                </button><button class="btn" data-end="${t.id}" title="Close tab">${icon('X')}</button>
                </div>`).join('')||'<p>No matching tabs</p>';
        }
        if(!tasks){
            const input=$('tabfilter');
            input.oninput=list;
            function move(e){
                if(e.isComposing||e.altKey||e.ctrlKey||e.shiftKey)return;
                const buttons=[...$('tablist').querySelectorAll('[data-wake]')];
                if(!buttons.length)return;
                if(e.key==='Enter' && e.target===input){
                    e.preventDefault();buttons[0].click();return;
                }
                if(!['ArrowDown','ArrowUp'].includes(e.key))return;
                const items=[input,...buttons],i=items.indexOf(e.target);
                if(i<0)return;
                e.preventDefault();
                items[(i+(e.key==='ArrowDown'?1:-1)+items.length)%items.length].focus();
            }
            input.onkeydown=$('tablist').onkeydown=move;
            input.focus();
        }
        list();break;
    }
    case 'filters':
        box.innerHTML=`<h3>Domain list</h3><div class="guardstat">${icon('ListFilter')}<span>HaGeZi Multi NORMAL<br>${state.rules.toLocaleString()} domains</span></div>
        <p>WebX checks requests on this device. Updating downloads the latest domain list from GitHub.</p>
        <button class="primary" data-cmd="update" ${state.updating?'disabled':''}>${state.updating?'Updating…':'Update filter list'}</button><hr>${item('ShieldCheck','WebX Guard','data-pane="guard"')}`;break;
    case 'erase':
        box.innerHTML=`<p>Choose what to clear from regular browsing. This affects all sites.</p>
        <label class="checkrow"><input type="checkbox" checked value="1"> Browsing history</label>
        <label class="checkrow"><input type="checkbox" value="2"> Cookies and site storage</label>
        <label class="checkrow"><input type="checkbox" value="4"> Cached files</label>
        <p>Clearing cookies may sign you out. Bookmarks and preferences will stay.</p>
        <button class="primary" id="erase">Clear selected data</button>`;
        $('erase').onclick=()=>{
            const flags=[...box.querySelectorAll('input:checked')].reduce((s,e)=>s+Number(e.value),0);
            if(!flags){toast('Select at least one item');return}
            send('clear',{index:flags});show('');
        }; break;
    }
}


function playbackReport({id,video,adjusted}){
    if (pane!=='audio'||active.id!==id||!$('play-info'))return;
    $('direct-area').hidden=!adjusted && +$('gain').value===100;
    const box=$('play-info');
    if (!video) {
        box.textContent='No video detected. Start playback and refresh to check again.';
        return;
    }
    const {width,height,dropped,total,routed,playing}=video;
    box.innerHTML=`<div><strong>${width} × ${height}</strong><span>${playing?'Playing':'Paused'}</span></div>
        <div>WebX audio<span>${routed?'Processed':'Direct'}</span></div>
        ${total>=0?`<div>Dropped frames<span>${dropped.toLocaleString()} of ${total.toLocaleString()}</span></div>`:''}`;
}
