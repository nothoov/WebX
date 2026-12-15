'use strict';

function profileSwitcherMarkup(){
    if(active.hidden)return '<div class="wx-row"><div class="wx-label"><strong>Profiles and website apps</strong><p>Open a regular window to manage local profiles and saved apps.</p></div></div>';
    // Settings may have been rebuilt while another window added a profile.
    queueMicrotask(()=>{if($('wx-people'))send('profiles',{field:'list'})});
    return '<div class="wx-row wx-stack" data-match="profiles switch add account separate sessions personal work">'+
        '<div class="wx-label"><strong>Browser profiles</strong><p>Each profile has its own sign-ins, history, extensions and settings on this PC. Anyone using your Windows account can open it.</p></div>'+
        '<div id="wx-people" class="wx-saved-list"></div>'+
        '<form id="wx-person" class="wx-url" autocomplete="off"><input class="field" id="wx-person-name" aria-label="New profile name" placeholder="New profile name" required maxlength="32">'+
        '<button type="submit" class="wx-action">Create and open</button></form></div>'+
        '<div class="wx-row wx-stack" data-match="website apps shortcuts install remove window">'+
        '<div class="wx-label"><strong>Website apps</strong><p>On a secure page, choose WebX menu → More tools → Save and open as app. Saved apps use this profile and omit query strings and fragments.</p></div>'+
        '<div id="wx-sites" class="wx-saved-list"></div></div>';
}

let webAppExpanded=false;
let askedProfileName=false;
function syncWebApp(next){
    if(!askedProfileName && !active.hidden){
        askedProfileName=true;
        send('profiles',{field:'identity'});
    }
    if(!next.appSite || webAppExpanded)return;
    let origin='';
    try{origin=new URL(active.url).origin}catch{}
    const compact=next.tabs.length===1 && !active.hidden && origin && origin===new URL(next.appSite).origin;
    if(compact && !$('wx-app-bar')){
        const bar=document.createElement('div');
        bar.id='wx-app-bar';
        bar.innerHTML='<button class="btn" data-cmd="back" aria-label="Back" title="Back">'+icon('ArrowLeft')+'</button>'+
            '<button class="btn" data-cmd="reload" aria-label="Reload" title="Reload">'+icon('RotateCw')+'</button>'+
            '<b dir="ltr"></b><button class="btn" id="wx-app-expand" title="Show full browser" aria-label="Show full browser">'+icon('Expand')+'</button>';
        $('brand').after(bar);
        $('wx-app-expand').onclick=expandWebApp;
    }
    if(compact){
        const name=$('wx-app-bar').querySelector('b');
        if(name.textContent!==origin){name.textContent=origin;name.title=origin}
        $('wx-app-bar').querySelector('[data-cmd="back"]').disabled=!next.back;
    }
    document.body.classList.toggle('wx-app',!!compact);
}
function expandWebApp(){
    if(!state.appSite)return;
    webAppExpanded=true;
    document.body.classList.remove('wx-app');
    layout();
}

function drawSavedProfiles(m){
    if(active.hidden)return;
    const current=m.profiles.find(p=>p.key===m.current);
    if(!current)return;
    if(!prefs.profileName && m.current!=='default'){
        if(changePreferences({profileName:current.label}) && $('wx-profile-name'))$('wx-profile-name').value=current.label;
    }
    if(!$('wx-people'))return;
    const row=(entry,actions)=>'<div><bdi class="ell" title="'+esc(entry.label)+'">'+esc(entry.label)+'</bdi>'+actions+'</div>';
    const action=(entry,type,label)=>'<button class="wx-action" data-profile-action="'+type+'" data-profile-item="'+esc(entry.key)+'" aria-label="'+label+' '+esc(entry.label)+'">'+label+'</button>';
    $('wx-people').innerHTML=m.profiles.map(entry=>entry.key===m.current?
        row({...entry,label:prefs.profileName||entry.label},'<span>Current</span>'):
        row(entry,action(entry,'open','Open'))).join('');
    $('wx-sites').innerHTML=m.apps.map(entry=>row(entry,action(entry,'openApp','Open')+action(entry,'removeApp','Remove'))).join('');
    if(m.action==='create')$('wx-person').reset();
    if(m.action==='removeApp')toast('Website app removed');
}

window.chrome.webview.addEventListener('message',({data:m})=>{
    if(m.kind==='localProfiles')drawSavedProfiles(m);
    if(m.kind==='key' && m.action==='address' && state.appSite)expandWebApp();
});
document.addEventListener('click',e=>{
    if(e.target.closest('[data-open-profiles]')){
        show('');
        navigateSettings('webx://settings');
    }
    if(active.hidden)return;
    if(e.target.closest('[data-app-launch]')){
        show('');
        send('profiles',{field:'saveApp',id:active.id,url:active.url});
    }
    const button=e.target.closest('[data-profile-action]');
    if(button)send('profiles',{field:button.dataset.profileAction,value:button.dataset.profileItem});
});
document.addEventListener('submit',e=>{
    if(active.hidden)return;
    if(e.target.id==='wx-person'){
        e.preventDefault();
        const name=profilePreferences({profileName:$('wx-person-name').value}).profileName;
        if(!name){toast('Choose a name without angle brackets or control characters.');return}
        send('profiles',{field:'create',value:name});
    }
    if(e.target.id==='wx-profile-form' && prefs.profileName)send('profiles',{field:'rename',value:prefs.profileName});
});
