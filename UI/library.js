'use strict';

const groupLimit=24;
function groupPages(){
    const pages=[];
    for(const tab of state.tabs){
        if(tab.hidden||tab.url.length>=8192||!profileUrl(tab.url))continue;
        pages.push({id:tab.id,host:new URL(tab.url).host});
    }
    return pages;
}
function libraryEntry(entry){
    const {key,kind,name,count,hosts,at}=entry;
    const workspace=kind==='workspace',group=kind==='group'||workspace,windowEntry=kind==='window';
    const size=count===1?'1 tab':count+' tabs';
    const title=group?name:windowEntry?'Window · '+size:hosts[0];
    const time=new Date(at).toLocaleString([],{month:'short',day:'numeric',hour:'numeric',minute:'2-digit'});
    const detail=[group?size:time,(group||windowEntry)?hosts.join(', '):''].filter(Boolean).join(' · ');
    const action=workspace?'Switch to '+title:group?'Open '+title+' in background tabs':'Restore '+title+' in this window';
    const remove=group?'Delete '+title:'Remove '+title+' from recently closed';
    const tool=(action,label,glyph)=>`<button class="btn" data-lib="${action}" title="${esc(label)}" aria-label="${esc(label)}">${icon(glyph)}</button>`;
    return `<div class="library-row" data-entry="${esc(key)}">
        <button class="library-open" data-lib="open" title="${esc(action)}" aria-label="${esc(action+' · '+detail)}">
            ${icon(workspace?'AppWindow':group?'FolderOpen':windowEntry?'AppWindow':'Undo2')}
            <span class="ell"><bdi>${esc(title)}</bdi><small class="ell">${esc(detail)}</small></span>
        </button>
        ${workspace?tool('updateWorkspace','Update '+name+' from open tabs','RotateCw'):''}
        ${group?tool('rename','Rename '+name,'Pencil'):''}
        ${tool('delete',remove,group?'Trash2':'X')}
    </div>`;
}
function drawLibrary(box){
    if(active.hidden||state.privateWindow){
        box.innerHTML='<p>Open a regular tab to view saved groups and recently closed pages.</p>';
        return;
    }
    box.innerHTML=`<div id="library">
        <div class="library-head">
            <button id="new-group">${icon('Plus')} Save open tabs</button>
            <button class="btn" id="refresh-library" aria-label="Refresh library" title="Refresh library">${icon('RotateCw')}</button>
        </div>
        <button id="new-workspace">${icon('AppWindow')} Save workspace</button>
        <div id="library-editor"></div>
        <p id="library-message" role="status"></p>
        <div id="library-list">
            <h3>Workspaces</h3>
            <div id="workspaces"></div>
            <h3>Tab groups</h3>
            <div id="groups"></div>
            <hr><h3>Recently closed</h3>
            <div id="recent"></div>
        </div>
    </div>`;
    const root=$('library'),editor=$('library-editor'),message=$('library-message');
    const owner=active.id;
    let records=[],returnTo;
    function request(field,values={}){
        if(root.ariaBusy==='true'||active.id!==owner||active.hidden||state.privateWindow)return;
        root.ariaBusy='true';
        message.textContent=field==='list'?'Loading tabs…':'';
        send('library',{id:owner,field,...values});
    }
    function cancel(){
        editor.replaceChildren();
        message.textContent='';
        if(returnTo?.isConnected)returnTo.focus();
        else $('new-group').focus();
        returnTo=null;
    }
    function edit(source,record,remove=false,draft=''){
        const creating=!record;
        const workspace=record?.kind==='workspace'||source.id==='new-workspace';
        const replace=source.dataset.lib==='updateWorkspace';
        const pages=creating?groupPages():[];
        if(creating&&!pages.length){message.textContent='Open a web page before saving a group.';return}
        returnTo=source;
        message.textContent='';
        const title=remove?'Delete “'+record.name+'”?':replace?'Update “'+record.name+'”?':
            workspace?(creating?'Save workspace':'Rename workspace'):creating?'New tab group':'Rename group';
        const label=workspace?'Workspace name':'Group name';
        editor.innerHTML=`<form autocomplete="off">
            <strong>${esc(title)}</strong>
            ${remove?'<p>Open tabs will stay open.</p>':replace?'':`<input class="field" id="group-name" maxlength="60" required placeholder="${label}" aria-label="${label}">`}
            ${workspace&&(creating||replace)?`<p>${replace?'Replace the saved workspace with':'Save'} the regular pages in this window, including pins and tab groups. Up to 24 pages. Private and blank tabs stay out.</p>`:''}
            ${creating&&!workspace?`<div class="group-choices">
                <label><input type="checkbox" id="group-all"> <span id="group-count"></span></label>
                <div id="group-pages">
                ${pages.map(({id,host},i)=>`<label><input type="checkbox" value="${id}" ${i<groupLimit?'checked':''}>
                    <span class="ell" dir="ltr">${esc(host)}</span><small>${id===owner?'Current':'Tab '+(i+1)}</small></label>`).join('')}
                </div>
            </div>`:''}
            <div class="library-actions">
                <button type="button" id="group-cancel">Cancel</button>
                <button type="submit" id="group-save">${remove?'Delete':replace?'Update':creating?(workspace?'Save workspace':'Save group'):'Rename'}</button>
            </div>
        </form>`;
        const name=$('group-name'),submit=$('group-save');
        const selected=()=>Array.from(editor.querySelectorAll('#group-pages input:checked'),el=>el.value);
        const update=()=>{
            const count=selected().length;
            if(creating&&!workspace){
                const limit=Math.min(groupLimit,pages.length);
                $('group-all').checked=count===limit;
                $('group-all').indeterminate=count>0&&count<limit;
                $('group-count').textContent=count+' of '+pages.length+' selected'+(pages.length>groupLimit?' · limit 24':'');
            }
            submit.disabled=!replace&&!remove&&(!name.value.trim()||creating&&!workspace&&(!count||count>groupLimit));
        };
        if(creating&&!workspace)$('group-all').onchange=()=>{
            editor.querySelectorAll('#group-pages input').forEach((el,i)=>el.checked=$('group-all').checked&&i<groupLimit);
            update();
        };
        if(name)name.value=record?.name||draft;
        editor.oninput=e=>{if(e.target.id!=='group-all')update()};
        $('group-cancel').onclick=cancel;
        editor.onkeydown=e=>{
            if(e.key==='Escape'){e.preventDefault();e.stopPropagation();cancel()}
        };
        editor.firstElementChild.onsubmit=e=>{
            e.preventDefault();
            if(submit.disabled)return;
            if(remove)request('delete',{selection:record.key});
            else if(replace)request('updateWorkspace',{selection:record.key});
            else if(creating&&workspace)request('createWorkspace',{value:name.value.trim()});
            else if(creating){
                const links=selected();
                const current=new Map(groupPages().map(p=>[p.id,p.host]));
                if(pages.some(p=>links.includes(String(p.id))&&p.host!==current.get(p.id))){
                    const draft=name.value;
                    cancel();
                    edit(source,null,false,draft);
                    if($('group-name'))message.textContent='The selected tabs changed. Review the list before saving.';
                    return;
                }
                request('save',{value:name.value.trim(),links});
            }
            else request('rename',{value:name.value.trim(),selection:record.key});
        };
        update();
        if(name){name.focus();name.select()}
        else $('group-cancel').focus();
    }
    $('new-group').onclick=e=>edit(e.currentTarget);
    $('new-workspace').onclick=e=>edit(e.currentTarget);
    $('refresh-library').onclick=()=>request('list');
    $('library-list').onclick=e=>{
        const button=e.target.closest('[data-lib]');
        if(!button||root.ariaBusy==='true')return;
        const entry=records.find(r=>r.key===button.closest('[data-entry]').dataset.entry);
        if(!entry)return;
        const field=button.dataset.lib;
        if(field==='rename'||field==='updateWorkspace'||field==='delete'&&['group','workspace'].includes(entry.kind))edit(button,entry,field==='delete');
        else request(field,{selection:entry.key});
    };
    root.addEventListener('report',({detail:m})=>{
        root.ariaBusy='false';
        message.textContent=m.message||'';
        if(!m.entries)return;
        const focus=document.activeElement.closest('[data-entry]')?.dataset.entry||returnTo?.closest('[data-entry]')?.dataset.entry;
        const editing=!!editor.childElementCount;
        if(m.message&&!m.failed){editor.replaceChildren();returnTo=null}
        records=m.entries;
        const workspaces=records.filter(r=>r.kind==='workspace');
        const groups=records.filter(r=>r.kind==='group');
        const recent=records.filter(r=>r.kind==='window'||r.kind==='tab');
        $('workspaces').innerHTML=workspaces.length?workspaces.map(libraryEntry).join('')+'<p>Select a workspace to switch regular tabs.</p>':
            '<p>Save a window with its groups and pinned pages. Switch between saved setups here.</p>';
        $('groups').innerHTML=groups.length?groups.map(libraryEntry).join('')+'<p>Pages load when you select their tabs.</p>':
            '<p>Save a set of tabs to open together later.</p>';
        $('recent').innerHTML=!prefs.saveHistory?'<p>Recently closed tabs are off while browsing history is off.</p>':
            recent.length?recent.map(libraryEntry).join(''):'<p>No recently closed tabs or windows.</p>';
        if(!m.failed&&(focus||editing&&m.message)){
            const row=[...root.querySelectorAll('[data-entry]')].find(el=>el.dataset.entry===focus);
            (row?.firstElementChild||$('new-group')).focus({preventScroll:true});
        }
    });
    request('list');
}
window.chrome.webview.addEventListener('message',({data:m})=>{
    if(pane!=='library'||active.hidden||state.privateWindow||!$('library'))return;
    if(m.kind==='library'&&m.id===active.id)$('library').dispatchEvent(new CustomEvent('report',{detail:m}));
    if(m.kind==='recoveryCleared'||m.kind==='cleared'){
        $('recent').replaceChildren();
        $('refresh-library').click();
    }
});

