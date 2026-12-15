'use strict';
let updateState='idle', updateVersion='';
function updateMarkup(){
    return settingRow('Browser updates','<span id="release-state" role="status"></span>',
        '<button class="wx-action" id="release-check">Check for updates</button>')+
        settingRow('Install updates on exit','During automatic checks, download and verify new versions. Exit this window last to install. WebX won’t restart or close your tabs for you.',
        '<button id="release-on-exit" class="switch" role="switch" aria-checked="false" aria-label="Install updates on exit" disabled></button>');
}
let exitConsent=false,exitConsentKnown=false;
function refreshUpdates(){
    const offered=updateState==='available';
    const installing=updateState==='downloading';
    const done=updateState==='installed';
    const preparing=updateState==='preparing',staged=updateState==='staged';
    const busy=installing || preparing || updateState==='checking';
    const label=offered?'WebX '+updateVersion+' is available. Install now and reopen when you’re ready.':
        installing?'Downloading and checking the Windows package…':
        preparing?'Verifying WebX '+updateVersion+' for installation on exit…':
        staged?'WebX '+updateVersion+' is ready. Close other WebX windows first, then exit this window to install.':
        done?'WebX '+updateVersion+' installed. Exit WebX from each window or tray icon and reopen to finish.':
        updateState==='checking'?'Looking for a newer release…':
        updateState==='current'?'No newer release is available.':
        updateState==='error'?'Couldn’t check releases. Try again later.':
        updateState==='installError'?'Installation didn’t finish. Check your connection and folder access, then try again.':
        'Find new versions on GitHub.';
    const button=$('release-check');
    if(button){
        button.textContent=offered?'Install '+updateVersion:done?'Installed':staged?'Ready':installing?'Installing…':busy?'Checking…':'Check for updates';
        button.disabled=busy||done||staged||active.hidden;
        button.classList.toggle('wx-primary',offered&&!active.hidden);
        $('release-state').textContent=active.hidden?'Open a regular window to check for updates.':label;
        const toggle=$('release-on-exit');
        if(toggle){
            toggle.disabled=!exitConsentKnown||active.hidden||!prefs.autoUpdates||done||installing;
            toggle.setAttribute('aria-checked',exitConsent&&prefs.autoUpdates);
            toggle.title=prefs.autoUpdates?'Install verified releases when you exit':'Turn on automatic checks first';
        }
    }
    const hub=document.querySelector('#toolbar [data-pane=hub]');
    hub.classList.toggle('update-ready',offered&&!active.hidden);
    hub.title=offered&&!active.hidden?'WebX menu · Update available':'WebX menu';
    const notice=$('update-notice');
    if(notice)notice.hidden=!offered||active.hidden;
}
function bindUpdates(){
    refreshUpdates();
    $('release-check').onclick=()=>send('webxUpdate',{field:updateState==='available'?'install':'check'});
    if(!active.hidden){
        send('webxUpdate',{field:'exitSetting'});
        $('release-on-exit').onclick=()=>send('webxUpdate',{field:exitConsent?'disableExit':'enableExit'});
    }
}
document.addEventListener('click',e=>{
    if(!e.target.closest('[data-pref="autoUpdates"]') || active.hidden)return;
    queueMicrotask(()=>{
        if(!prefs.autoUpdates)send('webxUpdate',{field:'disableExit'});
        refreshUpdates();
    });
});
function checkDaily(){
    if(!prefs.autoUpdates||!active.id||active.hidden||state.privateWindow||state.full||updateState!=='idle')return;
    const age=Date.now()-Number(read('webxUpdateAttempt',0));
    if(age>=0 && age<86400000)return;
    save('webxUpdateAttempt',Date.now());
    send('webxUpdate',{field:'auto'});
}
window.chrome.webview.addEventListener('message',({data:m})=>{
    if(m.kind==='updateSetting'){
        exitConsentKnown=true;exitConsent=m.enabled;
        if(m.staged){updateState='staged';updateVersion=m.version}
        refreshUpdates();return;
    }
    if(m.kind!=='updateStatus')return;
    updateState=m.status;
    if(m.version)updateVersion=m.version;
    if(m.status==='current'||m.status==='available')save('webxUpdateAttempt',Date.now());
    refreshUpdates();
    if(m.status==='installed'||m.status==='installError')toast($('release-state')?.textContent||
        (m.status==='installed'?'Update installed. Reopen WebX to finish.':'WebX could not install the update.'));
});
document.addEventListener('DOMContentLoaded',()=>{
    setTimeout(checkDaily,12000);
    setInterval(()=>{
        if(updateState==='current'||updateState==='error')updateState='idle';
        checkDaily();
    },3600000);
});
