'use strict';

// Ask and Default both remove the saved decision. Use Default where WebView2
// applies its own policy without necessarily displaying a permission prompt.
const webxPermissions = [
    ['Camera','Camera','Ask'],
    ['Microphone','Microphone','Ask'],
    ['Geolocation','Location','Ask'],
    ['Notifications','Notifications','Default'],
    ['ClipboardRead','Read clipboard','Ask'],
    ['Autoplay','Autoplay','Default'],
    ['MultipleAutomaticDownloads','Automatic downloads','Ask'],
    ['OtherSensors','Motion and light sensors','Default'],
    ['LocalFonts','Local fonts','Ask'],
    ['WindowManagement','Window placement','Ask'],
    ['PersistentStorage','Persistent storage','Default'],
    ['MidiSystemExclusiveMessages','MIDI system messages','Ask'],
    ['FileReadWrite','Selected files and folders','Ask']
];
let permissionRequest=0;
function permissionMarkup(){
    return `<div class="wx-row wx-stack" data-match="permissions allow block deny ask camera microphone mic location gps geolocation notifications clipboard autoplay automatic downloads sensors fonts window placement storage midi files">
        <div class="wx-label"><strong>Saved site permissions</strong>
        <p>Click the icon to the left of a web address to change that site's access. Choose Ask or Default to remove a saved decision.</p></div>
        <div id="wx-perm-settings" class="wx-perm"></div></div>`;
}
function permissionOrigin(){
    try {
        const u=new URL(active.url);
        if (!u.username && !u.password && ['https:','http:'].includes(u.protocol)) return u.origin;
    } catch {}
    return '';
}
function permissionRefreshButton(){
    return `<button class="btn" id="wx-perm-refresh" aria-label="Refresh permissions" title="Refresh permissions">${icon('RotateCw')}</button>`;
}
function permissionBody(){
    return `<p role="status" class="perm-note"></p><div class="perm-entries"></div>
        <p class="perm-explain">Ask and Default use browser rules. You may not see a prompt for notifications. Windows can also limit access.</p>`;
}
function bindPermissions(){
    const root=$('wx-perm-settings');
    if (!root) return;
    if ($('wx-permissions-group').hidden) {
        root.replaceChildren();
        return;
    }
    if (root.childElementCount) return;
    root.innerHTML=`<div class="perm-toolbar">${icon('Search')}
        <input type="search" id="wx-perm-filter" placeholder="Find a site or permission" aria-label="Find a site or permission" autocomplete="off" spellcheck="false">
        ${permissionRefreshButton()}</div>
        <p class="perm-mode">${active.hidden?'This private session only':'Regular profile'}</p>${permissionBody()}`;
    $('wx-perm-filter').oninput=()=>filterPermissions(root);
    $('wx-perm-filter').onkeydown=e=>{
        if (e.key==='Escape' && e.target.value) {
            e.preventDefault(); e.stopPropagation(); e.target.value='';filterPermissions(root);
        }
    };
    enablePermissions(root);
}
function drawSiteInfo(box){
    const origin=permissionOrigin();
    box.innerHTML=`<div class="wx-perm" id="wx-perm-site" data-origin="${esc(origin)}" data-busy="${!!active.busy}">
        <div class="perm-toolbar perm-site">
            ${icon(origin.startsWith('https:')?'Globe':'CircleAlert')}
            <div><b dir="ltr">${esc(origin||'Site unavailable')}</b>
                <small>${active.hidden?'Private session':'Regular profile'}${origin.startsWith('http:')?' · Unencrypted HTTP':''}</small></div>
            ${permissionRefreshButton()}
        </div>
        ${permissionBody()}
        <button class="secondary" id="wx-perm-all">All site permissions ${icon('ChevronRight')}</button>
    </div>`;
    $('wx-perm-all').onclick=()=>navigateSettings('webx://settings/permissions');
    const root=$('wx-perm-site');
    if(origin&&!active.busy&&typeof showConnection==='function')showConnection(root,origin);
    if (!origin || active.busy) {
        root.querySelector('.perm-note').textContent=active.busy?'Waiting for this site to load…':'Permissions are unavailable for this page.';
        $('wx-perm-refresh').disabled=true;
        return;
    }
    enablePermissions(root);
}
function syncSiteInfo(){
    const root=$('wx-perm-site');
    if (!root || root.dataset.origin!==permissionOrigin() || root.dataset.busy!==String(!!active.busy)) drawPane();
}
function requestPermissions(root,value='list',origin=root.dataset.origin||'',index=0){
    if (!root.isConnected || root.getAttribute('aria-busy')==='true') return;
    root.setAttribute('aria-busy','true');
    root.dataset.token=String(++permissionRequest);
    root.querySelector('.perm-note').textContent=value==='list'?'Checking permissions…':'Saving…';
    root.querySelectorAll('button,select').forEach(el=>el.disabled=true);
    send('permissions',{id:active.id,field:root.id==='wx-perm-site'?'site':'settings',
        url:origin,value,index,selection:root.dataset.token});
}
function enablePermissions(root){
    $('wx-perm-refresh').onclick=()=>requestPermissions(root);
    root.onchange=e=>{
        const select=e.target.closest('select[data-kind]');
        if (!select) return;
        const index=Number(select.value);
        const origin=select.closest('[data-origin]').dataset.origin;
        if (index===1) {
            // Keep showing the actual stored state until the user has confirmed.
            select.value=select.dataset.state;
            const label=webxPermissions.find(([key])=>key===select.dataset.kind)[1];
            confirmPermission(root,select,origin,select.dataset.kind,index,label);
        } else requestPermissions(root,select.dataset.kind,origin,index);
    };
    root.onclick=e=>{
        const reset=e.target.closest('[data-perm-reset]');
        if (reset) confirmPermission(root,reset,reset.closest('[data-origin]').dataset.origin,'reset',0);
    };
    requestPermissions(root);
}
function confirmPermission(root,source,origin,kind,index,label){
    root.querySelector('.perm-confirm')?.remove();
    const confirm=document.createElement('div');
    confirm.className='perm-confirm';
    const ask=kind==='reset'?'Clear all allowed and blocked permissions?':'Allow this permission for this site?';
    confirm.setAttribute('role','group');
    confirm.setAttribute('aria-label',ask);
    confirm.innerHTML=`<strong>${ask}</strong>${label?`<div>${esc(label)}</div>`:''}<div dir="ltr">${esc(origin)}</div>
        <div class="perm-actions"><button class="perm-cancel">Cancel</button>
        <button class="perm-apply">${kind==='reset'?'Reset':'Allow'}</button></div>`;
    (source.closest('.perm-choice')||source).after(confirm);
    const cancel=()=>{confirm.remove();source.focus()};
    confirm.querySelector('.perm-cancel').onclick=cancel;
    confirm.querySelector('.perm-apply').onclick=()=>requestPermissions(root,kind,origin,index);
    confirm.onkeydown=e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();cancel()}};
    confirm.querySelector('.perm-cancel').focus();
}
function permissionControls(origin,decisions){
    const https=origin.startsWith('https:');
    const select=([kind,name,defaultLabel])=>{
        const state=decisions[kind]==='Allow'?1:decisions[kind]==='Deny'?2:0;
        return `<label class="perm-choice"><span>${name}</span>
            <select data-kind="${kind}" data-state="${state}" aria-label="${esc(name+' for '+origin)}">
                <option value="0" ${!state?'selected':''}>${defaultLabel}</option>
                <option value="1" ${state===1?'selected':''} ${https?'':'disabled'}>Allow</option>
                <option value="2" ${state===2?'selected':''}>Block</option>
            </select></label>`;
    };
    return `${!https?'<p>Allow is available only on HTTPS sites.</p>':''}
        ${webxPermissions.slice(0,6).map(select).join('')}
        <details class="perm-more"><summary>More permissions</summary>${webxPermissions.slice(6).map(select).join('')}</details>
        <button class="secondary" data-perm-reset ${Object.keys(decisions).length?'':'disabled'}>Reset permissions</button>`;
}
function filterPermissions(root){
    const query=$('wx-perm-filter').value.toLowerCase().trim();
    const words=query.split(/\s+/);
    root.querySelector('.perm-confirm')?.remove();
    let shown=0;
    for (const row of root.querySelectorAll('.perm-origin')){
        row.hidden=!words.every(word=>row.dataset.match.includes(word));
        if(!row.hidden)shown++;
    }
    const empty=root.querySelector('.perm-empty');
    if(empty){
        empty.hidden=!!shown;
        empty.textContent=query?'No matching sites.':'No saved site permissions.';
    }
}
function permissionReport(m){
    const root=$('wx-perm-site')||$('wx-perm-settings');
    if (active.id!==m.id||!root||!root.childElementCount||m.token!==root.dataset.token) return;
    const result=root.querySelector('.perm-entries');
    root.setAttribute('aria-busy','false');
    $('wx-perm-refresh').disabled=false;
    if ($('wx-perm-all')) $('wx-perm-all').disabled=false;
    root.querySelector('.perm-note').textContent=m.error||(m.changed?'Permissions saved. Reload open pages to apply changes.':'');
    if (m.error) {result.replaceChildren();return;}
    if(root.dataset.origin) {
        const more=result.querySelector('.perm-more')?.open;
        result.innerHTML=permissionControls(root.dataset.origin,m.entries[root.dataset.origin]||{});
        result.querySelector('.perm-more').open=!!more;
        return;
    }
    const opened=new Map(Array.from(result.querySelectorAll('.perm-origin[open]'),
        row=>[row.dataset.origin,!!row.querySelector('.perm-more')?.open]));
    const origins=Object.keys(m.entries).sort();
    result.innerHTML=origins.map(origin=>{
        const decisions=m.entries[origin];
        const labels=webxPermissions.filter(([kind])=>decisions[kind]).map(([kind,name])=>name+(decisions[kind]==='Allow'?' allowed':' blocked'));
        return `<details class="perm-origin" data-origin="${esc(origin)}" data-match="${esc([origin,...labels].join(' ').toLowerCase())}">
            <summary><b dir="ltr">${esc(origin)}</b><small>${esc(labels.join(' · '))}</small></summary>
            <div class="perm-edit"></div></details>`;
    }).join('')+'<p class="perm-empty"></p>';
    // Create the full control set only for expanded sites.
    for(const row of result.querySelectorAll('.perm-origin')) {
        const origin=row.dataset.origin, body=row.querySelector('.perm-edit');
        row.ontoggle=()=>{
            if(row.open&&!body.childElementCount){
                body.innerHTML=permissionControls(origin,m.entries[origin]);
                if(opened.get(origin))body.querySelector('.perm-more').open=true;
            }
            if(!row.open)body.replaceChildren();
        };
        row.open=opened.has(origin);
    }
    filterPermissions(root);
}