function drawTasks(box){
    box.innerHTML=`<div id="tasks">
        <div class="line"><b>Tab memory</b>
            <button class="btn" data-cmd="stats" title="Refresh memory" aria-label="Refresh memory">${icon('RotateCw')}</button>
        </div>
        <div id="tablist"></div>
        <p>Bars compare each renderer with the largest one shown. Tabs can share a renderer.</p>
        ${item('Gauge','Memory saver','data-pane="memory"',icon('ChevronRight'))}
    </div>`;
    $('tablist').onclick=e=>{
        const b=e.target.closest('[data-sleep]');
        if(b&&!b.disabled)send('library',{field:'sleep',id:+b.dataset.sleep});
    };
    syncTasks();
}
function syncTasks(){
    const root=$('tasks');
    if(!root)return;
    const tabs=state.tabs.filter(t=>!!t.hidden===!!active.hidden);
    const ids=tabs.map(t=>t.id).join(',');
    if(root.dataset.ids!==ids){
        root.dataset.ids=ids;
        $('tablist').innerHTML=tabs.map(t=>`<div class="task-row" id="task-${t.id}">
            <button class="task-tab" data-wake="${t.id}">
                <span class="ell"></span>
                <small><span id="mem${t.id}">Checking…</span><span class="task-state"></span></small>
                <meter aria-hidden="true" hidden></meter>
            </button>
            <button class="btn" data-sleep="${t.id}">${icon('Moon')}</button>
            <button class="btn" data-end="${t.id}">${icon('X')}</button>
        </div>`).join('');
        send('stats');
    }
    for(const t of tabs){
        const row=$('task-'+t.id);
        const status=t.sleeping?'Sleeping':t.id===state.active?'Current':t.id===state.sideTab?'Split view':
            t.audio?'Playing':t.busy?'Loading':'';
        const name=sections.has(t.id)?'Settings':!t.url?'New tab':
            !t.title||/https?:\/\/|[?&](?:token|session|key)=/i.test(t.title)?(profileUrl(t.url)?new URL(t.url).host:'Web page'):t.title;
        const key=JSON.stringify([name,status,t.canSleep]);
        if(row.dataset.content===key)continue;
        row.dataset.content=key;
        row.querySelector('.ell').textContent=name;
        row.querySelector('.task-state').textContent=status;
        const sleep=row.querySelector('[data-sleep]'),close=row.querySelector('[data-end]');
        sleep.disabled=!t.canSleep||!!status;
        sleep.title=sleep.disabled?(t.sleeping?'Already asleep':'Tab is in use'):'Put tab to sleep';
        sleep.setAttribute('aria-label',sleep.title+' · '+name);
        close.title='Close tab';
        close.setAttribute('aria-label','Close tab · '+name);
    }
}
function taskStats(items){
    if(pane!=='tasks'||!$('tasks'))return;
    const bytes=new Map(items.map(t=>[t.id,t.bytes]));
    const visible=state.tabs.filter(t=>$('task-'+t.id));
    const largest=visible.reduce((max,t)=>Math.max(max,bytes.get(t.id)||0),1);
    for(const t of visible){
        const amount=bytes.get(t.id);
        const row=$('task-'+t.id),meter=row.querySelector('meter');
        meter.hidden=!(amount>0);
        if(amount>0){meter.max=largest;meter.value=amount}
        const label=$('mem'+t.id);
        label.textContent=amount>0?(amount<1048576?'<1 MiB':Math.round(amount/1048576)+' MiB'):
            sections.has(t.id)?'Settings':!t.url?'New tab':t.sleeping?'Sleeping':'Memory unavailable';
        label.hidden=!(amount>0)&&(!t.url||t.sleeping||sections.has(t.id));
    }
}
