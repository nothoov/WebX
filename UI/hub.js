'use strict';

function volumeBox(){
    const menu=pane==='hub';
    const nudge=(step,label,glyph)=>`<button class="btn" data-gain-step="${step}" title="${label}" aria-label="${label}">${icon(glyph)}</button>`;
    return `<div class="sound">
        <div class="line">${icon('Volume2')}<b><span>Tab volume</span><span>Volume</span></b>
            ${menu?`<button id="hub-eq" class="${state.eqEnabled?'on':''}" title="Open equalizer" aria-label="Open equalizer, currently ${state.eqEnabled?'on':'off'}">EQ</button>`:''}
            <button id="level" title="Reset to 100%"><span>${state.gain}%</span>${menu?'':icon('Undo2')}</button>
        </div>
        <div class="gain-controls">
            ${menu?'':nudge(-5,'Lower volume by 5%','Minus')}
            <div class="gain-track">
                <input type="range" id="gain" min="0" max="300" step="1" value="${state.gain}" aria-label="Tab volume" list="steps">
                <datalist id="steps"><option value="100"></option></datalist>
                <div class="scale" aria-hidden="true"><span>Mute</span><span>100%</span><span>200%</span><span>300%</span></div>
            </div>
            ${menu?'':nudge(5,'Raise volume by 5%','Plus')}
        </div>
    </div>`;
}
function displayGain(value){
    const slider=$('gain'),level=$('level');
    const label=value+'%';
    slider.value=value;
    level.firstElementChild.textContent=label;
    level.setAttribute('aria-label','Volume '+label+', reset to 100%');
    slider.setAttribute('aria-valuetext',label);
    slider.style.setProperty('--fill',value/3+'%');
    for(const b of document.querySelectorAll('[data-gain-step]'))
        b.disabled=slider.value===(+b.dataset.gainStep<0?slider.min:slider.max);
}
function linkGain(onChange){
    const slider=$('gain');
    displayGain(state.gain);
    slider.oninput=()=>{
        state.gain=+slider.value;
        displayGain(state.gain);
        send('gain',{id:active.id,index:state.gain});
        onChange?.();
    };
    slider.onchange=onChange;
    $('level').onclick=()=>{slider.value=100;slider.oninput()};
    for(const b of document.querySelectorAll('[data-gain-step]'))b.onclick=()=>{
        slider.value=slider.valueAsNumber+Number(b.dataset.gainStep);
        slider.oninput();
        if(b.disabled)slider.focus();
    };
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
        ${active.url?item('Search','Find in page','data-cmd="find"','Ctrl+F')+
          item('BookOpen','Reader view','data-cmd="reader"','Alt+R')+
          item('Printer','Print','data-cmd="print"','Ctrl+P')+
          item('Share2','Save and share','data-pane="share"',icon('ChevronRight'))+'<hr>':''}
        ${active.hidden?'':item('LayoutGrid','Extensions','id="hub-extensions"',icon('ChevronRight'))}
        ${item('Gauge','Memory saver','data-pane="memory"',['Off','Balanced','Maximum'][prefs.memory])}
        ${active.url?item('Columns2','Split view','data-pane="split"',state.sideTab?'On':icon('ChevronRight')):''}
        ${item('Eraser','Delete browsing data','data-pane="erase"','Ctrl+Shift+Del')}
        ${item('Search','Command palette','data-pane="commands"','Ctrl+K')}
        ${active.url?item('SlidersHorizontal','Page tools','data-pane="studio"',icon('ChevronRight')):''}
        ${item('SlidersHorizontal','More tools','data-pane="tools"',icon('ChevronRight'))}
        </div>
        <div class="hubfoot">
            ${item('Settings','Settings','data-pane="settings"')}
            <button title="Stop playback and exit this window" data-cmd="quit">Exit WebX</button>
        </div>`;
    linkGain();
    if($('hub-extensions'))$('hub-extensions').onclick=()=>navigateSettings('webx://settings/extensions');
    $('hub-eq').onclick=()=>{show('audio');$('eq-toggle').focus()};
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

const eqFrequencies=[60,250,1000,4000,12000];
const eqPresets={
    Flat:[0,0,0,0,0],
    'Bass boost':[6,3,0,0,0],
    'Clear speech':[-4,-2,2,4,1],
    Warm:[3,2,0,-1,-2],
    Bright:[-2,-1,0,2,4]
};
function equalizerBox(){
    return `<div class="line eq-heading">${icon('SlidersHorizontal')}
        <b><label for="eq-toggle">Equalizer</label></b>
        <button class="switch" id="eq-toggle" role="switch" aria-checked="${!!state.eqEnabled}" aria-controls="eq-controls"></button>
    </div>
    <div id="eq-controls" ${state.eqEnabled?'':'hidden'}>
        <div class="eq-actions">
            <select id="eq-preset" aria-label="Equalizer preset">
                ${Object.keys(eqPresets).map(name=>`<option>${name}</option>`).join('')}
                <option disabled>Custom</option>
            </select>
            <button id="eq-reset" aria-label="Reset equalizer to flat">${icon('Undo2')} Reset</button>
        </div>
        <div id="eq-bands" role="group" aria-label="Equalizer bands, minus 12 to plus 12 decibels">
            ${eqFrequencies.map(hz=>`<div class="eq-band">
                <span aria-hidden="true"></span>
                <input type="range" min="-12" max="12" step="1" data-hz="${hz}" aria-label="${hz} Hz" aria-orientation="vertical" list="eq-flat">
                <span aria-hidden="true">${hz<1000?hz+' Hz':hz/1000+' kHz'}</span>
            </div>`).join('')}
        </div>
        <datalist id="eq-flat"><option value="0"></option></datalist>
    </div>`;
}
function eqName(bands){
    return Object.keys(eqPresets).find(name=>eqPresets[name].every((db,i)=>db===bands[i]))||'Custom';
}
function displayEqualizer(enabled,bands){
    $('eq-controls').hidden=!enabled;
    $('eq-toggle').setAttribute('aria-checked',String(enabled));
    $('eq-preset').value=eqName(bands);
    $('eq-bands').querySelectorAll('input').forEach((slider,i)=>{
        const db=bands[i],value=(db>0?'+':'')+db+' dB';
        if(slider.previousElementSibling.textContent===value)return;
        slider.value=db;
        slider.setAttribute('aria-valuetext',value);
        slider.previousElementSibling.textContent=value;
        slider.style.setProperty('--position',(12-db)/24*100+'%');
    });
}
function eqLevels(){
    return Array.from($('eq-bands').querySelectorAll('input'),slider=>+slider.value);
}
function linkEqualizer(onChange){
    const controls=$('eq-controls'),preset=$('eq-preset');
    function apply(bands,enabled=true){
        displayEqualizer(enabled,bands);
        state.eqEnabled=enabled;
        state.bands=bands;
        send('eq',{id:active.id,eqEnabled:enabled,bands});
        onChange();
    }
    displayEqualizer(!!state.eqEnabled,state.bands||eqPresets.Flat);
    $('eq-toggle').onclick=()=>apply(eqLevels(),controls.hidden);
    preset.onchange=()=>apply(eqPresets[preset.value]);
    $('eq-reset').onclick=()=>apply(eqPresets.Flat);
    for(const slider of $('eq-bands').querySelectorAll('input'))slider.oninput=()=>apply(eqLevels());
}
function audioOptions(){
    return `<details class="audio-option" id="delay-controls">
        <summary class="line">${icon('Clock3')}<b>Audio delay</b><small id="delay-value"></small>${icon('ChevronDown')}</summary>
        <div class="delay-row">
            <input id="delay" type="range" min="0" max="1000" step="10" aria-label="Audio delay" aria-describedby="delay-help">
            <button id="delay-reset" aria-label="Reset audio delay to zero">${icon('Undo2')} Reset</button>
        </div>
        <p id="delay-help">If sound comes before the picture, delay it by up to one second.</p>
    </details>
    <details class="audio-option" id="audio-site" hidden>
        <summary class="line">${icon('Save')}<b>Site preset</b><small id="site-preset-status"></small>${icon('ChevronDown')}</summary>
        <div id="audio-origin" dir="ltr"></div>
        <p id="audio-preview"></p>
        <div class="audio-actions">
            <button id="site-apply" aria-describedby="audio-preview"></button>
            <button id="site-save">Save preset</button>
            <button id="site-forget">Forget</button>
        </div>
    </details>`;
}
function displayDelay(ms){
    $('delay').value=ms;
    $('delay').setAttribute('aria-valuetext',ms+' milliseconds');
    $('delay-value').textContent=ms+' ms';
}
function linkDelay(onChange){
    const delay=$('delay');
    displayDelay(state.delayMs||0);
    delay.oninput=()=>{
        state.delayMs=+delay.value;
        displayDelay(state.delayMs);
        send('delay',{id:active.id,index:state.delayMs});
        onChange();
    };
    $('delay-reset').onclick=()=>{delay.value=0;delay.oninput()};
}
function audioOrigin(){
    return active.hidden||state.privateWindow||active.busy?'':permissionOrigin();
}
function readSiteAudio(key){
    const saved=read(key,null);
    if(!saved)return null;
    const {gain,eqEnabled,bands,delayMs}=saved;
    const inRange=(n,min,max)=>Number.isInteger(n)&&n>=min&&n<=max;
    if(!inRange(gain,0,300)||typeof eqEnabled!=='boolean'||!Array.isArray(bands)||
        bands.length!==5||!bands.every(db=>inRange(db,-12,12))||!inRange(delayMs,0,1000)||delayMs%10)return null;
    return {gain,eqEnabled,bands,delayMs};
}
// Saved settings belong to one exact origin. Preview them before applying,
// even on a return visit, so a page can never turn up the volume on its own.
function syncAudioSite(refresh=false){
    const site=$('audio-site');
    if(!site)return;
    const origin=audioOrigin();
    if(!refresh&&site.dataset.origin===origin)return;
    if(site.dataset.origin!==origin){
        site.open=false;
        delete site.dataset.applying;
    }
    site.dataset.origin=origin;
    site.hidden=!origin;
    $('audio-origin').textContent=origin;
    const key='audioSite:'+origin;
    const saved=origin?readSiteAudio(key):null;
    const apply=$('site-apply'),store=$('site-save'),forget=$('site-forget');
    $('site-preset-status').textContent=saved?'Saved':'';
    $('audio-preview').textContent=saved?
        saved.gain+'% volume · '+(saved.eqEnabled?eqName(saved.bands):'EQ off')+' · '+saved.delayMs+' ms delay':
        'Save volume, EQ and delay for this site. Choose when to apply them.';
    apply.hidden=forget.hidden=!saved;
    apply.textContent=saved?'Apply '+saved.gain+'%':'';
    store.textContent=saved?'Update':'Save preset';
    store.setAttribute('aria-label',saved?'Update site preset with current settings':'Save preset for this site');
    function current(){
        if(!origin||origin!==audioOrigin()||!site.isConnected)return false;
        if(JSON.stringify(saved)===JSON.stringify(readSiteAudio(key)))return true;
        syncAudioSite(true);
        toast('The site preset changed. Review it and try again.');
        return false;
    }
    store.onclick=()=>{
        if(!current())return;
        const settings={gain:+$('gain').value,eqEnabled:!$('eq-controls').hidden,bands:eqLevels(),delayMs:+$('delay').value};
        if(!save(key,settings))return;
        syncAudioSite(true);
        toast('Site preset saved');
    };
    apply.onclick=()=>{
        if(!saved||!current())return;
        site.dataset.applying=origin;
        send('applyAudio',{id:active.id,url:origin,...saved});
    };
    forget.onclick=()=>{
        if(!saved||!current())return;
        try{localStorage.removeItem(key)}
        catch{toast('WebX couldn’t remove the site preset.');return}
        syncAudioSite(true);
        store.focus();
        toast('Site preset removed');
    };
}
window.addEventListener('storage',e=>{
    if(pane==='audio'&&(!e.key||e.key==='audioSite:'+audioOrigin()))syncAudioSite(true);
});
function audioApplied({id,url,ok,gain,eqEnabled,bands,delayMs}){
    const site=$('audio-site');
    if(!site||active.id!==id||site.dataset.applying!==url||url!==audioOrigin())return;
    delete site.dataset.applying;
    if(!ok){toast('Couldn’t apply the preset. Wait for the page to finish loading.');return}
    Object.assign(state,{gain,eqEnabled,bands,delayMs});
    displayGain(gain);
    displayEqualizer(eqEnabled,bands);
    displayDelay(delayMs);
    send('mediaInfo');
    toast('Site preset applied at '+gain+'%');
}
function audioAdjusted(){
    return +$('gain').value!==100||+$('delay').value>0||!$('eq-controls').hidden&&eqLevels().some(Boolean);
}
function drawAudio(box){
    box.innerHTML=item('Music','Music player','data-cmd="music"','Ctrl+Shift+M')+
        item('AppWindow','Minimize WebX to tray','data-cmd="tray"')+'<hr>'+
        volumeBox()+equalizerBox()+audioOptions()+
        (active.url?`<p>Some players limit boost. High volume can distort sound.</p>`:
        `<p>These settings apply to media you open in this tab.</p>`)+
        (active.url?`<hr><div class="line playback-heading"><b>Playback</b><button class="btn" title="Refresh video details" data-cmd="mediaInfo">${icon('RotateCw')}</button></div>
            <div class="play-info" id="play-info" role="status">Checking for video…</div>
            ${item('AppWindow','<span id="pip-label">Picture in picture</span>','id="mini-player" title="Picture in picture" hidden')}
            ${item('AudioLines','Resync playback','data-cmd="resync"','Ctrl+Shift+Y')}
            <div id="direct-area" hidden><hr><p>Reload at 100% with EQ and delay off. You may lose your place.</p>
            <button class="secondary" id="direct-audio">Reload with direct audio</button></div>
            <hr>${item('Monitor','Hardware acceleration','id="graphics-link"',icon('ChevronRight'))}`:'');
    const direct=$('direct-area');
    let refresh;
    // Inspect the video and its frames once the live controls settle.
    const onChange=()=>{
        if(!direct)return;
        delete $('audio-site').dataset.applying;
        if(audioAdjusted())direct.hidden=false;
        clearTimeout(refresh);
        refresh=setTimeout(()=>{if(direct.isConnected)send('mediaInfo')},180);
    };
    linkGain(onChange);
    linkEqualizer(onChange);
    linkDelay(onChange);
    syncAudioSite();
    $('gain').focus({preventScroll:true});
    if (active.url) {
        $('mini-player').onclick=()=>send('pip',{id:active.id});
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
        box.insertAdjacentHTML('beforeend','<hr><h3>Media on this page</h3>'+
            item('Download','Save video as MP4…','data-format="mp4"')+item('AudioLines','Save audio as MP3…','data-format="mp3"')+
            (state.playlist?item('Download',esc(state.playlist)+' as MP4…','data-playlist data-format="mp4"')+
                item('AudioLines',esc(state.playlist)+' as MP3…','data-playlist data-format="mp3"'):'')+
            '<p>For public media you have permission to save. Protected and signed-in players may be unavailable.</p>');
        for(const b of box.querySelectorAll('[data-format]'))b.onclick=()=>{show('');send(b.hasAttribute('data-playlist')?'mediaPlaylist':'mediaFile',{field:b.dataset.format,id:active.id})};
        mark();
        $('clean').onclick=()=>{send('copyClean',{value:active.url});show('')};
        $('savestar').onclick=star;break;
    case 'tools':
        box.innerHTML=`
          ${item('Search','Search tabs','data-pane="tabsearch"','Ctrl+Shift+A')}
          ${item('EyeOff','New private tab','data-cmd="private"')}
          ${active.hidden?'':item('FolderOpen','Workspaces and tab library','data-pane="library"',icon('ChevronRight'))}
          ${active.hidden||!prefs.saveHistory?'':item('Undo2','Reopen closed tab','data-cmd="reopen"','Ctrl+Shift+T')}
          ${active.hidden?'':item('AppWindow','Profiles and website apps','data-open-profiles=""')}
          ${active.hidden||active.busy||!active.url.startsWith('https://')?'':item('AppWindow','Save and open as app','data-app-launch=""')}
          ${item('Palette','Customize toolbar','data-pane="toolbar"')}
          ${item('Monitor','Live performance','data-pane="performance"')}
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
    case 'tasks':drawTasks(box);break;
    case 'tabsearch':{
        box.innerHTML='<input id="tabfilter" class="field" placeholder="Find a tab" aria-label="Find a tab"><div id="tablist"></div>';
        function list(){
            const q=$('tabfilter')?.value.trim().toLowerCase()||'';
            const matches=state.tabs.filter(t=>t.hidden===active.hidden &&
                (t.title+' '+t.url).toLowerCase().includes(q));
            $('tablist').innerHTML=matches.map(t=>`<div class="record">
                <button class="item" data-wake="${t.id}">${icon(t.hidden?'EyeOff':t.sleeping?'Moon':'Globe')}
                    <span class="ell">${esc(t.title)}<small>${esc(t.url)}</small></span>
                </button><button class="btn" data-end="${t.id}" title="Close tab">${icon('X')}</button>
                </div>`).join('')||'<p>No matching tabs</p>';
        }
        {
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
        <p>Update the domain list from GitHub.</p>
        <div class="guardstat">${icon('ShieldCheck')}<span>Network and page filters<br>${state.engineRules?state.engineRules.toLocaleString()+' rules':'Engine unavailable'}</span></div>
        <p>WebX updates these filters with the browser.</p>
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
    $('direct-area').hidden=!adjusted&&!audioAdjusted();
    $('mini-player').hidden=!video?.canPip&&!video?.pip;
    $('pip-label').textContent=video?.pip?'Exit picture in picture':'Picture in picture';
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
