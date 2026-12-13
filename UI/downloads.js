'use strict';

// Only the current tab's privacy context is kept here. Never persist file
// names, paths, URLs or progress in browser storage.
let shownDownloads=[],downloadLimit=2;
function syncDownloads(){
    shownDownloads=[];
    downloadBadge(0);
    send('download',{field:'list'});
}
function downloadBadge(count){
    const button=document.querySelector('#toolbar [data-pane="downloads"],#toolbar [data-cmd="downloads"]');
    if(!button)return;
    if(count)button.dataset.transfers=count>9?'9+':String(count);
    else delete button.dataset.transfers;
    button.title=count?`Downloads · ${count} unfinished (Ctrl+J)`:'Downloads (Ctrl+J)';
    button.setAttribute('aria-label',button.title);
}
function transferActive(file){
    return ['queued','waiting','running','paused','retry'].includes(file.status);
}
function receiveDownloads({tab,privateTab,items,limit}){
    if(tab!==active.id||!!active.hidden!==privateTab)return;
    shownDownloads=items;
    downloadLimit=limit||2;
    downloadBadge(items.filter(transferActive).length);
    if(pane==='downloads')refreshDownloads();
}
function reviewDownloadLinks(){
    const lines=$('dl-links').value.split(/\r?\n/).map(v=>v.trim()).filter(Boolean);
    const links=new Set();
    let duplicates=0,invalid=0;
    for(const line of lines){
        try{
            if(!/^https?:\/\//i.test(line)||/[\\\u0000-\u001F]/.test(line))throw Error();
            const url=new URL(line);
            if(url.username||url.password||url.href.length>8192)throw Error();
            url.hash='';
            if(links.has(url.href))duplicates++;
            else links.add(url.href);
        }catch{invalid++}
    }
    const text=[...links].join('\n');
    const issues=[];
    if(duplicates)issues.push(duplicates+' duplicate'+(duplicates===1?'':'s'));
    if(invalid)issues.push(invalid+' invalid');
    const large=links.size>50||text.length>65536;
    if(large)issues.push('Use up to 50 links and 64 KB');
    $('dl-review').textContent=lines.length?[links.size+' valid',...issues].join(' · '):'One direct HTTP or HTTPS file link per line.';
    $('dl-enqueue').disabled=large||!links.size;
    $('dl-enqueue').textContent=links.size?'Queue '+links.size+(links.size===1?' link':' links'):'Add to queue';
    return text;
}
function bindBatchDownloads(){
    window.bindGrabber?.();
    $('dl-links').addEventListener('input',reviewDownloadLinks);
    reviewDownloadLinks();
    $('dl-enqueue').onclick=()=>{
        const value=reviewDownloadLinks();
        if($('dl-enqueue').disabled)return;
        send('download',{field:'enqueue',value});
        $('dl-batch').open=false;
        $('dl-links').value='';
        reviewDownloadLinks();
    };
    $('dl-limit').onchange=e=>send('download',{field:'limit',value:e.target.value});
    $('dl-start').onclick=()=>send('download',{field:'startAll'});
    $('dl-pause').onclick=()=>send('download',{field:'pauseAll'});
    $('dl-cancel').onclick=()=>$('dl-confirm').hidden=false;
    $('dl-keep').onclick=()=>$('dl-confirm').hidden=true;
    $('dl-stop').onclick=()=>{send('download',{field:'cancelAll'});$('dl-confirm').hidden=true};
}
function downloadSize(bytes){
    const labels=['B','KB','MB','GB','TB'];
    let n=0;
    while (bytes>=1024 && n<labels.length-1){n++;bytes/=1024}
    return bytes.toFixed(n && bytes<100?1:0)+' '+labels[n];
}
function remainingTime(seconds){
    if(seconds<1)return 'Under 1s left';
    if(seconds<60)return Math.ceil(seconds)+'s left';
    if(seconds<3600)return Math.ceil(seconds/60)+'m left';
    if(seconds>=86400)return Math.ceil(seconds/86400)+'d left';
    return Math.floor(seconds/3600)+'h '+Math.floor(seconds%3600/60)+'m left';
}
function drawDownloads(box){
    box.innerHTML=`<div id="downloads-view">
        <div class="dl-toolbar">
            <button data-cmd="folder">${icon('FolderOpen')}Open folder</button>
            <button id="dl-settings" title="Download settings" aria-label="Download settings">${icon('Settings2')}</button>
        </div>
        ${active.hidden?'<p class="dl-private">Closing the last private tab stops queued transfers and clears this private list. Saved files stay on disk.</p>':''}
        <details id="dl-batch"><summary>${icon('Plus')}Add links${icon('ChevronDown')}</summary>
            <div id="dl-grabber"></div>
            <textarea id="dl-links" rows="4" spellcheck="false" autocomplete="off" maxlength="65536" aria-label="Direct download links" placeholder="Paste direct file links here"></textarea>
            <div id="dl-review" role="status"></div>
            <button id="dl-enqueue" class="primary" disabled>Add to queue</button>
            <p>Only start links you trust. Queued links wait for Start and use no browser cookies.</p>
        </details>
        <div id="dl-limit-row"><label for="dl-limit">Simultaneous links</label>
            <select id="dl-limit">${[1,2,3,4,5].map(n=>`<option>${n}</option>`).join('')}</select></div>
        <div id="dl-control" hidden>
            <div class="dl-bulk"><button id="dl-start">Start all</button><button id="dl-pause">Pause all</button><button id="dl-cancel">Cancel all</button></div>
            <div id="dl-confirm" hidden>Cancel all unfinished downloads?<div class="dl-bulk"><button id="dl-keep">Keep</button><button id="dl-stop">Cancel downloads</button></div></div>
        </div>
        <div id="dl-empty" hidden>${empty('Download','No downloads yet','Downloads in this window will appear here.')}</div>
        <section id="dl-pending" hidden><h3 id="dl-status">Queue</h3><div></div></section>
        <section id="dl-finished" hidden><div class="dl-section-heading"><h3>Finished</h3>
            <button id="dl-clear" title="Remove finished entries from the list. Saved files stay on disk.">Clear finished</button></div><div></div></section>
    </div>`;
    $('dl-clear').onclick=()=>send('download',{field:'clear'});
    bindBatchDownloads();
    $('dl-settings').onclick=()=>navigateSettings('webx://settings/downloads');
    $('downloads-view').onclick=e=>{
        const btn=e.target.closest('[data-download]');
        if(btn)send('download',{field:btn.dataset.download,value:btn.closest('[data-transfer]').dataset.transfer});
    };
    refreshDownloads();
    send('download',{field:'list'});
}
function updateDownloadRow(row,file){
    const {status,name,source,bytes,total,speed,detail}=file;
    const running=status==='running', pending=transferActive(file);
    const button=(action,label,symbol)=>`<button data-download="${action}" title="${label}" aria-label="${label}">${symbol||label}</button>`;
    if(row.dataset.status!==status){
        row.dataset.status=status;
        const primary=running||status==='waiting'?button('pause','Pause'):pending?button('resume',status==='retry'?'Retry':status==='queued'?'Start':'Resume'):
            status==='done'?button('reveal','Show in folder',icon('FolderOpen')):'';
        const secondary=pending?button('cancel','Cancel download',icon('X')):button('remove','Remove from list',icon('X'));
        const glyph=running?'FileDown':status==='done'?'CircleCheck':status==='failed'||status==='retry'?'CircleAlert':'FileText';
        row.innerHTML=`<div class="dl-main"><span>${icon(glyph)}</span>
            <div class="dl-label"><b dir="ltr"><bdi></bdi><span></span></b><small dir="ltr"></small></div>
            <div class="dl-actions">${primary}${secondary}</div></div>
            ${running||pending&&total>0?'<progress max="100" aria-label="Download progress"></progress>':''}
            <div class="dl-info"></div>`;
    }
    const label=row.querySelector('b'),origin=row.querySelector('small');
    // Truncate long names in the middle so their extension remains visible.
    const safeName=name.replace(/[\u202A-\u202E\u2066-\u2069]/g,'');
    if(label.title!==safeName){
        const suffix=safeName.match(/\.[A-Za-z0-9]{1,12}$/)?.[0]||'';
        label.firstElementChild.textContent=safeName.slice(0,safeName.length-suffix.length);
        label.lastElementChild.textContent=suffix;
        label.title=safeName;
    }
    if(origin.textContent!==source)origin.textContent=source;
    const metrics=[];
    if(status==='queued'||status==='waiting')metrics.push(status==='queued'?'Queued':'Waiting for a slot');
    else if(pending){
        const bar=row.querySelector('progress');
        if(total>0&&bar){
            bar.value=Math.min(100,bytes/total*100);
            metrics.push(Math.floor(bar.value)+'%',downloadSize(bytes)+' of '+downloadSize(total));
        }else{
            bar?.removeAttribute('value');
            metrics.push(downloadSize(bytes));
        }
        if(running){
            if(speed>0){
                metrics.push(downloadSize(speed)+'/s');
                if(total>bytes)metrics.push(remainingTime((total-bytes)/speed));
            }else metrics.push(bytes?'Waiting for data':'Starting…');
        }else metrics.unshift(status==='paused'?'Paused':detail);
    }else if(status==='done')metrics.push('Completed',downloadSize(bytes));
    else metrics.push(status==='canceled'?'Canceled':detail);
    row.querySelector('.dl-info').textContent=metrics.join(' · ');
}
function refreshDownloads(){
    if(!$('downloads-view'))return;
    const pending=shownDownloads.filter(transferActive),finished=shownDownloads.filter(f=>!transferActive(f));
    const running=pending.filter(f=>f.status==='running').length;
    $('dl-control').hidden=!pending.length;
    if(!pending.length)$('dl-confirm').hidden=true;
    $('dl-limit').value=String(downloadLimit);
    $('dl-status').textContent='Queue · '+running+' active · '+(pending.length-running)+' pending';
    $('dl-start').disabled=!pending.some(f=>['queued','paused','retry'].includes(f.status));
    $('dl-start').textContent=pending.some(f=>f.status==='queued')?'Start all':'Resume all';
    $('dl-pause').disabled=!pending.some(f=>['running','waiting'].includes(f.status));
    $('dl-empty').hidden=!!shownDownloads.length;
    for(const [id,files] of [['dl-pending',pending],['dl-finished',finished]]){
        const section=$(id),list=section.lastElementChild;
        section.hidden=!files.length;
        // Keep focus on the original action while only byte counts change.
        const rows=new Map([...list.children].map(row=>[row.dataset.transfer,row]));
        files.forEach((file,index)=>{
            const row=rows.get(file.id)||document.createElement('article');
            row.dataset.transfer=file.id;
            updateDownloadRow(row,file);
            if(list.children[index]!==row)list.insertBefore(row,list.children[index]||null);
            rows.delete(file.id);
        });
        rows.forEach(row=>row.remove());
    }
}
