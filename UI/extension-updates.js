'use strict';

let checkingExtensions='',extensionNote='';
const extensionInterval=6*60*60*1000;

function refreshExtensionUpdates(){
    const button=$('extension-check');
    if(!button)return;
    const off=active.hidden||state.privateWindow||!state.extensionsReady;
    const busy=!!checkingExtensions;
    button.disabled=off||busy||!!storeBusy;
    button.textContent=busy?'Checking…':'Check now';
    document.querySelector('[data-pref=extensionUpdates]').disabled=off;
    const checked=Number(read('extensionLastCheck',0));
    const last=checked?'Last checked '+new Date(checked).toLocaleString():'';
    $('extension-update-status').textContent=off?'Open a regular tab with extension support.':
        busy?'Checking the Chrome Web Store…':extensionNote||last;
    for(const b of $('addons').querySelectorAll('[data-review]')){
        b.disabled=button.disabled;
        b.onclick=()=>checkExtensions('review',b.dataset.review);
    }
}

function bindExtensionUpdates(){
    $('extension-check').onclick=()=>checkExtensions('check');
    refreshExtensionUpdates();
}

function checkExtensions(field,value){
    if(checkingExtensions||!state.extensionsReady||active.hidden||state.privateWindow||!active.id||storeBusy)return;
    if(field==='auto'){
        if(!prefs.extensionUpdates||state.full||!extensionList.some(e=>e.enabled&&e.store))return;
        const age=Date.now()-Number(read('extensionLastCheck',0));
        if(age>=0&&age<extensionInterval)return;
        // Separate windows may receive the same startup timer.
        const recent=Date.now()-Number(read('extensionAttempt',0));
        if(recent>=0&&recent<5*60*1000)return;
        save('extensionAttempt',Date.now());
    }
    checkingExtensions=field;
    refreshExtensionUpdates();
    send('extensionUpdates',{field,value});
}

function extensionCheckResult(m){
    if(m.busy)return;
    checkingExtensions='';
    if(m.paused)extensionNote='Check paused. Try again in a regular tab.';
    else{
        const parts=[];
        if(m.updated)parts.push('Updated '+m.updated+'. Reload open pages to apply changes.');
        if(m.review)parts.push(m.review+' awaiting review.');
        if(m.failed)parts.push('Couldn’t check '+m.failed+'. Try again later.');
        if(!m.checkedCount&&!m.failed)parts.push('No enabled store extensions.');
        if(!m.failed&&m.checkedCount&&m.action!=='review')save('extensionLastCheck',Date.now());
        extensionNote=parts.join(' ')||(m.action==='review'?'No newer update is available.':'Up to date · '+new Date().toLocaleString());
        if(!active.hidden&&(m.updated||m.review)&&!state.full)toast(extensionNote);
    }
    if(m.checkedCount)save('extensionsChanged',Date.now());
    refreshExtensionUpdates();
}

function extensionUpdatePreference(){
    if(!prefs.extensionUpdates&&checkingExtensions==='auto')send('extensionUpdates',{field:'cancel'});
    if(prefs.extensionUpdates)setTimeout(()=>checkExtensions('auto'),500);
    refreshExtensionUpdates();
}

document.addEventListener('DOMContentLoaded',()=>{
    setTimeout(()=>checkExtensions('auto'),18000);
    setInterval(()=>checkExtensions('auto'),15*60*1000);
});
