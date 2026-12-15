'use strict';

function syncSettings() {
    const root = $('wx-settings');
    if (!root) return;
    $('wx-resume-tip').textContent=prefs.saveHistory
        ? 'Reopens up to 24 regular tabs and selects the one you last used. Private tabs stay closed.'
        : 'Tab restore is paused. Turn on Save browsing history in Privacy and security to reopen regular tabs.';
    root.querySelectorAll('[data-pref]').forEach(el => {
        const v = prefs[el.dataset.pref];
        if (el.matches('select')) el.value = v;
        else if (el.matches('[role=switch]')) el.setAttribute('aria-checked', !!v);
        else el.setAttribute('aria-pressed', String(v) === el.dataset.option);
    });
    $('wx-rules').textContent = Number(state.rules || 0).toLocaleString();
    $('wx-filters').textContent = state.engineRules ? state.engineRules.toLocaleString()+' network and page rules. Updated with WebX.' : 'Network and page filters unavailable. Domain blocking still works.';
    $('wx-update').disabled = !!state.updating;
    $('wx-update').textContent = state.updating ? 'Updating…' : 'Update list';
    $('wx-gpu').setAttribute('aria-checked', state.hardwareAcceleration !== false);
    $('wx-gpu-restart').hidden = !state.accelerationPending;
}

