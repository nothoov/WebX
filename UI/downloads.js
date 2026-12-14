'use strict';

// Only the current tab's privacy context is kept here. Never persist file
// names, paths, URLs or progress in browser storage.
let shownDownloads=[],downloadLimit=2,downloadChunks=1,downloadBandwidth=0;
function syncDownloads(){
    shownDownloads=[];
    speedHistory=[];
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
    return ['queued','waiting','running','paused','retry','finalizing','review'].includes(file.status);
}
function receiveDownloads({tab,privateTab,items,limit,chunkLimit,bandwidth}){
    if(tab!==active.id||!!active.hidden!==privateTab)return;
    shownDownloads=items;
    downloadLimit=limit||2;
    downloadChunks=chunkLimit||1;
    downloadBandwidth=bandwidth||0;
    sampleDownloadSpeed(items);
    downloadBadge(items.filter(transferActive).length);
    if(pane==='downloads')refreshDownloads();
}
// Use the public page address as the only persistent GoFile reference.
// Never carry pasted query parameters, anchors or credentials into a share.
const goFileId=/^(?:[a-z0-9]{6,8}|[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12})$/i;
function goFileShare(link){
    const match=/^(?:https?:\/\/)?(?:www\.)?gofile\.io\/d\/([^/?#]+)\/?(?:[?#].*)?$/i.exec(link);
    return match&&goFileId.test(match[1])?'https://gofile.io/d/'+match[1]:'';
}
function normalizeDownloadLink(line){
    if(/[\\\u0000-\u001f]/.test(line)||line.length>8192)return '';
    const share=goFileShare(line);
    if(share)return share;
    if(!/^https?:\/\//i.test(line))return '';
    try{
        const url=new URL(line);
        if(url.username||url.password||url.href.length>8192)return '';
        if(/^(?:www\.)?gofile\.io\.?$/i.test(url.hostname)&&/^\/d(?:\/|$)/i.test(url.pathname))
            return goFileShare(url.href);
        url.hash='';
        return url.href;
    }catch{return ''}
}
function extractLinks(text){
    const lines=[];
    for(const line of text.split(/\r?\n/).map(s=>s.trim()).filter(Boolean)){
        if(/^https?:\/\/\S+$/i.test(line))lines.push(line);
        else{
            const matches=line.match(/(?:https?:\/\/|(?<![\w.@/-])(?:www\.)?gofile\.io\/d\/)[^\s"'<>]+/gi);
            if(matches)for(const link of matches)lines.push(link.replace(/[.,;]+$/,''));
            else lines.push(line);
        }
    }
    return lines;
}
function reviewDownloadLinks(){
    const lines=extractLinks($('dl-links').value);
    const links=new Set();
    let duplicates=0,invalid=0,shares=0;
    for(const line of lines){
        const url=normalizeDownloadLink(line);
        if(!url)invalid++;
        else if(links.has(url))duplicates++;
        else{links.add(url);if(goFileShare(url))shares++}
    }
    const text=[...links].join('\n');
    const issues=[];
    if(duplicates)issues.push(duplicates+' duplicate'+(duplicates===1?'':'s'));
    if(invalid)issues.push(invalid+' invalid');
    const large=links.size>50||text.length>65536;
    if(large)issues.push('Use up to 50 links and 64 KB');
    if(shares)issues.unshift(shares+' GoFile share'+(shares===1?'':'s'));
    $('dl-review').textContent=lines.length?[links.size+' valid',...issues].join(' · '):'Up to 50 links at a time.';
    $('dl-check-note').textContent=shares?'WebX visits GoFile as a guest without your profile cookies.':'Checks contact each site without cookies.';
    $('dl-check').disabled=large||!links.size;
    $('dl-enqueue').disabled=large||!links.size;
    $('dl-enqueue').textContent=shares?'Find files':links.size?'Queue '+links.size+(links.size===1?' link':' links'):'Add to queue';
    return text;
}
let batchRequest=0;
function linksQueued(message){
    // Keep the draft if a folder prompt was canceled or the queue is full.
    if(message.id!==active.id||message.index!==batchRequest||!$('dl-enqueue'))return;
    stopLinkReview();
    $('dl-package').value='';
    $('dl-batch').open=false;
    $('dl-links').value='';
    reviewDownloadLinks();
}
function bindBatchDownloads(){
    ++batchRequest;
    window.bindGrabber?.();
    $('dl-links').addEventListener('input',()=>{++batchRequest;stopLinkReview();reviewDownloadLinks()});
    $('dl-check').onclick=()=>checkLinks();
    reviewDownloadLinks();
    $('dl-enqueue').onclick=()=>{
        if($('dl-enqueue').disabled)return;
        const draft=$('dl-results').hidden;
        const value=draft?reviewDownloadLinks():selectedLinks().join('\n');
        if(!value||$('dl-enqueue').disabled||value.length>65536)return;
        if(draft&&value.split('\n').some(goFileShare)){checkLinks();return}
        send('download',{id:active.id,index:++batchRequest,field:'enqueue',value,package:$('dl-package').value.trim()});
    };
    $('dl-limit-row').onclick=e=>{
        const step=e.target.closest('[data-step]');
        if(!step)return;
        const field=step.closest('[data-option]').dataset.option;
        const value=Number($('dl-'+field).value)+Number(step.dataset.step);
        send('download',{id:active.id,field,value:String(value)});
    };
    $('dl-bandwidth').onchange=e=>send('download',{id:active.id,field:'bandwidth',value:e.target.value});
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
function connectionOption(field,label){
    return `<div data-option="${field}"><span>${label}</span><div class="dl-step">
        <button data-step="-1" aria-label="Decrease ${label}">${icon('Minus')}</button>
        <output id="dl-${field}" aria-label="${label}"></output>
        <button data-step="1" aria-label="Increase ${label}">${icon('Plus')}</button>
    </div></div>`;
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
            <textarea id="dl-links" rows="3" spellcheck="false" autocomplete="off" maxlength="65536" aria-label="Download links and GoFile shares" placeholder="Paste file links or GoFile shares"></textarea>
            <div id="dl-review" role="status"></div>
            <div id="dl-results" hidden></div>
            <input class="field" type="text" id="dl-package" placeholder="Package name · group by site if blank" aria-label="Package name" maxlength="80" autocomplete="off">
            <div class="dl-add">
                <button id="dl-check" title="Ask each site for file information without browser cookies" disabled>Check links</button>
                <button id="dl-enqueue" class="primary" disabled>Add to queue</button>
            </div>
            <p><span id="dl-check-note"></span> ${active.hidden?'Private links stay in this window.':'Unfinished links are saved on this PC.'} Downloads wait for Start.</p>
        </details>
        <details id="dl-limit-row">
            <summary>${icon('SlidersHorizontal')}Connection settings${icon('ChevronDown')}</summary>
            ${connectionOption('limit','Files at once')}
            ${connectionOption('chunks','Chunks per file')}
            <label data-option="bandwidth">Speed limit
                <select id="dl-bandwidth" aria-describedby="dl-cap-note">
                    <option value="0">Unlimited</option>
                    ${[128,256,512,1024,2048,5120,10240,20480,51200,102400].map(kb=>
                        `<option value="${kb}">${kb<1024?kb+' KB':kb/1024+' MB'}/s</option>`).join('')}
                </select>
            </label>
            <p id="dl-cap-note">Only queued direct links share this limit. It excludes GoFile and website downloads.</p>
            <p>New downloads use multiple chunks when the site supports them.</p>
        </details>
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
        const action=e.target.closest('[data-share-action]');
        if(action){
            const url=goFileShare(action.dataset.url);
            if(!url)return;
            if(action.dataset.shareAction==='open')send('newlink',{url});
            else reviewShare(url);
            return;
        }
        const pack=e.target.closest('[data-package-action]');
        if(pack){
            send('download',{id:active.id,field:pack.dataset.packageAction,value:pack.closest('.dl-group').dataset.group});
            return;
        }
        const btn=e.target.closest('[data-download]');
        if(btn)send('download',{id:active.id,field:btn.dataset.download,value:btn.closest('[data-transfer]').dataset.transfer});
    };
    refreshDownloads();
    send('download',{field:'list'});
}
function reviewShare(url){
    $('dl-batch').open=true;
    const field=$('dl-links'),draft=field.value.trim();
    const links=extractLinks(draft).map(normalizeDownloadLink);
    if(draft&&!links.includes(url)&&draft.length+url.length+1>field.maxLength){
        toast('Finish the current list before adding this share.');
        return;
    }
    if(!links.includes(url))field.value=draft?draft+'\n'+url:url;
    field.dispatchEvent(new Event('input',{bubbles:true}));
    if(!draft||links.every(link=>link===url))checkLinks();
    else toast('Choose Find files to check the updated list.');
    $('dl-batch').scrollIntoView({block:'start'});
}
function downloadSuffix(name){
    return name.match(/(?:\.part\d{1,6})?\.[a-z0-9]{1,12}$/i)?.[0]||'';
}
function updateDownloadRow(row,file){
    const {status,name,source,bytes,total,speed,detail}=file;
    const running=status==='running', pending=transferActive(file);
    const button=(action,label,symbol)=>`<button data-download="${action}" title="${label}" aria-label="${label}">${symbol||label}</button>`;
    const share=file.share&&goFileShare(file.shareUrl||'');
    const resolve=share&&file.resolve;
    const finishing=status==='finalizing'||status==='review';
    const progress=running||pending&&!finishing&&total>0;
    if(row.dataset.status!==status||row.dataset.share!==(share||'')||row.dataset.resolve!==String(!!resolve)||
            row.dataset.progress!==String(progress)){
        row.dataset.progress=String(progress);
        row.dataset.status=status;
        row.dataset.share=share||'';
        row.dataset.resolve=String(!!resolve);
        const primary=resolve||file.media||status==='finalizing'?'':status==='review'?button('review','Open browser downloads','Review'):
            running||status==='waiting'?button('pause','Pause'):pending?button('resume',status==='retry'?'Retry':status==='queued'?'Start':'Resume'):
            file.playlist&&file.saved?button('reveal','Open playlist folder',icon('FolderOpen')):
            status==='done'?button('reveal','Show in folder',icon('FolderOpen')):'';
        const secondary=pending?button('cancel','Cancel download',icon('X')):button('remove','Remove from list',icon('X'));
        const glyph=running?'FileDown':status==='done'?'CircleCheck':status==='failed'||status==='retry'?'CircleAlert':'FileText';
        row.innerHTML=`<div class="dl-main"><span>${icon(glyph)}</span>
            <div class="dl-label"><b dir="ltr"><bdi></bdi><span></span></b><small dir="ltr"></small></div>
            <div class="dl-actions">${primary}${secondary}</div></div>
            ${progress?'<progress max="100" aria-label="Download progress"></progress>':''}
            <div class="dl-info"></div>
            ${share?`<div class="dl-share-actions">
                ${resolve?`<button data-share-action="review" data-url="${esc(share)}">Review files</button>`:''}
                <button data-share-action="open" data-url="${esc(share)}">Open page</button>
            </div>`:''}`;
    }
    const label=row.querySelector('b'),origin=row.querySelector('small');
    // Truncate long names in the middle so their extension remains visible.
    const safeName=name.replace(/[\u202A-\u202E\u2066-\u2069]/g,'');
    if(label.title!==safeName){
        const suffix=downloadSuffix(safeName);
        label.firstElementChild.textContent=safeName.slice(0,safeName.length-suffix.length);
        label.lastElementChild.textContent=suffix;
        label.title=safeName;
    }
    if(origin.textContent!==source)origin.textContent=source;
    const metrics=[];
    if(file.playlist)metrics.push(status==='done'?'Completed · '+detail:detail);
    else if(file.media)metrics.push(detail);
    else if(resolve)metrics.push(detail||'Choose files from this GoFile share');
    else if(status==='queued'||status==='waiting')metrics.push(status==='queued'?'Queued':'Waiting for a slot');
    else if(finishing)metrics.push(status==='review'?'Waiting for browser confirmation':'Finishing…',downloadSize(bytes)+' received');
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
            if(file.chunks>1)metrics.push(file.chunks+' chunks');
            if(speed>0){
                metrics.push(downloadSize(speed)+'/s');
                if(total>bytes)metrics.push(remainingTime((total-bytes)/speed));
            }else metrics.push(bytes?'Waiting for data':'Starting…');
        }else metrics.unshift(status==='paused'?'Paused':detail);
    }else if(status==='done')metrics.push('Completed',downloadSize(bytes));
    else metrics.push(status==='canceled'?'Canceled':detail);
    if((status==='queued'||status==='waiting')&&bytes>0){
        metrics.push(downloadSize(bytes)+' saved');
        if(total>0)row.querySelector('progress').value=Math.min(100,bytes/total*100);
    }
    row.querySelector('.dl-info').textContent=metrics.join(' · ');
}
function refreshDownloads(){
    if(!$('downloads-view'))return;
    const pending=shownDownloads.filter(transferActive),finished=shownDownloads.filter(f=>!transferActive(f));
    const running=pending.filter(f=>f.status==='running').length;
    $('dl-control').hidden=!pending.length||pending.length===1&&['review','finalizing'].includes(pending[0].status);
    if($('dl-control').hidden)$('dl-confirm').hidden=true;
    for(const [field,value,max] of [['limit',downloadLimit,10],['chunks',downloadChunks,8]]){
        const el=$('dl-'+field);
        if(el.value!==String(value))el.value=value;
        el.previousElementSibling.disabled=value<=1;
        el.nextElementSibling.disabled=value>=max;
    }
    const cap=$('dl-bandwidth');
    if(cap.value!==String(downloadBandwidth))cap.value=downloadBandwidth;
    $('dl-status').textContent=['Queue',running&&running+' active',pending.length>running&&(pending.length-running)+' pending'].filter(Boolean).join(' · ');
    $('dl-start').disabled=!pending.some(f=>!f.resolve&&['queued','paused','retry'].includes(f.status));
    $('dl-start').textContent=pending.some(f=>!f.resolve&&f.status==='queued')?'Start all':'Resume all';
    $('dl-pause').disabled=!pending.some(f=>!f.media&&['running','waiting'].includes(f.status));
    $('dl-empty').hidden=!!shownDownloads.length;
    for(const [id,files] of [['dl-pending',pending],['dl-finished',finished]]){
        const section=$(id),list=section.lastElementChild;
        section.hidden=!files.length;
        const groups=new Map(), existing=new Map([...list.children].map(el=>[el.dataset.group,el]));
        for(const file of files){
            const name=file.package||'';
            if(!groups.has(name))groups.set(name,[]);
            groups.get(name).push(file);
        }
        let position=0;
        groups.forEach((items,name)=>{
            let group=existing.get(name);
            if(!group){
                group=document.createElement('div');
                group.dataset.group=name;
                group.className=name?'dl-group':'dl-single';
                if(name){
                    group.innerHTML=`<div class="dl-group-head">
                        <button class="dl-toggle" aria-expanded="true">${icon('ChevronDown')}<bdi></bdi><small></small></button>
                        ${id==='dl-pending'?'<button data-package-action="startPackage">Start</button><button data-package-action="pausePackage">Pause</button>':''}
                    </div>`;
                    const toggle=group.querySelector('.dl-toggle');
                    toggle.querySelector('bdi').textContent=name;
                    toggle.title=name;
                    toggle.onclick=()=>{group.lastElementChild.hidden=!group.lastElementChild.hidden;toggle.setAttribute('aria-expanded',String(!group.lastElementChild.hidden))};
                }
                group.append(document.createElement('div'));
            }
            if(name){
                group.querySelector('small').textContent=items.length+(items.length===1?' file':' files');
                if(id==='dl-pending'){
                    group.querySelector('[data-package-action=startPackage]').hidden=!items.some(f=>!f.resolve&&['queued','paused','retry'].includes(f.status));
                    group.querySelector('[data-package-action=pausePackage]').hidden=!items.some(f=>['running','waiting'].includes(f.status));
                }
            }
            if(list.children[position]!==group)list.insertBefore(group,list.children[position]||null);
            position++;
            existing.delete(name);
            // Keep focus and collapsed packages stable as progress ticks.
            const body=group.lastElementChild;
            const rows=new Map([...body.children].map(row=>[row.dataset.transfer,row]));
            items.forEach((file,index)=>{
                const row=rows.get(file.id)||document.createElement('article');
                row.dataset.transfer=file.id;
                updateDownloadRow(row,file);
                if(body.children[index]!==row)body.insertBefore(row,body.children[index]||null);
                rows.delete(file.id);
            });
            rows.forEach(row=>row.remove());
        });
        existing.forEach(group=>group.remove());
    }
}
