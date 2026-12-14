
'use strict';
const $ = id => document.getElementById(id);
const send = (cmd, data={}) => window.chrome.webview.postMessage({cmd,...data});
const icon = name => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${icons[name]||''}</svg>`;
const esc = s => String(s ?? '').replace(/[&<>"']/g,x=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[x]));
const read = (k, fallback) => { try {return JSON.parse(localStorage.getItem(k)) ?? fallback} catch{return fallback} };
const save = (k,value) => {try {localStorage.setItem(k,JSON.stringify(value))} catch {toast("WebX couldn't save your changes")}};
const providers=['Google','DuckDuckGo','Bing'];
const prefs = {...initialPrefs,...read('preferences',{})};
const defaults = [
    ['GitHub','https://github.com/','github'],['YouTube','https://www.youtube.com/','youtube'],
    ['Gmail','https://mail.google.com/','gmail'],['Reddit','https://www.reddit.com/','reddit'],
    ['Spotify','https://open.spotify.com/','spotify']
];
let shortcuts = read('shortcuts',defaults), bookmarks = read('bookmarks',[]), historyLog = read('history',[]);
let pane='', active={}, state={tabs:[]}, drag=null, toastTimer, lastTabs='', edit=-1, lastGuard='';
let editing=false;
function toast(text) {
    text=String(text??'');
    $('toast').textContent = text;
    $('toast').hidden=false;
    $('tabs').querySelector('.active')?.scrollIntoView({block:'nearest',inline:'nearest'});
    clearTimeout(toastTimer);
    toastTimer=setTimeout(()=>$('toast').hidden=true,Math.min(6500,Math.max(2500,text.length*65)));
}
function layout(){
    if(state.full)return;
    const rect=$('surface').getBoundingClientRect(), d=devicePixelRatio;
    send('layout',{catalog:pane==='settings',manager:document.body.classList.contains('downloads-wide'),top:Math.round(rect.top*d),left:Math.round(rect.left*d),right:Math.round((innerWidth-rect.right)*d)});
}
function chromePrefs(){
    updatePreferences();
    document.body.classList.toggle('side',prefs.side);
    document.body.classList.toggle('light',prefs.light);
    document.body.dataset.wall=prefs.wall;

    if(prefs.side) $('vertical').append($('row'));
    else $('drag').before($('row'));
    $('engine').innerHTML=brands[prefs.engine.toLowerCase()]+icon('ChevronDown');
    $('search').placeholder='Search with '+prefs.engine+' or enter a URL';
    $('tabs').setAttribute('aria-orientation',prefs.side?'vertical':'horizontal');
    $('engines').innerHTML=providers.map(p=>`<button role="menuitem" data-engine="${p}">${brands[p.toLowerCase()]}${p}${p===prefs.engine?icon('Check'):''}</button>`).join('');
    $('clock').hidden=!prefs.clock;
    $('shortcuts').hidden=!prefs.quick;
    drawSavedBar();
    layout();
}
function change(key,value){
    prefs[key]=value;
    save('preferences',prefs);
    chromePrefs();
    if(key==='memory') send('memory',{index:value});
    if(pane==='custom'||pane==='tools'||pane==='memory')drawPane();
    if(key==='startup') saveSession();
    if(key==='fullurl'&&!editing)addressUI();
}
function drawLinks(){
    $('shortcuts').innerHTML=shortcuts.map(([name,url,brand],i)=>`<div class="quick" data-link="${i}" title="${esc(url)}">
        <button class="tile" aria-label="${esc(name)}">${brands[brand]||esc(name[0].toUpperCase())}</button>
        <span class="caption ell">${esc(name)}</span>
        <button class="edit" data-edit="${i}" title="Edit shortcut" aria-label="Edit ${esc(name)}">${icon('Pencil')}</button>
    </div>`).join('') + (shortcuts.length<10?`<div class="quick added" data-edit="-1">
        <button class="tile" aria-label="Add shortcut">${icon('Plus')}</button><span class="caption ell">Add</span>
    </div>`:'');
}
function clock(){
    const now=new Date();
    $('time').textContent=now.toLocaleTimeString([], {hour:'numeric',minute:'2-digit'});
    $('date').textContent=now.toLocaleDateString([], {weekday:'long',month:'long',day:'numeric'});
}
function drawTabs(){
    const next=JSON.stringify([state.active,state.tabs]);
    if(next===lastTabs||drag!==null) return;
    lastTabs=next;
    $('tabtotal').textContent=state.tabs.length;
    $('tabfind').setAttribute('aria-label','Search tabs, '+state.tabs.length+' open');
    $('tabs').innerHTML=state.tabs.map(t=>{
        if(sections.has(t.id))t={...t,title:'Settings',icon:'mark.png'};
        const logo=t.sleeping?icon('Moon'):t.busy?'<i class="spin"></i>':t.icon?`<img src="${esc(t.icon)}" alt="">`:t.url?icon("Globe"):'<img src="mark.png" alt="">';
        return `<div class="tab ${t.id===state.active?'active':''} ${t.sleeping?'asleep':''}" role="tab" tabindex="${t.id===state.active?0:-1}" aria-label="${esc(t.title)}" aria-selected="${t.id===state.active}" draggable="true" data-tab="${t.id}" title="${t.sleeping?'Sleeping · ':''}${esc(t.title)}">
            ${logo}${t.hidden?`<span class="private-icon">${icon('EyeOff')}</span>`:''}<b dir="auto">${esc(t.hidden&&!t.url&&!sections.has(t.id)?'Private tab':t.title)}</b>
            ${t.muted||t.audio?`<button data-cmd="mute" title="${t.muted?'Unmute':'Mute'}">${icon(t.muted?'VolumeX':'Volume2')}</button>`:''}
            <button data-cmd="close" title="Close tab (Ctrl+W)">${icon('X')}</button>
        </div>`;
    }).join('');
    $('tabs').querySelector('.active')?.scrollIntoView({block:'nearest',inline:'nearest'});
}
function mark(){
    drawSavedBar();
    const star=$('star'),saved=!!active.url&&bookmarks.some(b=>b.url===active.url);
    star.classList.toggle('saved',saved);
    star.disabled=!active.url;
    star.title=saved?'Remove bookmark (Ctrl+D)':'Bookmark this page (Ctrl+D)';
    star.setAttribute('aria-label',star.title);
    star.setAttribute('aria-pressed',String(saved));
}
function render(next){
    const initial=!active.id, changed = active.id!==next.active, resized = state.full!==next.full;
    const tabCount=state.tabs.length;
    const old=state.tabs.map(t=>t.url).join(' ');
    state=next;active=state.tabs.find(t=>t.id===state.active);
    if(changed){syncDownloads();refreshUpdates()}
    if(!changed && pane==='siteinfo')syncSiteInfo();
    if(changed){
        dismissContext();
        editing=false;
        $('search').value='';
        hideHomeMatches();
        $('engines').hidden=true;
        if (pane) show('',true);
    }
    if(changed&&openingSection){
        sections.set(active.id,{stack:[openingSection],index:0,dedicated:true});
        openingSection='';
    }
    for(const key of sections.keys()) if(!state.tabs.some(t=>t.id===key))sections.delete(key);
    if(changed&&sections.has(active.id))show('settings');
    if (!editing || changed) $('url').value=displayAddress(currentAddress());
    if(initial && next.startup)restoreStart();
    else if(!initial&&old!==state.tabs.map(t=>t.url).join(' '))saveSession();
    $('start').hidden=!!active.url;
    document.querySelector('#toolbar [data-pane=audio]').classList.toggle('boost',state.gain!==100);
    document.querySelector('#toolbar [data-pane=audio]').title='Tab volume · '+state.gain+'%';
    $('private').hidden=!active.hidden;
    document.body.classList.toggle('is-private',active.hidden);
    $('private').title=state.privateWindow?'Private window':'Private tab';
    $('open-private').hidden=active.hidden;
    $('search').placeholder=active.hidden?'Search privately or enter a URL':'Search with '+prefs.engine+' or enter a URL';
    $('url').placeholder=active.hidden?'Search privately or enter web address':'Search or enter web address';
    $('back').disabled=!next.back&&!document.body.classList.contains('downloads-wide');
    $('forward').disabled=!next.forward;
    $('reload').disabled=!active.url;
    $('reload').innerHTML=icon(active.busy?'X':'RotateCw');
    $('reload').title=active.busy?'Stop (Esc)':'Reload (Ctrl+R)';
    $('protocol').innerHTML=icon(!active.url?'Search':active.url.startsWith('http:')?'CircleAlert':'Globe');
    $('protocol').title=active.url?(active.url.startsWith('http:')?'Unencrypted HTTP · ':'')+'Site information and permissions':'Search';
    $('protocol').setAttribute('aria-label',$('protocol').title);
    $('reload').setAttribute('aria-label',$('reload').title);
    $('maximize').setAttribute('aria-label',state.maximized?'Restore':'Maximize');
    document.body.classList.toggle('navigating',!!active.busy && !!active.url);
    $('protect').firstElementChild.innerHTML=icon(next.enabled?'ShieldCheck':'ShieldOff');
    $('protect').classList.toggle('off',!next.enabled);
    $('count').textContent=next.hits>0?(next.hits>999?'999+':next.hits):'';
    $('protect').title=next.enabled?`WebX Guard · ${next.hits} blocked on this page`:'WebX Guard is off for this site';
    $('maximize').innerHTML=icon(state.maximized?'Copy':'Square');
    $('maximize').title=state.maximized?'Restore':'Maximize';
    // Site WebViews fill the native window over this shell. Keep its toolbar
    // laid out underneath for the first frame after leaving a fullscreen video.
    document.body.classList.toggle('full',state.full&&!active.url);
    drawTabs();mark();
    if(pane==='settings'){syncSettings();addressUI()}
    if(pane==='memory'||pane==='filters'||(pane==='tasks'&&tabCount!==state.tabs.length))drawPane();
    if(pane==='tabsearch'&&tabCount!==state.tabs.length)$('tabfilter').oninput();
    if(pane==='guard'){
        const key=JSON.stringify([state.enabled,state.rules,state.hits,state.updating,state.host,state.domains,state.options]);
        if(lastGuard!==key){lastGuard=key;drawPane()}
    }
    if(pane==='hub'&&$('zoom')) $('zoom').textContent=state.zoom+'%';
    if(state.full&&pane)show('');
    if(changed||resized) layout();
}
function star(){
    if(!active.url||pane==='settings') return;
    const found=bookmarks.findIndex(b=>b.url===active.url);
    if(found===-1){
        bookmarks.unshift({title:active.title,url:active.url});toast('Bookmark saved');
    }else{bookmarks.splice(found,1);toast('Bookmark removed')}
    save('bookmarks',bookmarks);mark();
    if(pane==='bookmarks') drawPane();
}
function focusAddress(){
    $('url').focus();
    $('url').select();
}
function go(text, newlink=false){
    if(!text.trim()) return;
    if(navigateSettings(text,newlink))return;
    editing=false; $('url').blur(); $('search').blur();
    show('');$('engines').hidden=true;
    send(newlink?'newlink':'navigate',{url:expandSiteSearch(text.trim()),provider:prefs.engine});
}

const panes = {
    siteinfo:['SlidersHorizontal','Site permissions'],
    hub:['LayoutGrid','WebX'],tools:['SlidersHorizontal','More tools'],tasks:['Monitor','Task manager'],filters:['ListFilter','Filter lists'],
    engines:['Search','Search engines and site search'],emoji:['Sparkles','Emoji'],share:['Share2','Save and share'],
    tabsearch:['Search','Search tabs'],audio:['AudioLines','Audio boost'],erase:['Eraser','Delete browsing data'],
    bookmarks:['Bookmark','Bookmarks'],history:['History','History'],settings:['Settings2','WebX settings'],
    memory:['Gauge','Memory saver'],custom:['Palette','Customize'],guard:['ShieldCheck','WebX Guard'],downloads:['Download','Downloads'],
    shortcut:['SquarePen','Shortcut'],more:['Ellipsis','WebX']
};
function closeTransient(){
    if(['hub','audio','guard','tools','more','tabsearch','share','emoji','siteinfo'].includes(pane))show('');
}
document.addEventListener('pointerdown',e=>{
    if(!e.target.closest('#panel,header [data-pane],#brand,#protocol'))closeTransient();
},true);
function show(name,switching=false){
    if(pane==='downloads')stopLinkReview();
    if(name==='settings'){$('url').blur();editing=false}
    dismissContext();
    if(document.body.classList.contains('downloads-wide'))setDownloadManager(false);
    if(name==='settings'&&active.url){
        openingSection='home';send('new');return;
    }
    if(!switching&&pane==='settings'&&name!=='settings'&&sections.has(active.id)){
        sections.delete(active.id);
        lastTabs='';drawTabs();
        $('url').value=displayAddress(active.url);
        $('protocol').innerHTML=icon('Search');$('protocol').title='Search';
        $('back').disabled=!state.back;$('forward').disabled=!state.forward;$('reload').disabled=!active.url;
    }
    pane=name;
    $('engines').hidden=true;
    $('panel').hidden=!name;
    $('panel').classList.toggle('catalog',name==='settings');
    $('panel').classList.toggle('hub',name==='hub');
    document.body.classList.toggle('catalogOpen',name==='settings');
    document.body.classList.toggle('floating',!active.url&&['hub','audio','guard'].includes(name));
    if(!name)$('content').replaceChildren();
    for(const b of document.querySelectorAll('header [data-pane]')) b.classList.toggle('chosen',b.dataset.pane===name);
    if(pane){
        const [glyph,title]=panes[pane];
        $('paneltitle').innerHTML=icon(glyph)+title;
        $('content').scrollTop=0;
        drawPane();
    }
    layout();
}
const item=(sym,text,attr,hint='')=>`<button class="item" ${attr}>${icon(sym)}${text}<small>${hint}</small></button>`;
const toggle=(text,key,checked)=>`<div class="line"><b>${esc(text)}</b><button class="switch" role="switch" aria-label="${esc(text)}" aria-checked="${!!checked}" data-toggle="${key}"></button></div>`;
const choices=(key,list)=>`<div class="choices">${list.map(([label,value,sym])=>`<button class="${prefs[key]===value?'selected ':''}${key==='wall'?'swatch':''}" data-key="${key}" data-value="${value}">${sym?icon(sym):''}<span>${label}</span></button>`).join('')}</div>`;
const empty=(glyph,label,body)=>`<div class="empty">${icon(glyph)}<b>${esc(label)}</b><p>${esc(body)}</p></div>`;

function drawPane(){
    const box=$('content');
    const scroll=box.scrollTop;
    switch(pane){
    default: extraPane(box);break;
    case 'memory': {
        const sleeping=state.tabs.filter(t=>t.sleeping);
        box.innerHTML=`<p>Choose when WebX puts idle background tabs to sleep. Select a sleeping tab to wake it.</p>
            <h3>Automatic sleeping</h3>
            ${choices('memory',[['Off',0],['Balanced',1],['Maximum',2]])}
            <p>${['Only put tabs to sleep when you ask.','Sleep idle tabs after 5 minutes.','Sleep idle tabs after 10 seconds.'][prefs.memory]}</p>
            <p>WebX skips the current tab, loading pages, tabs playing audio and active downloads. Sleeping can delay updates and notifications.</p>
            <hr><div class="line">${icon('Moon')}<b>${sleeping.length} of ${state.tabs.length} tabs asleep</b></div>
            <button class="primary" data-cmd="sleep">Sleep idle tabs now</button>
            ${sleeping.map(t=>item('Moon','<span class="ell">'+esc(t.title)+'</span>','data-wake="'+t.id+'"','Wake')).join('')}
            <hr>${item('Settings','All settings','data-pane="settings"')}`;
        break;
    }
    case 'custom':
        box.innerHTML=`<h3>New tab background</h3>${choices('wall',[['Dusk','dusk'],['Aurora','aurora'],['Slate','slate']])}
        <h3>Toolbar</h3>${choices('light',[['Dark',false,'Moon'],['Light',true,'Sun']])}
        ${toggle('Compact toolbar','compact',prefs.compact)}
        ${toggle('Bookmarks bar','bookmarkBar',prefs.bookmarkBar)}
        <h3>Tab position</h3>${choices('side',[['Top',false,'PanelTop'],['Left',true,'PanelLeft']])}
        <hr>${toggle('Clock and date','clock',prefs.clock)}${toggle('Shortcuts','quick',prefs.quick)}
        ${shortcuts.length<10?item('Plus','Add shortcut','data-edit="-1"'):''}
        ${item('Settings','All settings','data-pane="settings"')}`;
        break;
    case 'bookmarks':
    case 'history':
        if(pane==='history'&&active.hidden){
            box.innerHTML=empty('EyeOff','Private browsing','WebX does not save private pages in history. Open a regular tab to view your browsing history.');
            break;
        }
        box.innerHTML=`<input class="field" type="search" placeholder="Search ${pane}" aria-label="Search ${pane}" id="filter">
        ${pane==='history'&&historyLog.length?'<button class="item" id="clear">'+icon("Eraser")+'Clear history</button>':''}
        <div id="results"></div>`;
        $('filter').oninput=drawResults;
        bindLibraryKeys();
        if($('clear')) $('clear').onclick=()=>{
            $('clear').outerHTML='<button class="primary" data-cmd="clear">Confirm clear history</button>';
        };
        drawResults();
        break;
    case 'downloads':drawDownloads(box);setupDownloadManager();break;
    case 'siteinfo':drawSiteInfo(box);break;
    case 'shortcut':
        const [name,url]=shortcuts[edit]||['',''];
        box.innerHTML=`<label for="label">Name</label><input id="label" class="field" maxlength="36" value="${esc(name)}" placeholder="Example">
            <label for="link">Web address</label><input id="link" class="field" maxlength="4096" placeholder="example.com" value="${esc(url)}" spellcheck="false">
            <p id="error"></p>
            <button id="save" class="primary">Save shortcut</button>
            ${edit>=0?'<button id="remove" class="secondary">Remove shortcut</button>':''}`;
        $('label').focus();
        $('save').onclick=saveLink;
        if($('remove')) $('remove').onclick=()=>{shortcuts.splice(edit,1);commitLinks()};
        break;

    }
    if(pane==='hub'){
        refreshUpdates();
        $('update-notice').onclick=()=>navigateSettings('webx://settings/help');
    }
    box.scrollTop=scroll;
}
function commitLinks(){save('shortcuts',shortcuts);drawLinks();show('')}
function saveLink(){
    try{
        const label=$('label').value.trim(),raw=$('link').value.trim();
        if(!raw||!label) throw Error();
        const target=new URL(/^https?:\/\//i.test(raw)?raw:'https://'+raw);
        if(target.username||target.password||!/^https?:$/.test(target.protocol)||/^(javascript|file|data|about):/i.test(raw)) throw Error();
        const old=shortcuts[edit];
        shortcuts[edit<0?shortcuts.length:edit]=[label,target.href,old&&new URL(old[1]).host===target.host?old[2]:''];
        commitLinks();
    }catch{$('error').textContent='Enter a name and a valid HTTP or HTTPS address.'}
}
function drawResults(){
    if(!$('filter')||!$('results'))return;
    const isBook=pane==='bookmarks', rows=isBook?bookmarks:historyLog;
    const query=$('filter').value.trim().toLowerCase();
    let date='',html='';
    rows.forEach((row,i)=>{
        if(query&&!`${row.title} ${row.url}`.toLowerCase().includes(query)) return;
        const day=isBook?'':new Date(row.at).toLocaleDateString([],{weekday:'short',month:'short',day:'numeric'});
        if(day!==date){html+=`<h3>${esc(day)}</h3>`;date=day}
        html+=`<div class="record"><button class="item" data-visit="${i}" title="${esc(row.url)}">${icon(isBook?'Star':'Globe')}
            <span class="ell" dir="auto">${esc(row.title||row.url)}<small dir="ltr">${esc(row.url)}</small></span></button>
            ${isBook?`<button class="btn" title="Edit bookmark" data-rename="${i}">${icon('Pencil')}</button>`:''}
            <button class="btn" title="Remove" data-remove="${i}">${icon('X')}</button></div>`;
    });
    $('results').innerHTML=html|| (query?empty('Search','No results','Try another search.'):isBook?empty('Star','No bookmarks yet','Click the star in the address bar to save a page.'):empty('History','No recent pages','Pages you visit in regular tabs will appear here.'));
}


document.querySelectorAll('[data-icon]').forEach(e=>{
    e.innerHTML=icon(e.dataset.icon);
    if(e.title) e.setAttribute('aria-label',e.title);
});
document.addEventListener('click',event=>{
    // A shortcut's icon button and caption share the action on their wrapper.
    // The pencil has a closer edit action and must never open the site.
    const el=event.target.closest('[data-edit],[data-link]')||event.target.closest('button,[data-tab]');
    if(!event.target.closest('#engine')) $('engines').hidden=true;
    if(!el) return;
    const d=el.dataset;
    if(d.cmd){
        if(pane==='settings' && d.cmd==='reload'){drawPane();return}
        if(pane!=='settings'&&['full','privateWindow','window','reopen','home','tools','downloads','copyUrl','save','print','find'].includes(d.cmd)) show('');
        if(pane==='settings'&&d.cmd==='home')show('');
        const tab=el.closest('[data-tab]');
        send(d.cmd,tab?{id:+tab.dataset.tab}:{});
    }else if(d.tab) send('select',{id:+d.tab});
    else if(d.pane) show(d.pane===pane?'':d.pane);
    else if(d.toggle==='guard') send('guard',{id:active.id});
    else if(d.toggle) change(d.toggle,!prefs[d.toggle]);
    else if(d.key) change(d.key,d.key==='wall'?d.value:d.key==='memory'?+d.value:d.value==='true');
    else if(d.wake){show('');send('select',{id:+d.wake})}
    else if(d.end) send('close',{id:+d.end});
    else if(d.zoom!==undefined) send('zoom',{index:+d.zoom});
    else if(d.engine){change('engine',d.engine);$('search').focus()}
    else if(d.edit!==undefined){edit=+d.edit;show('shortcut')}
    else if(d.rename!==undefined) editBookmark(+d.rename);
    else if(d.link!==undefined) followLink(shortcuts[+d.link][1],event);
    else if(d.visit!==undefined) followLink((pane==='history'?historyLog:bookmarks)[+d.visit].url,event);
    else if(d.remove!==undefined){
        const list=pane==='history'?historyLog:bookmarks;
        list.splice(+d.remove,1); save(pane,list); drawResults();mark();
    }
});
$('brand').onclick=()=>show(pane==='hub'?'':'hub');
$('collapse').onclick=()=>change('collapsed',!prefs.collapsed);
$('engine').onclick=()=>$('engines').hidden=!$('engines').hidden;
$('dismiss').onclick=()=>show('');

$('star').onclick=star;
$('submit').onclick=()=>go($('search').value);
$('url').onfocus=()=>{if(!editing)$('url').value=currentAddress(); editing=true;$('url').select()};
$('url').onblur=()=>{editing=false;$('url').value=displayAddress(currentAddress())};
$('url').onmousedown=e=>{if(document.activeElement!==$('url')&&e.button===0){e.preventDefault();focusAddress()}};
$('protocol').onclick=()=>active.url && pane!=='settings'?show(pane==='siteinfo'?'':'siteinfo'):focusAddress();
$('start').addEventListener('click',e=>{
    if(e.target===$('start')||e.target===$('center')) show('');
});
document.addEventListener('keydown',e=>{
    if(e.key==='Escape'){
        if(!$('engines').hidden) $('engines').hidden=true;
        else if(pane==='settings')closeSettings();
        else if(pane) show('');
        else if(e.target===$('url')){$('url').blur();send('focus')}
        else if(e.target===$('search')) $('search').blur();
        return;
    }
    if(e.key==='Enter'&&!e.isComposing){
        if(e.target===$('url')||e.target===$('search')){e.preventDefault();go(e.target.value,e.altKey)}
        else if(e.target.matches('.tab')) send('select',{id:+e.target.dataset.tab});
        else if(e.target=== $('link')||e.target===$('label')) saveLink();
    }
});
$('tabs').addEventListener('auxclick',e=>{
    const tab=e.target.closest('.tab');
    if(tab&&e.button===1){e.preventDefault();send('close',{id:+tab.dataset.tab})}
});
$('tabs').addEventListener('wheel',e=>{if(!prefs.side) $('tabs').scrollLeft+=e.deltaY});
$('tabs').addEventListener('keydown',e=>{
    if (!e.target.matches('.tab') || e.ctrlKey || e.altKey || e.shiftKey) return;
    const list=[...$('tabs').children], current=list.indexOf(e.target);
    const keys=prefs.side?['ArrowUp','ArrowDown']:['ArrowLeft','ArrowRight'];
    if (e.key==='Delete') {send('close',{id:+e.target.dataset.tab});return}
    if (![...keys,'Home','End'].includes(e.key))return;
    e.preventDefault();
    const index=e.key==='Home'?0:e.key==='End'?list.length-1:
        (current+(e.key===keys[0]?-1:1)+list.length)%list.length;
    list[index].focus();
});
$('tabs').addEventListener('dragstart',e=>{
    const tab=e.target.closest('.tab');if(!tab) return;
    drag=+tab.dataset.tab;
    e.dataTransfer.effectAllowed='move';e.dataTransfer.setData('text/plain',String(drag));
});
$('tabs').addEventListener('dragover',e=>{
    if(drag===null)return;
    e.preventDefault();
    const dst=e.target.closest('.tab');
    for(const tab of $('tabs').children)tab.classList.toggle('over',tab===dst);
});
$('tabs').addEventListener('drop',e=>{
    if(drag===null)return;
    e.preventDefault();
    const dst=e.target.closest('.tab');
    if(dst)send('reorder',{id:drag,index:[...$('tabs').children].indexOf(dst)});
});
$('tabs').addEventListener('dragend',()=>{
    drag=null;lastTabs='';drawTabs();
});
window.chrome.webview.addEventListener('message',({data:m})=>{
    switch(m.kind){
        case 'state': render(m);break;
        case 'contextClosed': if(m.index===pendingContext)pendingContext=0;break;
        case 'pageFocus': if(m.id===active.id && (pane!=='guard'||m.pointer))closeTransient();break;
        case 'defaultStatus': defaultBrowserStatus(m);break;
        case 'playback': playbackReport(m);break;
        case 'extensions':renderExtensions(m.items);break;
        case 'folder':change('folder',m.path);if($('foldername'))$('foldername').textContent=m.path;break;
        case 'edit':editText(m.action,m.text);break;
        case 'stats':
            for(const t of m.items) if($('mem'+t.id))$('mem'+t.id).textContent=t.bytes?Math.round(t.bytes/1048576)+' MiB':'Start page';
            break;
        case 'key':
            if(m.action==='settingsBack')seekSettings(-1);
            else if(m.action==='settingsForward')seekSettings(1);
            else if(m.action==='dismiss')show('');
            else if(m.action==='address'||(m.action==='newAddress'&&pane!=='settings'))focusAddress();
            else if(m.action==='star')star();
            else if(m.action==='downloadManager'){
                if(pane!=='downloads')show('downloads');
                setDownloadManager(true);
            }
            else if(m.action==='bookmarkBar')change('bookmarkBar',!prefs.bookmarkBar);
            else if(panes[m.action])show(pane===m.action?'':m.action);
            break;
        case 'toast': toast(m.text);break;
        case 'visit':
            if(!prefs.saveHistory||m.url.length>8192)break;
            historyLog=historyLog.filter(r=>r.url!==m.url);
            historyLog.unshift({title:m.title,url:m.url,at:Date.now()});
            historyLog.length=Math.min(historyLog.length,500);
            save('history',historyLog);if(pane==='history')drawResults();break;
        case 'cleared':
            historyLog=[]; save('history',historyLog);
            if(pane==='history')drawPane();localStorage.removeItem('session');toast('History cleared');break;
        case 'permissions':permissionReport(m);break;
        case 'transfers':receiveDownloads(m);updateManagerSummary();break;
        case 'linksQueued':linksQueued(m);break;
    }
});
clock();setInterval(clock,10000);
new ResizeObserver(layout).observe($('surface'));
window.addEventListener('resize',layout);
document.addEventListener('DOMContentLoaded',()=>{
    send('ready',{index:prefs.memory});chromePrefs();drawLinks();
},{once:true});