function drawSettings(box) {
    const groups = [
        ['Personalize',[
            ['home','House','Get started'],
            ['look','Palette','Appearance'],
            ['defaults','Globe','Default browser']
        ]],
        ['Browsing',[
            ['guard','ShieldCheck','WebX Guard'],
            ['privacy','LockKeyhole','Privacy and security'],
            ['permissions','SlidersHorizontal','Site permissions'],
            ['search','Search','Search engine'],
            ['extensions','LayoutGrid','Extensions'],
            ['autofill','SquarePen','Autofill and passwords']
        ]],
        ['Preferences',[
            ['language','Globe','Languages'],
            ['files','Download','Downloads'],
            ['access','SlidersHorizontal','Accessibility'],
            ['system','Monitor','System'],
            ['reset','ListRestart','Reset settings']
        ]],
        ['', [['about','Info','About WebX']]]
    ];
    const categories = groups.flatMap(([,items])=>items);
    const row = (label, detail, control, tags='', stacked=false) => `
        <div class="wx-row${stacked ? ' wx-stack' : ''}" data-match="${esc(tags)}">
            <div class="wx-label"><strong>${label}</strong>${detail ? `<p>${detail}</p>` : ''}</div>
            ${control}
        </div>`;
    const button = (id,label,image) => `<button class="wx-action" id="wx-${id}">${label}${image ? icon(image) : ''}</button>`;
    const togglePref = (key,label,desc='',tags='') => row(label,desc,
        `<button role="switch" class="switch" aria-label="${label}" data-pref="${key}"></button>`, tags);
    const group = (key,label,options,extra='') => `<div role="group" aria-label="${label}" class="wx-choices ${extra}">
        ${options.map(([value,title,art])=>`<button data-pref="${key}" data-option="${value}">${art||''}<span>${title}</span></button>`).join('')}
        </div>`;
    const palette = light => `<div class="wx-sample ${light ? 'wx-day':'wx-night'}" aria-hidden="true">
        <div class="wx-strip"><i></i><i></i><i></i><em></em></div>
        <div class="wx-bar"></div><div class="wx-background"><img src="mark.png" alt=""></div></div>`;
    const settings = {
        look: row('Theme', '', group('light','Theme',[[false,'Dark',palette(false)],[true,'Light',palette(true)]],'wx-themes'),'color mode',true)
            + row('Tab layout','Choose where tabs appear.',group('side','Tab layout',[
                [false,'Horizontal',icon('PanelTop')],[true,'Vertical',icon('PanelLeft')]
            ]),'top left sidebar')
            + row('Toolbar','Choose which buttons appear and arrange their order.',button('toolbar','Customize','ChevronRight'),'tools icons')
            + togglePref('siteTheme','Use page accent colors','Tint the active tab using the website’s theme color.','appearance tab')
            + togglePref('compact','Compact toolbar','Reduce the height of the tab strip and address bar. Larger controls take priority.','density')
            + togglePref('bookmarkBar','Show bookmarks bar','Keep favorite pages under the address bar. Toggle with Ctrl+Shift+B.','favorites shortcuts')
            + togglePref('fullurl','Always show full URLs','Keep https:// visible in the address bar.','address links'),
        home: (typeof profileSwitcherMarkup==='function'?profileSwitcherMarkup():'') + profileMarkup() + row('When WebX opens','',`
            <div class="wx-startup">
                <select id="wx-start" aria-label="When WebX opens">
                    <option value="new">Open a new tab</option>
                    <option value="resume">Restore previous tabs</option>
                    <option value="url">Open a specific page</option>
                </select>
                <p id="wx-resume-tip" role="status" hidden></p>
                <form id="wx-startform" autocomplete="off" hidden>
                    <label for="wx-site">Startup page</label>
                    <div class="wx-url"><input id="wx-site" placeholder="https://example.com" spellcheck="false" maxlength="4096" value="${esc(prefs.startUrl || '')}" required>
                    <button class="wx-action" type="submit">Save</button></div>
                    <p role="status" id="wx-urlstatus"></p>
                </form>
            </div>`,'startup session home launch reopen tabs resume',true)
            + row('New tab wallpaper','',group('wall','Wallpaper',['Dusk','Aurora','Slate'].map(name => [
                name.toLowerCase(),name,'<div class="wx-sample wx-backdrop"></div>'
            ]),'wx-themes wx-walls'),'background image',true)
            + togglePref('clock','Clock and date','','new tab')
            + togglePref('quick','Show shortcuts','Display your favorite sites on new tabs.','quick links')
            + togglePref('blank','Use a blank new tab','Hide the dashboard for a blank page. The toolbar and address bar stay visible.'),
        defaults: defaultBrowserMarkup(),
        search: row('Default search engine','Used in the address bar and on new tabs.',
            `<select data-pref="engine" aria-label="Default search engine">${providers.map(p=>`<option>${esc(p)}</option>`).join('')}</select>`)
            + togglePref('webSuggestions','Live search suggestions','Send search text typed in the address bar to DuckDuckGo. Off in private tabs.','autocomplete suggestions')
            + row('Site search','Manage shortcuts for searching individual websites.',button('engines','Manage','ChevronRight'),'keywords'),
        guard: row('Site controls','Use the shield in the address bar to manage blocking for each site.',
                icon('ShieldCheck'),'ads trackers protection')
            + togglePref('strictDefault','Aggressive ad blocking by default','Some sites may need standard blocking to work properly.','strict mode ads trackers')
            + row('Ad and tracker filters','<span id="wx-filters"></span>','','network cosmetic blocking')
            + row('Domain list','<span id="wx-rules"></span> domains in the local list.',button('update','Update list'),'ads trackers blocking'),
        privacy: togglePref('saveHistory','Save browsing history','Keep a list of pages visited in regular tabs. Turning this off pauses tab restore and crash recovery.','save history')
            + togglePref('videoResume','Resume videos','Remember where you stopped in supported videos while history is on. Clearing browsing history also clears video positions.','playback progress watch continue YouTube')
            + row('Clear browsing data','Choose what to remove from this device.',button('erase','Choose data','ChevronRight'),'history cookies cache'),
        permissions: permissionMarkup(),
        system: row('Use hardware acceleration when available',
            'Keep this on for smoother video. Turn it off to troubleshoot graphics problems.' +
            '<span id="wx-gpu-restart" role="status" hidden><br><strong>Close all WebX windows and reopen WebX to apply this change.</strong></span>',
            '<button class="switch" id="wx-gpu" role="switch" aria-label="Use hardware acceleration when available"></button>',
            'GPU video playback 4K performance graphics display rendering')
            + togglePref('gameMode','Gaming mode','Sleep idle tabs sooner when WebX is in the background. Audio and downloads stay active.','gaming performance')
            + togglePref('diagnostics','Save local crash reports','Keep recent failure types and times on this PC. No page addresses or automatic uploads.','diagnostics')
            + row('Performance and diagnostics','Check resources and export a local report.',button('performance','Open','ChevronRight'),'cpu gpu memory')
            + togglePref('miniOnMinimize','Show the music player when minimized','When a regular tab is playing audio, keep its controls on screen. Open the player anytime with Ctrl+Shift+M.','media sound audio mini player songs')
            + togglePref('keepPlayer','Keep the mini player open when closing WebX','Close the window to keep the music tab awake and put other tabs to sleep, even with Memory saver off. Tabs loading or downloading wait until they finish. Private tabs and sites set to clear data on close prevent background playback.','background music close x tray audio sleep RAM')
            + togglePref('minimizeToTray','Minimize WebX to the system tray','Hide this window from the taskbar when minimized. Right-click the tray icon and select Show WebX to restore the browser.','background taskbar music notification area')
            + row('Memory saver','Choose when to put idle background tabs to sleep.',
            `<select data-pref="memory" aria-label="Memory saver"><option value="0">Off</option><option value="1">After 5 minutes</option><option value="2">After 10 seconds</option></select>`,'performance RAM automatic sleeping')
            + row('Tabs that stay awake','While browsing, WebX skips visible tabs and those loading, playing audio or downloading files. Sleeping tabs may receive notifications late.',icon('Moon'),'memory saver')
            + row('Performance','See how much memory your tabs are using.',button('tasks','Task manager','Gauge'),'tasks RAM')
            + row('Default browser','Choose which browser opens links from other apps.',button('open-defaults','Manage','ChevronRight'),'system windows'),
        extensions: extendedMarkup('extensions'),
        autofill: extendedMarkup('autofill'),
        language: extendedMarkup('language'),
        files: extendedMarkup('files'),
        access: extendedMarkup('access'),
        reset: extendedMarkup('reset'),
        about: row('WebX','Version 0.3.1 · Windows x64','<img class="wx-logo" src="mark.png" alt="">','version')
            + updateMarkup()
            + togglePref('autoUpdates','Check for updates automatically','Check nothoov/WebX on GitHub once a day while WebX is open.','browser upgrades')
            + row('Discord support','Get help and share feedback with the WebX community.',
            `<button class="wx-action" id="wx-help" title="https://discord.gg/89YeTh3zgB">${discordMark}Join Discord${icon('ArrowUpRight')}</button>`,'support community help discord')
    };
    box.innerHTML = `<div id="wx-settings" tabindex="-1">
        <nav aria-label="Settings categories">
            <div class="wx-brand"><img src="mark.png" alt="">WebX</div>
            <select id="wx-category-picker" aria-label="Settings category">
                ${categories.map(([key,,name])=>`<option value="${key}">${name}</option>`).join('')}
            </select>
            <div class="wx-filter">${icon('Search')}<input id="wx-filter" type="search" placeholder="Search settings" aria-label="Search settings" aria-controls="wx-results" aria-keyshortcuts="/ Control+f" autocomplete="off"><kbd aria-hidden="true">/</kbd></div>
            <div class="wx-nav">
                ${groups.map(([name,items])=>`<div class="wx-nav-set" role="group" aria-label="${name||'WebX'}">
                    ${name?`<div class="wx-subhead">${name}</div>`:''}
                    ${items.map(([key,glyph,label])=>`<button data-category="${key}" aria-controls="wx-${key}-group">${icon(glyph)}${label}</button>`).join('')}
                </div>`).join('')}
            </div>
        </nav>
        <div class="wx-main" role="region" aria-labelledby="wx-title">
            <div class="wx-wrap">
                <div class="wx-head"><div><div class="wx-eyebrow">${icon('SlidersHorizontal')} Settings</div>
                    <h2 id="wx-title" aria-live="polite">Settings</h2></div>
                    <button id="wx-close" class="btn" aria-label="Close settings" title="Close settings (Esc)">${icon('X')}</button>
                </div>
                <div class="wx-groups" id="wx-results">${categories.map(([key,glyph,name])=>`
                    <section id="wx-${key}-group"><h3><button data-open="${key}">${icon(glyph)}${name}${icon('ChevronRight')}</button></h3><div class="wx-sheet">${settings[key]}</div></section>`).join('')}
                <div id="wx-none" hidden>${icon('Search')}<strong>No settings found</strong><p>Try a different search term.</p><button id="wx-clear" class="wx-action">Clear search</button></div>
                </div>
            </div>
        </div></div>`;

    const root = $('wx-settings'), filter = $('wx-filter'), start = $('wx-start');
    const picker = $('wx-category-picker'), nav = Array.from(root.querySelectorAll('[data-category]'));
    // Keep the existing form controls and their IDs together when grouping setup tasks.
    const profile = root.querySelector('#wx-home-group .wx-sheet');
    const startup = document.createElement('div');
    startup.className = 'wx-sheet';
    const moveRow = (el, target) => target.append(el.closest('.wx-row'));
    for (const el of [start, root.querySelector('[data-pref=blank]'), root.querySelector('.wx-walls'),
        root.querySelector('[data-pref=clock]'), root.querySelector('[data-pref=quick]')]) moveRow(el, startup);
    profile.after(startup);
    // A search must never expose the reset confirmation without an explicit click.
    $('option-reset').closest('.wx-row').append($('resetcheck'));
    $('resetcheck').classList.remove('wx-row');
    root.querySelectorAll('.wx-row').forEach(row=>{
        const title = row.querySelector('.wx-label strong')?.textContent;
        const select = row.querySelector('select[data-pref]');
        if (title && select) select.setAttribute('aria-label',title);
    });
    let current = settingsCategory();
    if (!categories.some(([key]) => key === current)) current = 'home';
    let lastRoute;
    let searchedExtensions=false;
    function browse() {
        $('resetcheck').hidden = true;
        if (current !== lastRoute) {
            lastRoute = current;
            settingsRoute(current);
        }
        const terms = filter.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
        root.classList.toggle('wx-searching',!!terms.length);
        picker.value = current;
        let count = 0;
        for (const [key,,name] of categories) {
            const section = $('wx-'+key+'-group');
            let matched = false;
            for (const el of section.querySelectorAll('.wx-row')) {
                // Reset describes most other categories. Index its action name only.
                const text = key==='reset' ? 'restore preferences factory defaults' :
                    key==='permissions' ? 'saved site permissions' : el.textContent;
                const content = [name,el.dataset.match,text].join(' ').toLowerCase();
                el.hidden = terms.length ? !terms.every(term => content.includes(term)) : current !== key;
                if (!el.hidden) {matched = true; count++;}
            }
            section.hidden = !matched;
            if(key==='extensions'&&current!=='extensions'){
                if(terms.length&&matched&&!searchedExtensions)getExtensions();
                searchedExtensions=matched;
            }
        }
        bindPermissions();
        $('wx-title').textContent = terms.length ? `${count} search result${count===1?'':'s'}` : categories.find(c=>c[0]===current)[2];
        $('wx-none').hidden = count !== 0;
        for(const b of nav){
            const selected=b.dataset.category===current;
            b.setAttribute('aria-current',!terms.length && selected?'page':'false');
            b.tabIndex=selected?0:-1;
        }
        root.querySelector('[data-category][aria-current=page]')?.scrollIntoView({block:'nearest',inline:'nearest'});
        root.querySelector('.wx-main').scrollTop = 0;
    }
    function openSection(key){
        current = key;
        filter.value = '';
        browse();
    }
    for (const b of nav) b.onclick=()=>openSection(b.dataset.category);
    for (const b of root.querySelectorAll('[data-open]')) b.onclick=()=>{
        openSection(b.dataset.open);
        root.querySelector('.wx-nav [aria-current=page]')?.focus();
    };
    root.querySelector('.wx-nav').onkeydown=e=>{
        const i = nav.indexOf(e.target);
        if (i<0) return;
        const next = {ArrowUp:(i+nav.length-1)%nav.length,ArrowDown:(i+1)%nav.length,Home:0,End:nav.length-1}[e.key];
        if(next===undefined)return;
        e.preventDefault();
        nav[next].focus();
        nav[next].click();
    };
    root.onkeydown=e=>{
        if (e.key==='Escape' && !$('resetcheck').hidden) {
            e.preventDefault(); e.stopPropagation(); $('option-cancel').click();
        } else if (!e.altKey && !e.metaKey && (
            (e.key==='/' && !e.ctrlKey && !e.target.closest('input,select,textarea')) ||
            (e.ctrlKey && !e.shiftKey && e.key.toLowerCase()==='f')
        )) {
            e.preventDefault(); e.stopPropagation(); filter.focus(); filter.select();
        }
    };
    picker.onchange=()=>openSection(picker.value);
    $('wx-clear').onclick=()=>{openSection(current);filter.focus()};
    filter.oninput = browse;
    filter.onkeydown = e=>{
        if (e.key==='Escape' && filter.value) {e.preventDefault();e.stopPropagation();openSection(current);}
        if (e.key==='Enter' && !e.isComposing) {
            e.preventDefault(); e.stopPropagation();
            root.querySelector('.wx-row:not([hidden]) :is(select,input,button):not([hidden],:disabled)')?.focus();
        }
    };
    root.querySelectorAll('[data-pref]').forEach(el=>{
        const key = el.dataset.pref;
        const select = v=>{change(key,v);syncSettings()};
        if (el.matches('select')) el.onchange=()=>select(['memory','pageZoom'].includes(key) ? Number(el.value) : el.value);
        else if (el.matches('[role=switch]')) el.onclick=()=>select(!prefs[key]);
        else el.onclick=()=>select(key==='wall' ? el.dataset.option : el.dataset.option==='true');
    });
    start.value = prefs.startup || 'new';
    $('wx-startform').hidden = start.value!=='url';
    $('wx-resume-tip').hidden = start.value!=='resume';
    start.onchange = ()=>{
        $('wx-startform').hidden = start.value!=='url';
        $('wx-resume-tip').hidden = start.value!=='resume';
        $('wx-urlstatus').textContent = '';
        if (start.value==='url') {
            $('wx-site').focus();
            if (prefs.startUrl) change('startup','url');
        } else change('startup',start.value);
    };
    $('wx-site').oninput = ()=>$('wx-urlstatus').textContent='';
    $('wx-startform').onsubmit = e=>{
        e.preventDefault();
        const value = $('wx-site').value.trim();
        try {
            const raw = /^https?:\/\//i.test(value) ? value : 'https://'+value;
            if (!/^https?:\/\/[^/?#@%]+(?:[/?#]|$)/i.test(raw) || /[\\\p{Cc}\p{Cf}]/u.test(raw) ||
                /^[\w+.-]+:(?!\d+(?:[/?#]|$))/i.test(value) && !/^https?:\/\//i.test(value)) throw Error();
            const url = new URL(raw);
            if (url.username || url.password) throw Error();
            if(!changePreferences({startUrl:url.href,startup:'url'})){
                $('wx-urlstatus').textContent='Couldn’t save this startup page. Your previous setting is unchanged.';
                return;
            }
            $('wx-site').value = url.href;
            $('wx-urlstatus').textContent='Startup page saved.';
        } catch {
            $('wx-urlstatus').textContent='Enter a valid HTTP or HTTPS address.';
            $('wx-site').focus();
        }
    };
    $('wx-update').onclick = ()=>{send('update')};
    $('wx-open-defaults').onclick = ()=>{openSection('defaults');$('option-default').focus()};
    $('wx-gpu').onclick = ()=>send('acceleration',{index:state.hardwareAcceleration === false ? 1 : 0});
    $('wx-help').onclick = ()=>go('https://discord.gg/89YeTh3zgB',true);
    bindUpdates();
    for (const key of ['engines','erase','tasks','toolbar','performance']) $('wx-'+key).onclick = ()=>show(key);
    $('wx-close').onclick = closeSettings;
    bindProfile();
    bindExtendedSettings();
    $('option-reset').addEventListener('click',()=>$('option-cancel').focus());
    $('option-cancel').addEventListener('click',()=>$('option-reset').focus());
    browse();
    syncSettings();
    if(document.activeElement===document.body)root.focus({preventScroll:true});
}

