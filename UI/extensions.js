'use strict';

let extensionList=[], toolbarLoaded=false, storeBusy='';
const storeHome='https://chromewebstore.google.com/category/extensions';
function openExtensionStore(){go(storeHome,true)}

function extensionIcon(e){
    if(e.icon&&/^[a-zA-Z0-9+/]+=*$/.test(e.icon))
        return `<img class="extension-icon" width="19" height="19" src="data:image/png;base64,${e.icon}" alt="">`;
    return `<span class="extension-icon" aria-hidden="true">${esc(Array.from(e.name||'?')[0])}</span>`;
}

function isPinned(e){
    const hidden=read('unpinnedExtensions',[]);
    return !Array.isArray(hidden)||!hidden.includes(e.id);
}

function pinControl(e){
    const pin=isPinned(e);
    return `<button class="btn extension-pin" data-pin-extension="${esc(e.id)}" aria-pressed="${pin}"
        title="${pin?'Unpin from toolbar':'Pin to toolbar'}" aria-label="Pin ${esc(e.name)} to toolbar">${icon('Pin')}</button>`;
}

function bindPinControls(root){
    for(const button of root.querySelectorAll('[data-pin-extension]')){
        button.onclick=()=>{
            const id=button.dataset.pinExtension;
            const hidden=read('unpinnedExtensions',[]);
            const unpinned=new Set(Array.isArray(hidden)?hidden:[]);
            if(unpinned.has(id))unpinned.delete(id);else unpinned.add(id);
            if(!save('unpinnedExtensions',[...unpinned]))return;
            refreshExtensionPins();
            root.querySelector('[data-pin-extension="'+id+'"]')?.focus({preventScroll:true});
        };
    }
}

function refreshExtensionPins(){
    if(active.hidden||!state.extensionsReady)return;
    drawPinnedExtensions();
    if(pane==='addons')drawExtensionMenu();
    if($('addons')){
        for(const button of $('addons').querySelectorAll('[data-pin-extension]')){
            const pin=isPinned({id:button.dataset.pinExtension});
            button.setAttribute('aria-pressed',pin);
            button.title=pin?'Unpin from toolbar':'Pin to toolbar';
        }
    }
}

function launchExtension(e,button){
    const field=e.popup?'popup':e.action?'click':e.options?'options':'';
    if(!field){navigateSettings('webx://settings/extensions');return}
    const {right,bottom}=button.getBoundingClientRect();
    if(pane==='addons')show('');
    send('extensions',{field,value:e.id,id:active.id,x:Math.round(right*devicePixelRatio),y:Math.round((bottom+6)*devicePixelRatio)});
}

function drawPinnedExtensions(){
    const bar=$('pinned-addons');
    const pins=extensionList.filter(e=>e.enabled&&isPinned(e)).slice(0,6);
    bar.hidden=active.hidden||!pins.length;
    bar.replaceChildren();
    for(const e of pins){
        const b=document.createElement('button');
        b.className='btn';
        b.title=e.name+(e.popup?'':e.action?' · Run on this tab':e.options?' · Options':' · Manage extension');
        b.setAttribute('aria-label',b.title);
        b.innerHTML=extensionIcon(e);
        b.onclick=()=>launchExtension(e,b);
        bar.append(b);
    }
}

function drawExtensionMenu(){
    const box=$('content');
    const list=extensionList.filter(e=>e.enabled);
    box.innerHTML=(list.length?list.map(e=>`<div class="extension-row">
            <button class="item" data-extension-id="${esc(e.id)}">${extensionIcon(e)}<span dir="auto">${esc(e.name)}</span>
            ${!e.popup?'<small>'+(e.action?'Run':e.options?'Options':'Manage')+'</small>':''}</button>${pinControl(e)}</div>`).join(''):
            '<p>No enabled extensions. Visit the store to add one.</p>')+
        '<hr>'+item('ExternalLink','Chrome Web Store','id="open-store"')+
        item('Settings','Manage extensions','id="manage-addons"',list.some(e=>e.reviewVersion)?'Review updates':'');
    for(const b of box.querySelectorAll('[data-extension-id]')){
        b.onclick=()=>launchExtension(list.find(e=>e.id===b.dataset.extensionId),$('extension-menu'));
    }
    bindPinControls(box);
    $('open-store').onclick=openExtensionStore;
    $('manage-addons').onclick=()=>navigateSettings('webx://settings/extensions');
}

function storeProgress(id){
    storeBusy=id;
    updateStoreButton();
    refreshExtensionUpdates();
}
function updateStoreButton(){
    const b=$('store-install');
    b.hidden=active.hidden||!state.storeId;
    if(b.hidden)return;
    const installed=extensionList.find(e=>e.id===state.storeId);
    b.textContent=storeBusy?'Cancel download':installed?'Reinstall':'Add to WebX';
    b.title=storeBusy?'Cancel the extension download':installed?'Get the latest store version and review permissions':'Review extension permissions before installing';
    b.onclick=()=>send('extensions',{id:active.id,field:storeBusy?'cancelStore':'store',value:state.storeId});
}

function syncExtensionBar(changed){
    $('extension-menu').hidden=active.hidden;
    updateStoreButton();
    if(!changed)return;
    if(active.hidden){$('pinned-addons').hidden=true;return}
    drawPinnedExtensions();
    if(!toolbarLoaded){toolbarLoaded=true;send('extensions',{field:'toolbar'})}
}

function updateExtensionList(items,action){
    if(active.hidden)return;
    extensionList=items;
    const menu=$('extension-menu'),review=items.filter(e=>e.enabled&&e.reviewVersion).length;
    menu.title=review?'Extensions · '+review+(review===1?' update':' updates')+' awaiting review':'Extensions';
    menu.setAttribute('aria-label',menu.title);
    menu.setAttribute('data-reviews',review>9?'9+':String(review));
    menu.classList?.toggle('review-pending',review>0);
    drawPinnedExtensions();
    updateStoreButton();
    if(pane==='addons')drawExtensionMenu();
    if(['zip','add','remove','disable','enable','store'].includes(action))
        save('extensionsChanged',Date.now());
}

window.addEventListener('storage',e=>{
    if(e.key==='unpinnedExtensions')refreshExtensionPins();
    if(e.key==='extensionsChanged'){
        if(active.hidden)toolbarLoaded=false;
        else send('extensions',{field:'list'});
    }
});
