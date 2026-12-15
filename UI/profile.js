'use strict';

const profileAvatars = [
    ['🌎','Earth'], ['🚀','Rocket'], ['🦊','Fox'], ['🐼','Panda'],
    ['🌿','Leaves'], ['🌙','Moon'], ['🎧','Headphones'], ['🎮','Gamepad']
];

function profileMarkup() {
    return `<div class="wx-row wx-stack" data-match="avatar picture user name icon">
        <div class="wx-label"><strong>Profile name and icon</strong><p>Choose how your profile appears on this device.</p></div>
        <form id="wx-profile-form" autocomplete="off">
            <div class="wx-url">
                <span id="wx-avatar" aria-hidden="true"></span>
                <input class="field" id="wx-profile-name" maxlength="32" placeholder="Profile name" aria-label="Profile name" required>
                <button type="submit" class="wx-action">Save</button>
            </div>
            <div id="wx-avatars" role="group" aria-label="Profile icon">
                ${profileAvatars.map(([emoji,title]) => `<button type="button" title="${title}" aria-label="${title}">${emoji}</button>`).join('')}
            </div>
        </form>
    </div>
    <div class="wx-row" data-match="sync bookmarks across devices computers shared folder onedrive dropbox">
        <div class="wx-label"><strong>Bookmark sync</strong>
            <p>Choose the same private folder on each PC through a service like OneDrive. Bookmark titles and links sync. Folder organization stays on this PC.</p>
            <p id="sync-status" role="status"></p></div>
        <div class="wx-url">
            <button class="wx-action" id="sync-connect" disabled>Choose folder</button>
            <button class="wx-action" id="sync-now" hidden>Sync now</button>
            <button class="wx-action" id="sync-stop" hidden>Disconnect</button>
        </div>
    </div>
    <div class="wx-row" data-match="import browser favorites history bookmarks migrate passwords logins brave">
        <div class="wx-label"><strong>Import from another browser</strong>
            <p>${active.hidden?'Open a regular tab to import your data.':'Bring your history and bookmarks into WebX on this device.'}</p></div>
        <button class="wx-action" id="wx-source" aria-expanded="false" aria-controls="wx-transfer" ${active.hidden?'disabled':''}>Choose profile${icon('ChevronDown')}</button>
        <div id="wx-transfer" hidden>
            <p role="status" id="wx-transfer-status"></p>
            <form id="wx-transfer-form" hidden>
                <label for="wx-source-list">Browser profile</label>
                <select id="wx-source-list"></select>
                <label class="checkrow"><input type="checkbox" id="wx-history">Browsing history</label>
                <label class="checkrow"><input type="checkbox" id="wx-bookmarks">Bookmarks</label>
                <p>WebX keeps bookmark folders, skips duplicate links and leaves the original profile unchanged.</p>
                <div class="wx-url"><button class="wx-action wx-primary" type="submit" id="wx-transfer-start">Import selected</button></div>
            </form>
            <p>Import passwords separately from a CSV. Sign in again to start a new session.</p>
            <button class="wx-action" data-open="autofill">Autofill and passwords${icon('ChevronRight')}</button>
        </div>
    </div>
    <div class="wx-row" data-match="restore bookmarks favorites backup file html json">
        <div class="wx-label"><strong>Import bookmarks and settings</strong>
            <p>Choose a bookmarks HTML file from another browser or a WebX backup.</p></div>
        <button class="wx-action" id="wx-import">Choose file${icon('FolderOpen')}</button>
        <input type="file" id="wx-import-file" accept=".html,.htm,.json" hidden>
        <div id="wx-preview" hidden>
            <strong id="wx-filename"></strong>
            <label class="checkrow"><input type="checkbox" id="wx-add-links"><span id="wx-link-count"></span></label>
            <label class="checkrow"><input type="checkbox" id="wx-add-settings"><span id="wx-setting-count"></span></label>
            <p id="wx-import-info"></p>
            <div class="wx-url"><button class="wx-action" id="wx-confirm-import">Import</button>
                <button class="wx-action" id="wx-cancel-import">Cancel</button></div>
        </div>
    </div>
    <div class="wx-row" data-match="export backup bookmarks settings download json">
        <div class="wx-label"><strong>Export bookmarks and settings</strong>
            <p>Save a WebX JSON backup of your bookmarks and preferences. This excludes passwords, cookies and browsing history.</p></div>
        <button class="wx-action" id="wx-export">Export${icon('Download')}</button>
    </div>`;
}

