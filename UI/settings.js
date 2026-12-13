'use strict';

function syncSettings() {
    const root = $('wx-settings');
    if (!root) return;
    root.querySelectorAll('[data-pref]').forEach(el => {
        const v = prefs[el.dataset.pref];
        if (el.matches('select')) el.value = v;
        else if (el.matches('[role=switch]')) el.setAttribute('aria-checked', !!v);
        else el.setAttribute('aria-pressed', String(v) === el.dataset.option);
    });
    $('wx-rules').textContent = Number(state.rules || 0).toLocaleString();
    $('wx-update').disabled = !!state.updating;
    $('wx-update').textContent = state.updating ? 'Updating…' : 'Update list';
    $('wx-gpu').setAttribute('aria-checked', state.hardwareAcceleration !== false);
    $('wx-gpu-restart').hidden = !state.accelerationPending;
}

function drawSettings(box) {
    const categories = [
        ['home','House','Get started'],
        ['look','Palette','Appearance'],
        ['guard','ShieldCheck','WebX Guard'],
        ['privacy','LockKeyhole','Privacy and security'],
        ['search','Search','Search engine'],
        ['extensions','LayoutGrid','Extensions'],
        ['autofill','SquarePen','Autofill and passwords'],
        ['language','Globe','Languages'],
        ['files','Download','Downloads'],
        ['access','SlidersHorizontal','Accessibility'],
        ['system','Monitor','System'],
        ['reset','ListRestart','Reset settings'],
        ['about','Info','About WebX']
    ];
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
            + togglePref('fullurl','Always show full URLs','Keep https:// visible in the address bar.','address links'),
        home: profileMarkup() + setupMarkup() + row('When WebX opens','',`
            <div class="wx-startup">
                <select id="wx-start" aria-label="When WebX opens">
                    <option value="new">Open a new tab</option>
                    <option value="resume">Restore previous tabs</option>
                    <option value="url">Open a specific page</option>
                </select>
                <p id="wx-resume-tip" hidden>WebX can reopen up to 24 regular tabs. Private tabs stay closed.</p>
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
            + togglePref('quick','Show shortcuts','Display your favorite sites on new tabs.','quick links'),
        search: row('Default search engine','Used in the address bar and on new tabs.',
            `<select data-pref="engine" aria-label="Default search engine">${providers.map(p=>`<option>${esc(p)}</option>`).join('')}</select>`)
            + row('Site search','Manage shortcuts for searching individual websites.',button('engines','Manage','ChevronRight'),'keywords'),
        guard: row('Site controls','Use the shield in the address bar to manage blocking for each site.',
                icon('ShieldCheck'),'ads trackers protection')
            + togglePref('strictDefault','Aggressive ad blocking by default','Some sites may need standard blocking to work properly.','strict mode ads trackers')
            + row('Filter list','<span id="wx-rules"></span> domains in the local list.',button('update','Update list'),'ads trackers blocking'),
        privacy: togglePref('saveHistory','Save browsing history','Keep a list of pages visited in regular tabs.','save history')
            + row('Clear browsing data','Choose what to remove from this device.',button('erase','Choose data','ChevronRight'),'history cookies cache'),
        system: row('Use hardware acceleration when available',
            'Keep this on for smoother video. Turn it off to troubleshoot graphics problems.' +
            '<span id="wx-gpu-restart" role="status" hidden><br><strong>Close all WebX windows and reopen WebX to apply this change.</strong></span>',
            '<button class="switch" id="wx-gpu" role="switch" aria-label="Use hardware acceleration when available"></button>',
            'GPU video playback 4K performance graphics display rendering')
            + row('Memory saver','Choose when to put idle background tabs to sleep.',
            `<select data-pref="memory" aria-label="Memory saver"><option value="0">Off</option><option value="1">After 5 minutes</option><option value="2">After 10 seconds</option></select>`,'performance RAM automatic sleeping')
            + row('Tabs that stay awake','WebX skips the active tab and tabs that are loading, playing audio or downloading files. Sleeping tabs may receive notifications late.',icon('Moon'),'memory saver')
            + row('Performance','See how much memory your tabs are using.',button('tasks','Task manager','Gauge'),'tasks RAM')
            + row('Default browser','Windows manages your default browser in Settings under Apps and Default apps.',icon('Monitor'),'system windows'),
        extensions: extendedMarkup('extensions'),
        autofill: extendedMarkup('autofill'),
        language: extendedMarkup('language'),
        files: extendedMarkup('files'),
        access: extendedMarkup('access'),
        reset: extendedMarkup('reset'),
        about: row('WebX','Version 0.1 · Windows x64','<img class="wx-logo" src="mark.png" alt="">','version')
            + row('Discord support','Get help and share feedback with the WebX community.',
            `<button class="wx-action" id="wx-help" title="https://discord.gg/89YeTh3zgB">${discordMark}Join Discord${icon('ArrowUpRight')}</button>`,'support community help discord')
    };
    box.innerHTML = `<div id="wx-settings">
        <nav aria-label="Settings categories">
            <div class="wx-brand"><img src="mark.png" alt=""> WebX</div>
            <div class="wx-filter">${icon('Search')}<input id="wx-filter" type="search" placeholder="Search settings" aria-label="Search settings" autocomplete="off"></div>
            <div class="wx-nav">
                ${categories.map(([key,glyph,name])=>`<button data-category="${key}">${icon(glyph)}${name}</button>`).join('')}
            </div>
        </nav>
        <div class="wx-main">
            <div class="wx-wrap">
                <div class="wx-head"><h2 id="wx-title">Settings</h2>
                    <button id="wx-close" class="btn" aria-label="Close settings" title="Close settings (Esc)">${icon('X')}</button>
                </div>
                <div class="wx-groups">${categories.map(([key,glyph,name])=>`
                    <section id="wx-${key}-group"><h3>${name}</h3><div class="wx-sheet">${settings[key]}</div></section>`).join('')}
                <div id="wx-none" hidden>${icon('Search')}<strong>No settings found</strong><p>Try a different search term.</p></div>
                </div>
            </div>
        </div></div>`;

    const root = $('wx-settings'), filter = $('wx-filter'), start = $('wx-start');
    let current = settingsCategory();
    if (!categories.some(([key]) => key === current)) current = 'home';
    let lastRoute;
    function browse() {
        if (current !== lastRoute) {
            lastRoute = current;
            settingsRoute(current);
        }
        const terms = filter.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
        $('wx-title').textContent = terms.length ? 'Search results' : categories.find(c=>c[0]===current)[2];
        root.classList.toggle('wx-searching',!!terms.length);
        let count = 0;
        for (const [key,,name] of categories) {
            const section = $('wx-'+key+'-group');
            let matched = false;
            for (const el of section.querySelectorAll('.wx-row')) {
                const content = [name,el.dataset.match,el.textContent].join(' ').toLowerCase();
                el.hidden = terms.length ? !terms.every(term => content.includes(term)) : current !== key;
                if (!el.hidden) matched = true;
            }
            section.hidden = !matched;
            if (matched) count++;
        }
        $('wx-none').hidden = count !== 0;
        root.querySelectorAll('[data-category]').forEach(b=>b.setAttribute('aria-current',!terms.length && b.dataset.category === current ? 'page' : 'false'));
        root.querySelector('[data-category][aria-current=page]')?.scrollIntoView({block:'nearest',inline:'nearest'});
        root.querySelector('.wx-main').scrollTop = 0;
    }
    root.querySelectorAll('[data-category]').forEach(b=>b.onclick=()=>{
        current = b.dataset.category;
        filter.value = '';
        browse();
    });
    filter.oninput = browse;
    filter.onkeydown = e=>{
        if (e.key==='Escape' && filter.value) {e.preventDefault();e.stopPropagation();filter.value='';browse();}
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
            change('startUrl',url.href);
            change('startup','url');
            $('wx-site').value = url.href;
            $('wx-urlstatus').textContent='Startup page saved.';
        } catch {
            $('wx-urlstatus').textContent='Enter a valid HTTP or HTTPS address.';
            $('wx-site').focus();
        }
    };
    $('wx-update').onclick = ()=>{send('update')};
    $('wx-gpu').onclick = ()=>send('acceleration',{index:state.hardwareAcceleration === false ? 1 : 0});
    $('wx-help').onclick = ()=>go('https://discord.gg/89YeTh3zgB',true);
    for (const key of ['engines','erase','tasks']) $('wx-'+key).onclick = ()=>show(key);
    $('wx-close').onclick = closeSettings;
    bindProfile();
    bindExtendedSettings();
    browse();
    syncSettings();
}

