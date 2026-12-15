
'use strict';
const initialPrefs={wall:'dusk',memory:0,side:false,light:false,clock:true,quick:true,engine:'Google',startup:'new',fullurl:false,
    strictDefault:false,siteTheme:false,gameMode:false,diagnostics:false,toolbar:[],hiddenTools:['capture','commands','studio'],saveHistory:true,videoResume:true,language:'',autofill:false,passwords:false,ask:false,folder:'',pageZoom:100,
    webSuggestions:false,miniOnMinimize:false,minimizeToTray:false,keepPlayer:true,
    large:false,compact:false,collapsed:false,motion:false,blank:false,autoUpdates:true,extensionUpdates:true,bookmarkBar:false,profileName:'',profileIcon:'🌎'};
const settingPaths={home:'',look:'appearance',defaults:'defaultbrowser',guard:'guard',privacy:'privacy',search:'search',extensions:'extensions',
    permissions:'permissions',autofill:'autofill',language:'languages',files:'downloads',access:'accessibility',system:'system',reset:'reset',about:'help'};
const sections=new Map();
let openingSection='';
function settingsCategory(){
    const s=sections.get(active.id);
    return s?.stack[s.index]||'home';
}
function localAddress(key){return 'webx://settings'+(settingPaths[key]?'/'+settingPaths[key]:'')}
function currentAddress(){
    return pane==='settings'?localAddress(settingsCategory()):active.url||'';
}
function addressUI(){
    $('login-key').hidden=pane==='settings'||!state.hasLogin;
    if(pane==='settings'){
        const s=sections.get(active.id);
        $('back').disabled=false;
        $('forward').disabled=!s||s.index>=s.stack.length-1;
        $('reload').disabled=false;
        $('protocol').innerHTML='<img src="mark.png" width="17" alt="WebX">';
        $('star').disabled=true;
        $('protocol').title='WebX settings';
        $('protocol').setAttribute('aria-label',$('protocol').title);
    }
    if(!editing)$('url').value=displayAddress(currentAddress());
}
function settingsRoute(key){
    const s=sections.get(active.id)||{stack:[],index:-1};
    if(key!==s.stack[s.index]){
        s.stack.length=s.index+1;
        s.stack.push(key);
        if(s.stack.length>100)s.stack.shift();
        s.index=s.stack.length-1;
    }
    sections.set(active.id,s);addressUI();
    if(key==='extensions')getExtensions();
    lastTabs='';drawTabs();
}
function closeSettings(){
    const dedicated=sections.get(active.id)?.dedicated;
    show('');
    if(dedicated)send('close',{id:active.id});
}
function seekSettings(direction){
    const s=sections.get(active.id);
    if(!s)return;
    if(s.index+direction<0){closeSettings();return}
    if(s.index+direction>=s.stack.length)return;
    s.index+=direction;drawPane();addressUI();
}
function navigateSettings(text,newtab=false){
    const match=/^webx:\/\/settings(?:\/([a-z]+))?\/?$/i.exec(text.trim());
    if(!match)return false;
    const slug=(match[1]||'').toLowerCase();
    const key=Object.keys(settingPaths).find(k=>settingPaths[k]===slug);
    if(!key){toast('Unknown WebX settings address');return true}
    $('url').blur();editing=false;
    if(newtab||active.url){openingSection=key;send('new');return true}
    if(pane!=='settings')show('settings');
    document.querySelector(`[data-category="${key}"]`)?.click();
    return true;
}
function updatePreferences(){
    document.body.classList.toggle('large',prefs.large);
    document.body.classList.toggle('compact',prefs.compact&&!prefs.large);
    document.body.classList.toggle('collapsed',prefs.collapsed&&prefs.side);
    $('collapse').innerHTML=icon(prefs.collapsed?'PanelLeftOpen':'PanelLeftClose');
    $('collapse').title=prefs.collapsed?'Expand tab sidebar':'Collapse tab sidebar';
    $('collapse').setAttribute('aria-label',$('collapse').title);
    $('collapse').setAttribute('aria-expanded',String(!prefs.collapsed));
    document.body.classList.toggle('lessMotion',prefs.motion);
    document.body.classList.toggle('blank',prefs.blank);
    $('brand').title=prefs.profileName?`${prefs.profileIcon} ${prefs.profileName} · WebX menu`:'WebX menu';
    const {autofill,passwords,ask,strictDefault,language,pageZoom,folder}=prefs;
    send('prefs',{prefs:{autofill,passwords,ask,strictDefault,light:!!prefs.light,language,pageZoom:+pageZoom,folder,
        gameMode:!!prefs.gameMode,siteTheme:!!prefs.siteTheme,diagnostics:!!prefs.diagnostics,noHistory:!prefs.saveHistory,noVideoResume:!prefs.videoResume,noExtensionUpdates:!prefs.extensionUpdates,
        webSuggestions:prefs.webSuggestions===true,miniOnMinimize:!!prefs.miniOnMinimize,minimizeToTray:!!prefs.minimizeToTray,
        keepPlayer:prefs.keepPlayer!==false,
        profile:prefs.profileName?`${prefs.profileIcon} ${prefs.profileName}`:''}});
}
const settingRow=(name,desc,control)=>`<div class="wx-row"><div class="wx-label"><strong>${name}</strong><p>${desc}</p></div>${control}</div>`;
const act=(id,label)=>`<button class="wx-action" id="option-${id}">${label}</button>`;
const switchPref=(key,name)=>`<button class="switch" role="switch" data-pref="${key}" aria-label="${name}"></button>`;
const choosePref=(key,values)=>`<select data-pref="${key}" aria-label="${key}">${values.map(([value,name])=>`<option value="${value}">${name}</option>`).join('')}</select>`;
function defaultBrowserMarkup(){
    return settingRow('Open web links in WebX',
        '<span id="wx-default-status" role="status">Checking your Windows settings…</span>',
        act('default','Make WebX default'))+
        settingRow('Choose in Windows','In Default apps, select WebX and choose Set default. You can also choose WebX for HTTP and HTTPS individually. Keep WebX.exe in the same folder after you set it up.',icon('Monitor'))+
        settingRow('Pin WebX to the taskbar','Right-click WebX.exe and choose Pin to taskbar. Windows may put this under Show more options.',act('pin','Show WebX.exe'));
}
function defaultBrowserStatus({http,https}){
    if(!$('wx-default-status'))return;
    const both=http && https;
    $('wx-default-status').textContent=both?'WebX is your default browser for HTTP and HTTPS links.':
        http==null||https==null?'Check which browser opens web links in Windows Settings.':
        http||https?'WebX opens '+(http?'HTTP':'HTTPS')+' links only. Choose both to open all web links here.':
        'Another browser currently opens web links. Confirm the change in Windows Settings.';
    $('option-default').textContent=both?'Manage in Windows':'Make WebX default';
    $('option-default').classList.toggle('wx-primary',!both);
}
function extendedMarkup(key){
    switch(key){
        case 'extensions':return `<div class="wx-row wx-stack" data-match="install extension archive unpacked manifest">
            <div class="wx-label"><strong>Add an extension</strong>
                <p>Open a Chrome Web Store listing and select <b>Add to WebX</b> beside the address bar. Check the permissions before you install.</p></div>
            <div class="wx-url"><button id="option-store" class="wx-action wx-primary">Chrome Web Store${icon('ExternalLink')}</button>
                <button id="option-zip" class="wx-action">${icon('Plus')}Install ZIP</button>
                <button id="option-add" class="wx-action">${icon('FolderOpen')}Load unpacked</button></div>
            <p id="addon-status" role="status" hidden></p></div>
            <div class="wx-row" data-match="extension updates automatically check permissions">
                <div class="wx-label"><strong>Update store extensions automatically</strong>
                    <p>WebX checks enabled store extensions every six hours. Changes to permissions or site access need your approval.</p>
                    <p role="status" id="extension-update-status"></p></div>
                <button id="extension-check" class="wx-action">Check now</button>
                ${switchPref('extensionUpdates','Update store extensions automatically')}
            </div>
            <div class="wx-row wx-stack" data-match="installed extensions options disable remove">
                <div class="wx-label"><strong>Installed in regular tabs</strong></div>
                <div id="addons"><p>Open Extensions to view your list.</p></div></div>
            <div class="wx-row"><div class="wx-label"><strong>Compatibility</strong>
                <p>Click a toolbar icon to open its popup or run its command on the current tab. Some extensions need Chrome’s temporary site access or side panel. Update ZIPs and unpacked folders manually.</p></div></div>`;
        case 'autofill':return settingRow('WebX passwords','Add or edit logins and choose which accounts sign in automatically. Use the key in the address bar to fill a saved login.',act('logins','Manage passwords'))+
            settingRow('Import passwords','Choose a CSV exported from your password manager. WebX previews the count before importing. Delete the unencrypted CSV afterward.',act('import-logins','Import CSV'))+
            settingRow('Offer to save passwords','Let WebView2 save new logins in regular tabs. These are stored separately from WebX passwords.',switchPref('passwords','Offer to save passwords'))+
            settingRow('Address autofill','Offer to save and fill addresses in regular tabs.',switchPref('autofill','Address autofill'));
        case 'language':return settingRow('Preferred website language','Requests this language when you load a page. Sites choose which languages they support. The WebX interface stays in English.',choosePref('language',[
            ['','System default'],['en-US','English (US)'],['en-GB','English (UK)'],['es','Español'],['fr','Français'],['de','Deutsch'],['it','Italiano'],['pt-BR','Português'],['nl','Nederlands'],['pl','Polski'],['ru','Русский'],['tr','Türkçe'],['ar','العربية'],['hi','हिन्दी'],['zh-CN','简体中文'],['zh-TW','繁體中文'],['ja','日本語'],['ko','한국어']
        ]));
        case 'files':return settingRow('Download location',`<span class="folderpath" id="foldername">${esc(state.folder||'Downloads')}</span>`,act('folder','Change folder'))+
            settingRow('Ask where to save each file','Choose a name and location before downloading.',switchPref('ask','Ask before downloading'))+
            settingRow('Downloads','View your files in File Explorer.',act('open','Open folder'));
        case 'access':return settingRow('Page zoom','Set the starting zoom for websites.',choosePref('pageZoom',[50,67,75,80,90,100,110,125,150,175,200].map(n=>[n,n+'%'])))+
            settingRow('Larger controls','Enlarge buttons and text in the toolbar and panels.',switchPref('large','Larger controls'))+
            settingRow('Reduce motion','Turn off animated transitions in the WebX interface.',switchPref('motion','Reduce motion'));
        case 'reset':return settingRow('Restore WebX preferences','Reset appearance, new tabs, startup, default search engine, autofill, downloads, memory saver and hardware acceleration. Keeps your name, bookmarks, shortcuts, site rules, history, passwords, extensions and files.',act('reset','Reset preferences'))+
            `<div id="resetcheck" class="wx-row" hidden><strong>Restore these preferences?</strong>${act('confirm','Restore')}${act('cancel','Cancel')}</div>`;
    }
}
function getExtensions(){
    if(!$('addons'))return;
    $('option-store').disabled=$('option-zip').disabled=$('option-add').disabled=active.hidden||!state.extensionsReady;
    if(active.hidden||!state.extensionsReady){
        $('addons').textContent=active.hidden?'Open a regular tab to manage extensions.':'Close all WebX windows and reopen WebX to enable extensions.';
        return;
    }
    $('addons').textContent='Checking installed extensions…';
    send('extensions',{field:'list'});
}
function extensionAction(field,value){
    if(active.hidden||!state.extensionsReady)return;
    const note=$('addon-status');
    note.hidden=false;
    note.textContent=field==='zip'||field==='add'?'Waiting for extension…':'Updating extensions…';
    for(const button of document.querySelectorAll('#addons button,#option-zip,#option-add,#option-store'))button.disabled=true;
    send('extensions',{field,value});
}
function renderExtensions({items,status,action}){
    updateExtensionList(items,action);
    if(!$('addons'))return;
    if(active.hidden||!state.extensionsReady){getExtensions();return}
    $('option-store').disabled=$('option-add').disabled=$('option-zip').disabled=false;
    $('addon-status').hidden=!status;
    $('addon-status').textContent=status||'';
    $('addons').innerHTML=items.length?items.map(e=>`<div class="addon" data-eid="${esc(e.id)}">
        ${extensionIcon(e)}
        <div class="wx-label"><strong dir="auto">${esc(e.name)}</strong><p>${[e.enabled?'Enabled':'Disabled',e.store?'Chrome Web Store':'',e.version].filter(Boolean).map(esc).join(' · ')}</p><p class="ex-compat">${esc(e.compatibility||'Compatibility details available after reinstalling.')}</p></div>
        ${e.enabled&&e.reviewVersion?`<button class="wx-action wx-primary" data-review="${esc(e.id)}">Review ${esc(e.reviewVersion)}</button>`:''}
        ${e.enabled?pinControl(e):''}
        ${e.enabled&&e.popup?'<button class="wx-action" data-ext="popup">Open</button>':''}
        ${e.enabled&&e.options?'<button class="wx-action" data-ext="options">Options</button>':''}
        <button class="switch" role="switch" aria-label="${esc(e.name)}" aria-checked="${e.enabled}" data-ext="${e.enabled?'disable':'enable'}"></button>
        <button class="btn" title="Remove" aria-label="Remove ${esc(e.name)}" data-ext="remove">${icon('Trash2')}</button></div>`).join(''):'<p>No extensions installed.</p>';
    $('addons').querySelectorAll('[data-ext]').forEach(el=>el.onclick=()=>extensionAction(el.dataset.ext,el.closest('.addon').dataset.eid));
    bindPinControls($('addons'));
    refreshExtensionUpdates();
}
function bindExtendedSettings(){
    send('defaultStatus');
    $('option-default').onclick=()=>send('defaultApps');
    $('option-pin').onclick=()=>send('pin');
    $('option-store').onclick=openExtensionStore;
    $('option-add').onclick=()=>extensionAction('add');
    $('option-zip').onclick=()=>extensionAction('zip');
    bindExtensionUpdates();
    if(active.hidden||!state.extensionsReady)getExtensions();
    $('option-logins').onclick=()=>send('logins',{field:'manage',light:prefs.light,id:active.id});
    $('option-import-logins').onclick=()=>send('logins',{field:'import',light:prefs.light,id:active.id});
    $('option-folder').onclick=()=>send('chooseDownloads');
    $('option-open').onclick=()=>send('folder');
    $('option-reset').onclick=()=>$('resetcheck').hidden=false;
    $('option-cancel').onclick=()=>$('resetcheck').hidden=true;
    $('option-confirm').onclick=()=>{
        const {profileName,profileIcon}=prefs;
        if(!changePreferences({...initialPrefs,profileName,profileIcon,startUrl:''}))return;
        if(state.hardwareAcceleration === false)send('acceleration',{index:1});
        drawPane();toast('WebX preferences reset');
    };
}