function profileUrl(raw) {
    if (typeof raw !== 'string' || raw.length > 32760 || /[\\\p{Cc}\p{Cf}]/u.test(raw) ||
        !/^https?:\/\/[^\s/?#@%]+(?:[/?#]|$)/i.test(raw)) return '';
    try {
        const u = new URL(raw);
        return u.username || u.password || u.href.length > 32760 ? '' : u.href;
    } catch { return ''; }
}

// Project both imports and exports onto explicitly supported, typed fields.
function profilePreferences(input) {
    const out = {};
    if (!input || typeof input !== 'object' || Array.isArray(input)) return out;
    const name = input.profileName;
    if (profileAvatars.some(([emoji]) => emoji === input.profileIcon)) out.profileIcon = input.profileIcon;
    if (typeof name === 'string' && name.trim() && name.length <= 32 && !/[<>\p{Cc}\p{Cf}]/u.test(name))
        out.profileName = name.trim();
    for (const k of ['side','light','clock','quick','fullurl','strictDefault','saveHistory','videoResume','ask','large','compact','bookmarkBar','collapsed','motion','blank'])
        if (typeof input[k] === 'boolean') out[k] = input[k];
    if (['','en-US','en-GB','es','fr','de','it','pt-BR','nl','pl','ru','tr','ar','hi','zh-CN','zh-TW','ja','ko'].includes(input.language))
        out.language = input.language;
    if ([50,67,75,80,90,100,110,125,150,175,200].includes(input.pageZoom)) out.pageZoom = input.pageZoom;
    if (['dusk','aurora','slate'].includes(input.wall)) out.wall = input.wall;
    if ([0,1,2].includes(input.memory)) out.memory = input.memory;
    if (providers.includes(input.engine)) out.engine = input.engine;
    const site = profileUrl(input.startUrl);
    if (site && site.length <= 4096) out.startUrl = site;
    if (['new','resume'].includes(input.startup) || (input.startup === 'url' && out.startUrl))
        out.startup = input.startup;
    return out;
}

function cleanFolder(path){
    if(!Array.isArray(path))return [];
    return path.slice(0,24).filter(name=>typeof name==='string')
        .map(name=>name.replace(/[\p{Cc}\p{Cf}]/gu,' ').trim().slice(0,96).toWellFormed()).filter(Boolean);
}

function profileLinks(rows, existing = []) {
    const seen = new Set(existing.map(b => profileUrl(b.url)));
    const links = [];
    for (const row of rows) {
        const url = profileUrl(row?.url);
        if (!url || seen.has(url)) continue;
        seen.add(url);
        const title = typeof row.title === 'string' ?
            row.title.replace(/[\p{Cc}\p{Cf}]/gu,' ').trim().slice(0,240) : '';
        const folder=cleanFolder(row.folder);
        links.push({title:title || new URL(url).hostname,url,...(folder.length?{folder}:{})});
    }
    return links;
}

function readProfileFile(text, jsonFile) {
    if (jsonFile) {
        const src = JSON.parse(text);
        if (src?.format !== 'WebX' || src.version !== 1 || !Array.isArray(src.bookmarks))
            throw Error('Invalid WebX backup');
        return {links:profileLinks(src.bookmarks,bookmarks), settings:profilePreferences(src.preferences)};
    }
    // Parse the HTML in an inert template. Never attach its elements or use its base URL.
    const template = document.createElement('template');
    template.innerHTML = text;
    const paths=new WeakMap();
    const rows = Array.from(template.content.querySelectorAll('a[href]'), a => {
        const list=a.closest('dl');
        if(list&&!paths.has(list)){
            const names=[];
            // Netscape bookmark exports put the folder heading just before its child list.
            for(let node=list;node&&names.length<24;node=node.parentElement?.closest('dl')){
                const heading=node.previousElementSibling;
                if(heading?.matches('h3'))names.unshift(heading.textContent);
            }
            paths.set(list,names);
        }
        return {title:a.textContent, url:a.getAttribute('href').trim(),folder:paths.get(list)};
    });
    return {links:profileLinks(rows,bookmarks), settings:{}};
}

function exportProfile() {
    const data = {format:'WebX',version:1,bookmarks:profileLinks(bookmarks),preferences:profilePreferences(prefs)};
    const a = document.createElement('a');
    a.download = 'WebX-backup-' + new Date().toISOString().slice(0,10) + '.json';
    a.href = URL.createObjectURL(new Blob([JSON.stringify(data,null,2)],{type:'application/json'}));
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 60000);
}

// Recent visits stay small and cheap to write. The older, imported list only
// changes when importing or removing pages, including a full history clear.
function combineVisits(recent, imported) {
    if (!imported.length) return recent;
    const latest = new Map(recent.map(v => [v.url,v]));
    for (const v of imported) {
        const previous = latest.get(v.url);
        if (!previous || v.at > previous.at) latest.set(v.url,v);
    }
    return [...latest.values()].sort((a,b)=>b.at-a.at);
}

function forgetVisit(url) {
    if (!url) return false;
    const archive = importedVisits.filter(v=>v.url!==url);
    const recent = recentVisits.filter(v=>v.url!==url);
    if (archive.length!==importedVisits.length && !save('importedHistory',archive)) return false;
    importedVisits=archive;
    if (recent.length!==recentVisits.length && !save('history',recent)) return false;
    recentVisits=recent;
    historyLog=combineVisits(recent,archive);
    return true;
}

function mergeProfileData(data) {
    const result = {pages:0, links:0, failed:false, limited:!!data.truncated};
    if (data.history.length) {
        const recent = read('history',[]);
        const archive = read('importedHistory',[]);
        const known = new Map(combineVisits(recent,archive).map(v=>[v.url,v.at]));
        const next = new Map(archive.map(v=>[v.url,v]));
        let added=0;
        for(const v of data.history){
            const url=profileUrl(v.url);
            if(!url || !Number.isSafeInteger(v.at) || v.at<=0 || v.at>253402300799999 ||
                (known.get(url)||0)>=v.at) continue;
            if(next.size>=10000 && !next.has(url)){result.limited=true;continue}
            next.set(url,{url,title:String(v.title||new URL(url).hostname).slice(0,240),at:v.at});
            known.set(url,v.at);
            added++;
        }
        const rows = [...next.values()];
        if(added && !save('importedHistory',rows)) result.failed=true;
        else {
            importedVisits=rows;
            recentVisits=recent;
            historyLog=combineVisits(recent,rows);
            result.pages=added;
        }
    }
    if (data.bookmarks.length) {
        const existing=read('bookmarks',[]);
        const links=profileLinks(data.bookmarks,existing);
        const next=existing.concat(links);
        if(links.length && !save('bookmarks',next)) result.failed=true;
        else {
            bookmarks=next;
            result.links=links.length;
            mark();
        }
    }
    return result;
}

let onTransferMessage;
function bindTransfer(){
    const button=$('wx-source'), box=$('wx-transfer'), form=$('wx-transfer-form');
    const list=$('wx-source-list'), status=$('wx-transfer-status'), start=$('wx-transfer-start');
    const history=$('wx-history'), links=$('wx-bookmarks');
    let sources=[], waiting='', profile;
    function available(){
        start.disabled=!!waiting || !(history.checked || links.checked);
    }
    function pick(){
        profile=sources[list.selectedIndex];
        history.checked=!!profile.history;
        links.checked=!!profile.bookmarks;
        history.disabled=!profile.history;
        links.disabled=!profile.bookmarks;
        status.textContent='';
        available();
    }
    function busy(cmd){
        waiting=cmd;
        button.disabled=!!cmd;
        list.disabled=!!cmd;
        if(cmd) history.disabled=links.disabled=true;
        available();
    }
    button.onclick=()=>{
        box.hidden=!box.hidden;
        button.setAttribute('aria-expanded',String(!box.hidden));
        if(box.hidden)return;
        form.hidden=true;
        status.textContent='Looking for browser profiles…';
        busy('importSources');
        send(waiting);
    };
    list.onchange=pick;
    history.onchange=links.onchange=available;
    form.onsubmit=e=>{
        e.preventDefault();
        if(start.disabled || !profile)return;
        status.textContent='Importing on this device…';
        busy('browserImport');
        send(waiting,{id:profile.id,history:history.checked,bookmarks:links.checked});
    };
    onTransferMessage=m=>{
        if(m.kind!==waiting || !box.isConnected || active.hidden || state.privateWindow)return;
        if(waiting==='browserImport' && m.id!==profile.id)return;
        busy('');
        if(m.kind==='importSources'){
            sources=m.sources||[];
            if(!sources.length){
                status.textContent=m.error||'No Brave history or bookmarks found. You can also import bookmarks from an HTML file.';
                return;
            }
            list.replaceChildren(...sources.map(s=>new Option('Brave · '+s.label,s.id)));
            pick();
            form.hidden=false;
            list.focus();
            return;
        }
        history.disabled=!profile.history;
        links.disabled=!profile.bookmarks;
        if(m.error){status.textContent=m.error;return}
        const {pages,links:count,failed,limited}=mergeProfileData(m);
        const saved=[];
        if(pages)saved.push(pages.toLocaleString()+' history '+(pages===1?'entry':'entries'));
        if(count)saved.push(count.toLocaleString()+' bookmark'+(count===1?'':'s'));
        const summary=saved.length?'Imported '+saved.join(' and ')+'.':failed?'':'No new pages or bookmarks found.';
        status.textContent=[summary,failed?'WebX couldn’t save all the data. Check the available storage and try again.':'',
            limited?'Some items exceeded the import limit.':''].filter(Boolean).join(' ');
        if(!failed)form.hidden=true;
        button.focus();
    };
}

function bindProfile() {
    bindBookmarkSync();
    bindTransfer();
    const field = $('wx-profile-name'), avatar = $('wx-avatar');
    const choices = $('wx-avatars').querySelectorAll('button');
    function choose(emoji) {
        avatar.textContent = emoji;
        for (const b of choices) b.setAttribute('aria-pressed', b.textContent === emoji);
    }
    function resetForm() {
        const local = profilePreferences(prefs);
        field.value = local.profileName || 'Personal';
        choose(local.profileIcon || '🌎');
    }
    resetForm();
    for (const b of choices) b.onclick = () => choose(b.textContent);
    $('wx-profile-form').onsubmit = e => {
        e.preventDefault();
        const name = profilePreferences({profileName:field.value}).profileName;
        if (!name) { field.focus(); toast('Enter a name without angle brackets or control characters.'); return; }
        if(!changePreferences({profileIcon:avatar.textContent,profileName:name}))return;
        field.value = name;
        toast('Profile saved');
    };

    const picker = $('wx-import-file'), preview = $('wx-preview'), apply = $('wx-confirm-import');
    const links = $('wx-add-links'), settings = $('wx-add-settings');
    let pending;
    const cancel = () => { pending = null; preview.hidden = true; $('wx-import').focus(); };
    $('wx-export').onclick = exportProfile;
    $('wx-import').onclick = () => { picker.value = ''; picker.click(); };
    $('wx-cancel-import').onclick = cancel;
    links.onchange = settings.onchange = () => { apply.disabled = !links.checked && !settings.checked; };
    picker.onchange = async () => {
        const file = picker.files[0];
        if (!file) return;
        cancel();
        if (file.size > 32 * 1024 * 1024) { toast('Choose a file under 32 MB.'); return; }
        try {
            const text = await file.text();
            if (!picker.isConnected || picker.files[0] !== file) return;
            pending = readProfileFile(text, /\.json$/i.test(file.name));
            const n = pending.links.length, count = Object.keys(pending.settings).length;
            if (!n && !count) { toast('No new web bookmarks or supported WebX settings found.'); return; }
            $('wx-filename').textContent = file.name;
            links.parentElement.hidden = !n;
            settings.parentElement.hidden = !count;
            links.checked = n > 0;
            settings.checked = count > 0;
            $('wx-link-count').textContent = 'Add '+n.toLocaleString()+' new bookmark'+(n===1?'':'s');
            $('wx-setting-count').textContent = 'Apply '+count+' WebX setting'+(count===1?'':'s')+' from this backup';
            const start = pending.settings.startUrl;
            $('wx-import-info').textContent = start ? 'Saved startup page · '+start :
                'Existing bookmarks stay in place. Duplicate links are skipped.';
            apply.disabled = false;
            preview.hidden = false;
            (n ? links : settings).focus();
        } catch { toast('Choose a bookmarks HTML file or a valid WebX JSON backup.'); }
    };
    apply.onclick = () => {
        if (!pending) return;
        if (links.checked) {
            const next = bookmarks.concat(profileLinks(pending.links,bookmarks));
            save('bookmarks',next);
            if (JSON.stringify(read('bookmarks',[])) !== JSON.stringify(next)) {
                toast('Unable to save these bookmarks. Try a smaller file.');
                return;
            }
            bookmarks = next;
            mark();
        }
        if (settings.checked) {
            if(!changePreferences(pending.settings)){
                if(links.checked)toast('Bookmarks imported. WebX couldn’t save the settings.');
                return;
            }
            resetForm();
            $('wx-start').value = prefs.startup || 'new';
            $('wx-site').value = prefs.startUrl || '';
            $('wx-startform').hidden = prefs.startup !== 'url';
            $('wx-resume-tip').hidden = prefs.startup !== 'resume';
            $('wx-urlstatus').textContent = '';
            syncSettings();
        }
        addressUI();
        cancel();
        toast('Import complete');
    };
}
