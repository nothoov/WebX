'use strict';
let grabRequest=0;
function setupDownloadManager(){
    const root=$('downloads-view'),toolbar=root.querySelector('.dl-toolbar');
    toolbar.insertAdjacentHTML('beforeend','<button id="dl-expand" aria-label="Expand download manager" title="Download manager (Ctrl+J)">'+icon('Expand')+'</button>');
    $('dl-expand').onclick=()=>setDownloadManager(!document.body.classList.contains('downloads-wide'));
    const entry=document.createElement('div'),queue=document.createElement('div');
    entry.id='dl-entry';queue.id='dl-queue';
    for(const el of [toolbar,root.querySelector('.dl-private'),$('dl-batch'),$('dl-limit-row')])if(el)entry.append(el);
    queue.innerHTML=`<div id="dl-overview">
        <div class="dl-metrics">
            <div><span>Running</span><b id="dl-running"></b></div>
            <div><span>Waiting</span><b id="dl-waiting"></b></div>
            <div><span>Completed</span><b id="dl-complete"></b></div>
            <div><span>Speed</span><b id="dl-rate"></b></div>
        </div>
        <label class="dl-search">${icon('Search')}<input type="search" id="dl-query" autocomplete="off" placeholder="Filter by file, package or site" aria-label="Filter downloads"></label>
        <div id="dl-no-match" hidden>No matching files</div></div>`;
    queue.append($('dl-control'),$('dl-empty'),$('dl-pending'),$('dl-finished'));
    root.append(entry,queue);
    $('dl-query').oninput=updateManagerSummary;
    updateManagerSummary();
}
function setDownloadManager(wide){
    document.body.classList.toggle('downloads-wide',wide);
    $('back').disabled=!wide&&!state.back;
    if($('dl-expand')){
        $('dl-expand').innerHTML=icon(wide?'Minimize':'Expand');
        $('dl-expand').title=wide?'Show in sidebar':'Download manager (Ctrl+J)';
        $('dl-expand').setAttribute('aria-label',$('dl-expand').title);
        $('paneltitle').innerHTML=icon('Download')+(wide?'Download manager':'Downloads');
        if(wide)$('dl-batch').open=true;
        else $('dl-query').value='';
        $('content').scrollTop=0;
        updateManagerSummary();
    }
    layout();
}
function updateManagerSummary(){
    if(!$('dl-overview'))return;
    const counts=[0,0,0];let speed=0;
    const query=$('dl-query').value.trim().toLowerCase();
    const shown=new Set();
    for(const item of shownDownloads){
        if(['running','finalizing','review'].includes(item.status)){counts[0]++;if(item.status==='running')speed+=Math.max(0,item.speed||0)}
        else if(transferActive(item))counts[1]++;
        else if(item.status==='done')counts[2]++;
        if(!query||(item.name+' '+item.source+' '+(item.package||'')).toLowerCase().includes(query))shown.add(item.id);
    }
    $('dl-running').textContent=counts[0];$('dl-waiting').textContent=counts[1];
    $('dl-complete').textContent=counts[2];$('dl-rate').textContent=downloadSize(speed)+'/s';
    for(const row of $('dl-queue').querySelectorAll('article'))row.hidden=!shown.has(row.dataset.transfer);
    for(const group of $('dl-queue').querySelectorAll('.dl-group'))group.hidden=!group.querySelector('article:not([hidden])');
    $('dl-no-match').hidden=!query||shown.size>0||!shownDownloads.length;
}
function bindGrabber(){
    const box=$('dl-grabber'), field=$('dl-links');
    if(!box||!field)return;
    ++grabRequest;
    box.innerHTML=`<div class="grab-tools">
        <button type="button" id="grab-page" title="Find direct file links on this page" ${active.url?'':'disabled'}>${icon('Link')}Find on page</button>
        <button type="button" id="grab-import">${icon('FolderOpen')}Import list</button>
        <input type="file" accept=".txt,.urls,text/plain" hidden id="grab-file">
        </div><div id="grab-review"></div><div class="grab-note" id="grab-note" role="status"></div>`;
    const scan=$('grab-page'), file=$('grab-file'), note=$('grab-note');
    scan.onclick=()=>{
        const request=++grabRequest;
        scan.disabled=true;
        note.textContent='Finding links…';
        send('fileLinks',{id:active.id,index:request});
        setTimeout(()=>{
            if(request!==grabRequest||!scan.disabled||!box.isConnected)return;
            ++grabRequest;
            scan.disabled=false;note.textContent='Couldn’t read this page. Paste direct links below.';
        },5000);
    };
    $('grab-import').onclick=()=>file.click();
    file.onchange=async()=>{
        const list=file.files[0];file.value='';
        if(!list)return;
        const request=++grabRequest;
        scan.disabled=!active.url;
        if(list.size>524288){note.textContent='Choose a text file under 512 KB.';return}
        try{
            const text=await list.text();
            if(!box.isConnected||request!==grabRequest)return;
            reviewFileLinks(extractLinks(text),'No direct HTTP or HTTPS links found.');
        }catch{note.textContent='This file couldn’t be read.'}
    };
}
function reviewFileLinks(links,emptyMessage){
    const box=$('grab-review'),note=$('grab-note'),target=$('dl-links');
    if(!box||!target)return;
    box.replaceChildren();note.textContent='';
    const seen=new Set(),rows=[];
    for(const link of links||[]){
        if(typeof link!=='string'||link.length>4096||/[\x00-\x20\x7f]/.test(link))continue;
        try{
            const url=new URL(link);
            if(!/^https?:$/.test(url.protocol)||url.username||url.password)continue;
            url.hash='';
            if(seen.has(url.href))continue;
            seen.add(url.href);
            let name=url.pathname.split('/').pop()||url.hostname;
            try{name=decodeURIComponent(name)}catch{}
            rows.push({url:url.href,name,host:url.host});
            if(rows.length>=200)break;
        }catch{}
    }
    if(!rows.length){note.textContent=emptyMessage;return}
    box.innerHTML=`<div class="grab-head"><strong>${rows.length===200?'First 200':rows.length} file link${rows.length===1?'':'s'}</strong>
        <button type="button" id="grab-all">Select all</button><button type="button" class="btn" id="grab-exit" title="Close list">${icon('X')}</button></div>
        <input class="field" placeholder="Filter by file or site" aria-label="Filter file links" id="grab-filter">
        <div id="grab-files"></div><button type="button" id="grab-accept" disabled>Choose files</button>`;
    const list=$('grab-files'),filter=$('grab-filter'),accept=$('grab-accept'),all=$('grab-all');
    list.innerHTML=rows.map((r,i)=>`<label title="${esc(r.url)}"><input type="checkbox" value="${i}">
        <span><bdi class="ell">${esc(r.name)}</bdi><small class="ell" dir="ltr">${esc(r.host)}</small></span></label>`).join('');
    const checks=[...list.querySelectorAll('input')];
    const selected=()=>checks.filter(c=>c.checked);
    const visible=()=>checks.filter(c=>!c.parentNode.hidden);
    function refresh(){
        const count=selected().length,activeRows=visible();
        all.disabled=!activeRows.length;
        all.textContent=activeRows.length&&activeRows.every(c=>c.checked)||count>=50?'Deselect':activeRows.length>50?'Select first 50':'Select all';
        accept.disabled=!count||count>50;
        accept.textContent=count>50?'Choose up to 50 at a time':count?'Add '+count+' to list':'Choose files';
    }
    filter.oninput=()=>{
        const query=filter.value.trim().toLowerCase();
        checks.forEach((c,i)=>c.parentNode.hidden=!(rows[i].name+' '+rows[i].url).toLowerCase().includes(query));
        refresh();
    };
    list.onchange=refresh;
    all.onclick=()=>{
        const items=visible(),chosen=selected();
        if(chosen.length>=50)chosen.forEach(c=>c.checked=false);
        else if(items.every(c=>c.checked))items.forEach(c=>c.checked=false);
        else items.filter(c=>!c.checked).slice(0,50-chosen.length).forEach(c=>c.checked=true);
        refresh();
    };
    $('grab-exit').onclick=()=>{box.replaceChildren();note.textContent=''};
    accept.onclick=()=>{
        const combined=new Set(extractLinks(target.value));
        for(const c of selected())combined.add(rows[+c.value].url);
        const result=[...combined].join('\n');
        if(combined.size>50||result.length>Math.min(65536,target.maxLength>0?target.maxLength:65536)){
            note.textContent='The list is too long. Add fewer files at once.';return;
        }
        target.value=result;
        target.dispatchEvent(new Event('input',{bubbles:true}));
        box.replaceChildren();note.textContent='';
        target.focus();
    };
}
let linkReviewId=0;
function stopLinkReview(){
    const box=$('dl-results');
    if(!box||box.hidden)return;
    send('stopChecks',{index:linkReviewId++});
    box.hidden=true;
    box.replaceChildren();
    $('dl-links').hidden=false;
    $('dl-grabber').hidden=false;
    $('dl-check').textContent='Check links';
    $('dl-check').title='Ask each site for file information without browser cookies';
}
function selectedLinks(){
    return [...$('dl-results').querySelectorAll('input:checked')].map(c=>c.value);
}
function updateLinkSelection(){
    const box=$('dl-results'),inputs=[...box.querySelectorAll('input')];
    const count=inputs.filter(c=>c.checked).length;
    const checking=inputs.filter(c=>c.dataset.state==='checking').length;
    const known=inputs.filter(c=>c.checked&&+c.dataset.size>=0);
    const total=known.reduce((sum,c)=>sum+Number(c.dataset.size),0);
    const ready=inputs.filter(c=>c.dataset.state==='available').length;
    $('dl-review').textContent=(checking?checking+' checking · ':'')+ready+' available · '+count+' selected'+
        (known.length?' · '+downloadSize(total)+(known.length<count?'+':''):'');
    $('dl-enqueue').textContent=count?'Queue '+count+(count===1?' link':' links'):'Add to queue';
    $('dl-enqueue').disabled=!count||!!checking;
    $('dl-ready').disabled=!!checking||!ready;
    $('dl-choose').textContent=count===inputs.length?'Select none':'Select all';
}
function checkLinks(links){
    const box=$('dl-results');
    if(!box.hidden){stopLinkReview();reviewDownloadLinks();$('dl-links').focus();return}
    if($('dl-check').disabled)return;
    const index=++linkReviewId;
    $('dl-links').hidden=true;
    $('dl-grabber').hidden=true;
    $('dl-check').textContent='Edit links';
    $('dl-check').title='Stop checking and edit links';
    box.hidden=false;
    box.innerHTML=`<div class="grab-head"><button id="dl-ready">Available only</button><button id="dl-choose"></button></div>
        <div class="dl-checklist">${links.map(link=>{
            const url=new URL(link);
            let name=url.pathname.split('/').pop()||url.host;
            try{name=decodeURIComponent(name)}catch{}
            return `<label title="${esc(link)}"><input type="checkbox" value="${esc(link)}" data-state="checking" checked>
                <span><bdi class="ell">${esc(name)}</bdi><small class="ell" dir="ltr">${esc(url.host)}</small></span><em>Checking…</em></label>`;
        }).join('')}</div>`;
    box.onchange=updateLinkSelection;
    const inputs=[...box.querySelectorAll('input')];
    $('dl-ready').onclick=()=>{inputs.forEach(c=>c.checked=c.dataset.state==='available');updateLinkSelection()};
    $('dl-choose').onclick=()=>{
        const value=!inputs.every(c=>c.checked);
        inputs.forEach(c=>c.checked=value);updateLinkSelection();
    };
    updateLinkSelection();
    send('checkLinks',{index,id:active.id,links});
}
window.chrome.webview.addEventListener('message',({data:m})=>{
    if(m.kind==='linkResult'&&m.id===active.id&&m.index===linkReviewId){
        const c=$('dl-results')?.querySelectorAll('input')[m.pos];
        if(!c)return;
        const {state,size}=m.result;
        const labels={available:'Available',missing:'Missing',page:'Web page',skipped:'Skipped',unknown:'Unverified'};
        c.dataset.state=state;
        c.dataset.size=size;
        c.parentElement.querySelector('em').textContent=state==='available'&&size>=0?downloadSize(size):labels[state];
        if(state==='missing'||state==='page'||state==='skipped')c.checked=false;
        updateLinkSelection();
        return;
    }
    if(m.kind!=='fileLinks'||m.id!==active.id||m.index!==grabRequest||!$('grab-page'))return;
    $('grab-page').disabled=false;
    reviewFileLinks(m.links,m.links?'No direct file links on this page.':'Couldn’t read this page. Paste direct links below.');
});
