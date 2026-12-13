
'use strict';
function volumeBox(){
    return `<div class="sound"><div class="line">${icon('AudioLines')}<b>Tab volume</b><button id="level" title="Reset to 100%">${state.gain}%</button></div>
        <input type="range" id="gain" min="0" max="300" step="5" value="${state.gain}" aria-label="Tab volume" list="steps">
        <datalist id="steps"><option value="100"></option></datalist>
        <div class="scale"><span>Mute</span><span>100%</span><span>300%</span></div></div>`;
}
function linkGain(){
    const slider=$('gain');
    if(!slider)return;
    slider.oninput=()=>{
        $('level').textContent=slider.value+'%';
        send('gain',{id:active.id,index:+slider.value});
        if ($('direct-area') && +slider.value !== 100) $('direct-area').hidden=false;
    };
    slider.onchange=()=>{if(pane==='audio'&&active.url)send('mediaInfo')};
    $('level').onclick=()=>{slider.value=100;slider.oninput();slider.onchange()};
}
function drawHub(box){
    const grid=(name,label,attr)=>`<button ${attr}>${icon(name)}<span>${label}</span></button>`;
    const available=active.url?'':'disabled';
    box.innerHTML=`
        <button class="guardlink ${state.enabled?'':'paused'}" data-pane="guard">
            ${icon(state.enabled?'ShieldCheck':'ShieldOff')}<b>WebX Guard</b>
            <span>${!state.enabled?'Paused':state.hits?state.hits+' blocked':'Active'}</span>${icon('ChevronRight')}
        </button>
        <div class="quickgrid">
          ${grid('Plus','New tab','data-cmd="new" title="Ctrl+T"')}
          ${grid('AppWindow','Window','data-cmd="window" title="New window (Ctrl+N)"')}
          ${grid('EyeOff','Private','data-cmd="privateWindow" title="New private window (Ctrl+Shift+N)"')}
          ${grid('History','History','data-pane="history"')}
          ${grid('Bookmark','Bookmarks','data-pane="bookmarks"')}
          ${grid('Download','Downloads','data-cmd="downloads"')}
        </div>
        ${volumeBox()}
        <div class="line zoomline">${icon('Search')}<b>Zoom</b><button class="btn" data-zoom="-1" title="Zoom out" ${available}>${icon('Minus')}</button><button id="zoom" data-zoom="0" title="Reset zoom" ${available}>${state.zoom}%</button><button class="btn" data-zoom="1" title="Zoom in" ${available}>${icon('Plus')}</button><button class="btn" data-cmd="full" title="Full screen (F11)">${icon('Maximize')}</button></div>
        <hr>
        ${item('Gauge','Memory saver','data-pane="memory"',['Off','Balanced','Maximum'][prefs.memory])}
        ${item('Eraser','Delete browsing data','data-pane="erase"','Ctrl+Shift+Del')}
        ${active.url?item('Search','Find in page','data-cmd="find"','Ctrl+F')+item('Printer','Print','data-cmd="print"','Ctrl+P')+item('Share2','Save and share','data-pane="share"',icon('ChevronRight')):''}
        ${item('SlidersHorizontal','More tools','data-pane="tools"',icon('ChevronRight'))}
        <div class="hubfoot">${item('Settings','Settings','data-pane="settings"')}<button class="btn" title="Exit WebX window" data-cmd="quit">${icon('X')}</button></div>`;
    linkGain();
}
function guardPane(box){
    const o=state.options||{},site=!!active.url;
    const rulesOpen=$('advanced')?.open??true;
    const select=(field,options,value)=>`<select data-option="${field}" aria-label="${field}">${options.map(([i,text])=>`<option value="${i}" ${+value===i?'selected':''}>${text}</option>`).join('')}</select>`;
    const sw=(label,key)=>`<div class="line"><b>${label}</b><button role="switch" aria-label="${label}" class="switch" aria-checked="${!!o[key]}" data-opt="${key}"></button></div>`;
    box.innerHTML=site?`
        <div class="guardhead"><span>${active.icon?`<img alt="" width="23" src="${esc(active.icon)}">`:icon('Globe')}</span>
            <div class="ell"><b class="ell" dir="ltr">${esc(state.host)}</b><small>${state.enabled?'Protection on':'Paused for this site'}</small></div>
            <button class="switch" role="switch" data-toggle="guard" aria-label="WebX Guard on this site" aria-checked="${state.enabled}"></button>
        </div>
        <div class="guardstat">${icon('ShieldCheck')}<strong>${state.hits.toLocaleString()}</strong><span>${state.hits===1?'request':'requests'} blocked<br>on this page</span></div>
        ${state.enabled?`<details id="advanced" ${rulesOpen?'open':''}><summary>Advanced protection</summary>
        ${select("ads",[[1,'Block ads and trackers'],[2,'Block more ad requests'],[0,'Allow ads and trackers']],o.ads)}
        ${sw('Block scripts','scripts')}
        ${sw('Block known fingerprint scripts','fingerprints')}
        ${select("cookies",[[0,'Use browser cookie settings'],[1,'Restrict third-party cookies']],o.cookies)}
        ${o.cookies?'<p>Restricts cookies sent with cross-site requests. Embedded pages can still read their own cookies.</p>':''}
        ${sw('Forget site data on close','forget')}
        <p>Changes reload this page. Blocking scripts can break video and sign-in.</p></details>`:'<p>Switch Guard on to restore your protection settings for this site.</p>'}`:
        `<div class="guardstat">${icon('ShieldCheck')}<span>WebX Guard is ready</span></div><p>Open a website to adjust its protection and see which domains are blocked.</p>`;
    box.innerHTML+=`<div class="choices"><button data-pane="filters">Filter lists</button><button data-pane="settings">Settings</button></div>
       ${state.domains.length?`<hr><h3>Blocked domains</h3>${state.domains.map(d=>`<div class="domain">${icon('ShieldCheck')}${esc(d)}</div>`).join('')}`:''}`;
    box.querySelectorAll('[data-option]').forEach(el=>el.onchange=()=>send('option',{field:el.dataset.option,index:+el.value,id:active.id}));
    box.querySelectorAll('[data-opt]').forEach(el=>el.onclick=()=>send('option',{field:el.dataset.opt,index:o[el.dataset.opt]?0:1,id:active.id}));
}
function extraPane(box){
    switch(pane){
    case 'hub':drawHub(box);break;
    case 'guard':guardPane(box);break;
    case 'settings':drawSettings(box);break;
    case 'engines':drawSearchSettings(box);break;
    case 'emoji':emojiPicker(box);break;
    case 'audio':
        box.innerHTML=volumeBox()+`<p>Click the percentage to return to 100%. Some players control their own volume. High boost can distort sound.</p>`+
          (active.url?`<hr><div class="line"><b>Playback</b><button class="btn" title="Refresh video details" data-cmd="mediaInfo">${icon('RotateCw')}</button></div>
            <div class="play-info" id="play-info" role="status">Checking for video…</div>
            ${item('AudioLines','Resync playback','data-cmd="resync"','Ctrl+Shift+Y')}
            <p>Tries a short seek to bring sound and picture back together. Works in fullscreen, too.</p>
            <div id="direct-area" hidden><hr><p>Reload at 100% to remove WebX audio processing. Your place may be lost.</p>
            <button class="secondary" id="direct-audio">Reload with direct audio</button></div>
            <hr>${item('Monitor','Hardware acceleration','id="graphics-link"',icon('ChevronRight'))}`:'');
        linkGain();
        if (active.url) {
            $('direct-audio').onclick=()=>{send('directAudio',{id:active.id});show('')};
            $('graphics-link').onclick=()=>navigateSettings('webx://settings/system');
            send('mediaInfo');
        }
        break;
    case 'share':
        box.innerHTML=item('Save','Save page as…','data-cmd="save"','Ctrl+S')+item('Copy','Copy link','data-cmd="copyUrl"')+item('Link','Copy clean link','id="clean"')+item('Star','Bookmark this page','id="savestar"');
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
            $('tablist').innerHTML=state.tabs.filter(t=>(t.title+t.url).toLowerCase().includes(q)).map(t=>`<div class="record"><button class="item" data-wake="${t.id}">${icon(t.sleeping?'Moon':'Globe')}<span class="ell">${esc(t.title)}<small id="mem${t.id}">${tasks?(t.url?'…':'Start page'):esc(t.url)}</small></span></button><button class="btn" data-end="${t.id}" title="Close tab">${icon('X')}</button></div>`).join('')||'<p>No matching tabs</p>';
        }
        if(!tasks){$('tabfilter').oninput=list;$('tabfilter').focus()}
        list();break;
    }
    case 'filters':
        box.innerHTML=`<h3>Domain list</h3><div class="guardstat"><span>HaGeZi Multi NORMAL<br>${state.rules.toLocaleString()} domains</span></div>
        <p>WebX checks requests locally. Ads served by the site itself can still appear.</p>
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
