'use strict';
Object.assign(panes,{
    commands:['Search','Command palette'],capture:['Image','Screenshot'],translate:['Globe','Translate'],
    toolbar:['Palette','Customize toolbar'],studio:['SlidersHorizontal','Page tools'],performance:['Gauge','Performance']
});
const extraAction=(field,more={})=>send('extras',{field,id:active.id,url:active.url,...more});
const actionRow=(glyph,title,key,hint='')=>item(glyph,title,'data-extra="'+key+'"',hint);
const toolbarItems=[
    ['extension-menu','Extensions','Extension'],['bookmarks','Bookmarks','Bookmark'],['downloads','Downloads','Download'],
    ['music','Music player','Music'],['audio','Audio boost','AudioLines'],['capture','Screenshot','Image'],
    ['commands','Command palette','Search'],['studio','Page tools','SlidersHorizontal']
];
const toolNodes=new Map();
for(const [id,label,glyph] of toolbarItems){
    let node=$(id)||document.querySelector('#toolbar > [data-pane="'+id+'"]');
    if(!node){
        node=document.createElement('button');
        node.className='btn';node.title=label;node.dataset.pane=id;node.setAttribute('aria-label',label);
        node.innerHTML=icon(glyph);
    }
    toolNodes.set(id,node);
}
function toolbarOrder(){
    const items=toolbarItems.map(row=>row[0]);
    const saved=Array.isArray(prefs.toolbar)?prefs.toolbar:[];
    return [...new Set([...saved.filter(id=>items.includes(id)),...items])];
}
function hiddenTools(){
    return new Set(Array.isArray(prefs.hiddenTools)?prefs.hiddenTools:['capture','commands','studio']);
}
function syncToolbar(){
    const hidden=hiddenTools(),anchor=$('split-view');
    for(const id of toolbarOrder()){
        const node=toolNodes.get(id);
        node.classList.toggle('tool-disabled',hidden.has(id));
        anchor.before(node);
    }
}
function drawToolbar(box){
    const order=toolbarOrder(),hidden=hiddenTools();
    box.innerHTML=`<p class="ex-note">Drag to reorder, or use the arrows. Music and extensions appear when available.</p>
        <div class="tool-order">${order.map((id,i)=>{
            const [,name,glyph]=toolbarItems.find(row=>row[0]===id);
            return `<div class="tool-row" data-tool="${id}" draggable="true">
                <label>${icon(glyph)}${name}<input type="checkbox" ${hidden.has(id)?'':'checked'}></label>
                <button class="btn" data-move="-1" aria-label="Move ${name} up" ${i===0?'disabled':''}>${icon('ChevronDown')}</button>
                <button class="btn" data-move="1" aria-label="Move ${name} down" ${i===order.length-1?'disabled':''}>${icon('ChevronDown')}</button></div>`;
        }).join('')}</div>
        <button class="secondary" id="tool-default">Restore default buttons</button>`;
    let moving=null;
    function move(id,i,step=0){
        if(!order.includes(id)||i<0||i>=order.length)return;
        order.splice(order.indexOf(id),1);
        order.splice(i,0,id);
        if(change('toolbar',order)){
            drawToolbar(box);
            if(step)box.querySelector('[data-tool="'+id+'"] [data-move="'+step+'"]')?.focus();
        }
    }
    for(const row of box.querySelectorAll('.tool-row')){
        const id=row.dataset.tool;
        row.ondragstart=e=>{moving=id;e.dataTransfer.setData('text/plain',id);e.dataTransfer.effectAllowed='move'};
        row.ondragover=e=>{if(moving){e.preventDefault();row.classList.add('drag-target')}};
        row.ondragleave=()=>row.classList.remove('drag-target');
        row.ondragend=()=>moving=null;
        row.ondrop=e=>{e.preventDefault();move(moving,order.indexOf(id))};
        for(const b of row.querySelectorAll('[data-move]'))b.onclick=()=>move(id,order.indexOf(id)+(+b.dataset.move),+b.dataset.move);
        row.querySelector('input').onchange=e=>{
            if(e.target.checked)hidden.delete(id);else hidden.add(id);
            if(!change('hiddenTools',[...hidden]))drawToolbar(box);
        };
    }
    $('tool-default').onclick=()=>{if(changePreferences({toolbar:[],hiddenTools:['capture','commands','studio']}))drawToolbar(box)};
}
function commandPalette(box){
    const actions=[
        ['New tab','Plus','!new','Ctrl+T'],['New private window','EyeOff','!privateWindow','Ctrl+Shift+N'],
        ['Search tabs','Search','tabsearch','Ctrl+Shift+A'],['Settings','Settings','settings','Ctrl+,'],
        ['Customize toolbar','Palette','toolbar'],['Live performance','Gauge','performance'],
        ['Task manager','Monitor','tasks','Shift+Esc'],['Gaming mode','Zap','game',prefs.gameMode?'On':'Off'],
        ['Bookmarks and reading list','Bookmark','bookmarks','Ctrl+B'],['Downloads','Download','downloads','Ctrl+J'],
        ['Memory saver','Moon','memory'],['Extensions','Extension','addons']
    ];
    if(!active.hidden)actions.push(['Workspaces and tab library','FolderOpen','library'],['History','History','history','Ctrl+H'],
        ['Profiles and website apps','AppWindow','profiles']);
    if(active.url)actions.unshift(['Screenshot','Image','capture','Ctrl+Shift+S'],['Reader view','BookOpen','!reader','Alt+R'],
        ['Cinema mode','Monitor','cinema'],['Translate','Globe','translate'],['Split view','Columns2','split'],
        ['Site information','Info','siteinfo'],['WebX Guard','ShieldCheck','guard'],['Audio boost and equalizer','AudioLines','audio'],
        ['Find in page','Search','!find','Ctrl+F'],['Print','Printer','!print','Ctrl+P'],['Copy clean link','Copy','clean']);
    for(const t of state.tabs.filter(t=>t.id!==active.id&&t.hidden===active.hidden))
        actions.push([t.title,'AppWindow','tab-'+t.id,'Switch tab']);
    box.innerHTML='<input id="command-query" class="field" type="search" aria-label="Find a command or tab" placeholder="Find a command or tab" autocomplete="off"><div id="command-list"></div>';
    const input=$('command-query'),list=$('command-list');
    function filter(){
        const words=input.value.toLowerCase().trim().split(/\s+/);
        const results=actions.filter(([name,,,hint])=>words.every(w=>(name+' '+(hint||'')).toLowerCase().includes(w)));
        list.innerHTML=results.map(([name,glyph,key,hint])=>actionRow(glyph,esc(name),key,hint||'')).join('')||'<p>No matching commands or tabs.</p>';
    }
    input.oninput=filter;
    box.onkeydown=e=>{
        if(pane!=='commands'||!['ArrowUp','ArrowDown','Enter'].includes(e.key))return;
        const buttons=[...list.querySelectorAll('button')];
        if(!buttons.length)return;
        const index=buttons.indexOf(document.activeElement);
        e.preventDefault();e.stopPropagation();
        if(e.key==='Enter')buttons[Math.max(0,index)].click();
        else if(index===0&&e.key==='ArrowUp')input.focus();
        else buttons[index<0?(e.key==='ArrowDown'?0:buttons.length-1):(index+(e.key==='ArrowDown'?1:-1)+buttons.length)%buttons.length].focus();
    };
    filter();input.focus();
}

