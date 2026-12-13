'use strict';

// Probe before applying normal startup preferences. Only the native host sees
// the complete recovery URLs until the user explicitly chooses to open them.
function requestRecovery(){
    send('recovery',{field:'probe'});
}

(()=>{
    let prompt, owner;
    function dismiss(field){
        if(!prompt)return;
        prompt.close();
        prompt.remove();
        prompt=null;
        if(field)send('recovery',{field});
    }
    function offer({count,windows,hosts,live}){
        if(!count){restoreNormalStart(live);return}
        if(!prefs.saveHistory||state.privateWindow||active.hidden||active.url||state.tabs.length!==1||pane){
            send('recovery',{field:'later'});return;
        }
        owner=active.id;
        prompt=document.createElement('dialog');
        prompt.id='recovery';
        prompt.setAttribute('aria-labelledby','recovery-title');
        prompt.setAttribute('aria-describedby','recovery-detail');
        const quantity=count===1?'1 tab':count+' tabs';
        const grouping=windows>1?' from '+windows+' windows':'';
        prompt.innerHTML=`
            <div class="rc-heading"><span>${icon('History')}</span>WebX
                <button type="button" class="btn" id="rc-later" aria-label="Ask next time" title="Ask next time (Esc)">${icon('X')}</button>
            </div>
            <h2 id="recovery-title">Restore ${quantity}?</h2>
            <p id="recovery-detail">WebX closed unexpectedly. You can reopen ${quantity}${grouping} in this window.</p>
            <div id="rc-hosts"></div>
            <div class="rc-actions">
                <button type="button" id="rc-discard">Discard</button>
                <button type="button" id="rc-restore" autofocus>${icon('Undo2')} Restore ${count===1?'tab':'tabs'}</button>
            </div>`;
        document.body.append(prompt);
        for(const host of hosts){
            const item=document.createElement('span');
            item.innerHTML=icon('Globe');
            const label=document.createElement('bdi');
            label.textContent=host;
            item.append(label);
            $('rc-hosts').append(item);
        }
        $('rc-later').onclick=()=>dismiss('later');
        $('rc-restore').onclick=()=>dismiss('restore');
        $('rc-discard').onclick=()=>{
            if(!live)localStorage.removeItem('session');
            dismiss('discard');
            if(prefs.startup==='url')restoreNormalStart(true);
        };
        prompt.addEventListener('cancel',e=>{e.preventDefault();dismiss('later')});
        prompt.addEventListener('keydown',e=>e.stopPropagation());
        prompt.showModal();
    }
    window.chrome.webview.addEventListener('message',({data:m})=>{
        if(m.kind==='recoveryOffer')offer(m);
        if(m.kind==='state'&&prompt&&(m.active!==owner||active.url||active.hidden||m.tabs.length!==1))dismiss('later');
        if(m.kind==='recoveryCleared'){
            dismiss();
            localStorage.removeItem('session');
        }
        if(m.kind==='cleared')localStorage.setItem('clearRecovery',String(Date.now()));
    });
    window.addEventListener('storage',e=>{
        if(e.key==='clearRecovery')send('recovery',{field:'clear'});
    });
})();