let performanceTick;
function drawExtras(box){
    if(pane==='toolbar'){drawToolbar(box);return}
    if(pane==='commands'){commandPalette(box);return}
    if(pane==='performance'){
        box.innerHTML=`<div class="ex-stats">${[['cpu','CPU'],['memory','Private memory'],['gpu','GPU']].map(([id,label])=>
            `<div><span>${label}</span><strong id="ex-${id}">Measuring…</strong></div>`).join('')}</div>
            <p id="ex-usage" class="ex-note" role="status">Sampling browser processes…</p>
            ${toggle('Gaming mode','gameMode',!!prefs.gameMode)}
            <p class="ex-note">When WebX is in the background, idle tabs can sleep after five seconds. Media and downloads stay active.</p>
            ${item('Monitor','Task manager','data-pane="tasks"','Shift+Esc')}
            ${item('Moon','Memory saver','data-pane="memory"')}
            ${active.hidden?'':`<hr>${toggle('Local crash reports','diagnostics',!!prefs.diagnostics)}
            <p class="ex-note">Stores up to 50 times and failure types. Export includes the app version, runtime and graphics setting. Nothing is sent automatically.</p>
            ${actionRow('FileDown','Export diagnostics','report')+actionRow('Trash2','Delete reports','clearReports')}`}`;
        clearInterval(performanceTick);
        const sample=()=>{if(pane!=='performance'){clearInterval(performanceTick);return}extraAction('sample')};
        sample();performanceTick=setInterval(sample,2000);
        return;
    }
    if(!active.url||state.errorText){box.innerHTML=empty('Globe','Open a page','Choose a website tab to use these tools.');return}
    if(pane==='studio'){
        box.innerHTML=actionRow('Monitor','Toggle Cinema mode','cinema')+
            item('BookOpen','Reader view','data-cmd="reader"','Alt+R')+
            item('Image','Screenshot','data-pane="capture"','Ctrl+Shift+S')+
            item('Globe','Translate','data-pane="translate"')+
            item('AudioLines','Audio and playback','data-pane="audio"')+
            item('Info','Site information','data-pane="siteinfo"')+
            '<hr>'+item('Printer','Print','data-cmd="print"','Ctrl+P')+
            item('Share2','Save and share','data-pane="share"');
        return;
    }
    if(pane==='capture'){
        box.innerHTML=actionRow('Square','Visible area','visible')+actionRow('Expand','Select a region','region')+
            actionRow('FileText','Full page','entire')+'<p class="ex-note">Save this webpage as a PNG. Very tall pages may be scaled down. For a region, drag across the page or press Esc to cancel.</p>';
        return;
    }
    if(pane==='translate'){
        const languages={en:'English',ar:'Arabic',zh:'Chinese',nl:'Dutch',fr:'French',de:'German',hi:'Hindi',id:'Indonesian',it:'Italian',ja:'Japanese',ko:'Korean',pl:'Polish',pt:'Portuguese',ru:'Russian',es:'Spanish',sv:'Swedish',tr:'Turkish',uk:'Ukrainian',vi:'Vietnamese'};
        box.innerHTML=`<label class="ex-target">Translate into<select id="translation-lang" class="field">${Object.entries(languages).map(([code,name])=>`<option value="${code}">${name}</option>`).join('')}</select></label>
            <p class="ex-note">Choosing an option sends the selected text or page address to Google Translate in a new tab. Avoid sending private links or sensitive text.</p>
            ${actionRow('FileText','Translate selected text','text')}
            ${actionRow('Globe','Translate website','website')}`;
        const language=navigator.language.split('-')[0];
        if(languages[language])$('translation-lang').value=language;
    }
}
document.addEventListener('click',e=>{
    const key=e.target.closest('[data-extra]')?.dataset.extra;
    if(!key)return;
    if(panes[key]){show(key);return}
    if(key==='profiles'){navigateSettings('webx://settings');return}
    if(key==='report'||key==='clearReports'){extraAction(key);return}
    if(key==='game'){change('gameMode',!prefs.gameMode);show('');toast('Gaming mode '+(prefs.gameMode?'on':'off'));return}
    if(key==='clearOrigin'){
        const b=e.target.closest('button');
        if(!b.dataset.confirm){b.dataset.confirm='1';b.textContent='Clear data and sign out?';return}
        extraAction(key,{url:permissionOrigin()});b.disabled=true;return;
    }
    const value=$('translation-lang')?.value;
    show('');
    if(key.startsWith('!'))send(key.slice(1));
    else if(key.startsWith('tab-'))send('select',{id:+key.slice(4)});
    else if(key==='clean')send('copyClean',{value:active.url});
    else extraAction(key,{value});
});
function showConnection(root,origin){
    const el=document.createElement('div');
    el.className='ex-security';
    el.id='ex-site';
    el.textContent='Checking connection…';
    root.firstElementChild.after(el);
    extraAction('connection',{url:origin});
}
function syncExtras(next){
    const surface=$('surface');
    let error=$('webx-problem');
    if(!next.errorText){error?.remove()}
    else{
        if(!error){error=document.createElement('section');error.id='webx-problem';surface.append(error)}
        const key=active.id+' '+next.errorText;
        if(error.dataset.key!==key){
            error.dataset.key=key;
            error.innerHTML=`<div><img alt="" src="mark.png"><h1>${next.crashed?'This tab closed unexpectedly':'Page unavailable'}</h1>
                <b dir="ltr">${esc(next.host)}</b><p>${esc(next.errorText)}</p>
                <button class="primary" data-extra="retry">Try again</button>
                <button class="secondary" data-cmd="back">Go back</button></div>`;
        }
    }
    document.body.classList.toggle('tint-page',!!(prefs.siteTheme&&next.accent));
    if(next.accent)document.body.style.setProperty('--page-color',next.accent);
}
window.chrome.webview.addEventListener('message',({data:m})=>{
    if(m.kind==='performance'&&pane==='performance'){
        $('ex-cpu').textContent=m.cpu==null?'Measuring…':m.cpu.toFixed(1)+'%';
        $('ex-gpu').textContent=m.gpu==null?(m.initial?'Measuring…':'Unavailable'):m.gpu.toFixed(1)+'%';
        $('ex-memory').textContent=Math.round(m.bytes/1048576)+' MiB';
        $('ex-usage').textContent=m.processes+' processes · '+m.asleep+' of '+m.total+' tabs asleep. Includes shared browser processes. GPU shows the busiest available engine.';
    }
    if(m.kind==='connection'&&pane==='siteinfo'&&m.id===active.id&&m.origin===permissionOrigin()&&$('ex-site')){
        const https=m.origin.startsWith('https://');
        $('ex-site').innerHTML=`<details><summary>${https?'HTTPS connection':'Unencrypted HTTP'}</summary>
            ${m.issuer?`<p>Issued to ${esc(m.subject)}<br>Issued by ${esc(m.issuer)}<br>Expires ${esc(m.expiry)}</p>
            <small>SHA-256 fingerprint</small><code>${esc(m.fingerprint)}</code>`:https?'<p>Certificate details unavailable.</p>':''}
            </details><p>${m.cookies<0?'Cookie count unavailable':m.cookies+' cookies'} · ${m.usage<0?'Storage unavailable':(m.usage/1048576).toFixed(2)+' MiB stored'}</p>
            <button class="secondary" data-extra="clearOrigin">Clear site data</button>`;
    }
});
syncToolbar();
