'use strict';

function tabGroupButton(t,size){
    const g=t.group;
    const label=(g.collapsed?'Expand ':'Collapse ')+g.name+' · '+size+(size===1?' tab':' tabs');
    return `<button class="group-toggle tint-${g.color}" data-fold="${t.id}" aria-expanded="${!g.collapsed}"
        title="${esc(label)}" aria-label="${esc(label)}">${icon(g.collapsed?'ChevronRight':'ChevronDown')}
        <bdi class="ell">${esc(g.name)}</bdi><span>${size}</span></button>`;
}

(()=>{
    const strip=$('tabs');
    const emit=(field,id,extra={})=>send('tabTools',{field,id,...extra});
    const byId=id=>state.tabs.find(t=>t.id===+id);
    const target=e=>e.target.closest('.tab');
    let hover=null,timer,shown=false;
    function hide(){
        clearTimeout(timer);
        hover=null;
        if(shown)emit('hide',0);
        shown=false;
    }
    strip.addEventListener('pointerover',e=>{
        const tab=target(e);
        if(hover===tab)return;
        hide();
        if(!tab||e.buttons||e.pointerType!=='mouse'||e.target.closest('button'))return;
        const id=+tab.dataset.tab;
        hover=tab;
        timer=setTimeout(()=>{
            const t=byId(id);
            if(!t||!tab.isConnected||!tab.matches(':hover')||drag!==null||
                sections.has(id)||active.hidden||t.hidden||!t.url||pendingContext)return;
            const r=tab.getBoundingClientRect();
            shown=true;
            emit('preview',id,{
                x:Math.round((prefs.side?r.right+6:r.left)*devicePixelRatio),
                y:Math.round((prefs.side?r.top:r.bottom+5)*devicePixelRatio),light:prefs.light
            });
        },480);
    });
    strip.addEventListener('pointerout',e=>{
        if(hover&&(!hover.contains(e.relatedTarget)||e.relatedTarget?.closest?.('button')))hide();
    });
    for(const name of ['pointerdown','wheel','contextmenu','keydown'])document.addEventListener(name,hide,true);
    window.addEventListener('blur',hide);
    strip.addEventListener('scroll',hide);

    // Pointer capture keeps the release event in the trusted strip. No page
    // receives the address, tab identifier or even a draggable text payload.
    let origin=null,ignoreClick=false;
    function cancel(){
        const moved=drag!==null;
        if(origin?.tab.hasPointerCapture(origin.pointer))origin.tab.releasePointerCapture(origin.pointer);
        origin=null;
        if(!moved)return;
        drag=null;
        lastTabs='';
        drawTabs();
        ignoreClick=true;
        setTimeout(()=>ignoreClick=false,0);
    }
    function at(e){
        return document.elementFromPoint(e.clientX,e.clientY)?.closest('.tab,.group-toggle');
    }
    strip.addEventListener('pointerdown',e=>{
        const tab=target(e);
        if(!tab||e.button!==0||!e.isPrimary||e.target.closest('button'))return;
        origin={tab,x:e.clientX,y:e.clientY,pointer:e.pointerId};
        tab.setPointerCapture(e.pointerId);
    });
    strip.addEventListener('pointermove',e=>{
        if(!origin||e.pointerId!==origin.pointer)return;
        if(!(e.buttons&1)){cancel();return}
        if(drag===null&&Math.hypot(e.clientX-origin.x,e.clientY-origin.y)<6)return;
        drag=+origin.tab.dataset.tab;
        origin.tab.classList.add('lifting');
        const dst=at(e);
        for(const tab of strip.children)tab.classList.toggle('over',tab===dst&&tab!==origin.tab);
        const r=strip.getBoundingClientRect();
        const pos=prefs.side?e.clientY:e.clientX;
        const from=prefs.side?r.top:r.left,to=prefs.side?r.bottom:r.right;
        if(pos>from-10&&pos<to+10){
            const amount=pos<from+17?-18:pos>to-17?18:0;
            if(prefs.side)strip.scrollTop+=amount;else strip.scrollLeft+=amount;
        }
    });
    strip.addEventListener('pointerup',e=>{
        if(!origin||e.pointerId!==origin.pointer)return;
        if(drag!==null){
            const dst=at(e);
            if(dst?.dataset.fold){
                const group=byId(dst.dataset.fold)?.group;
                if(group)emit('join',drag,{index:group.id});
            }else if(dst){
                const index=state.tabs.findIndex(t=>t.id===+dst.dataset.tab);
                if(index>=0)send('reorder',{id:drag,index});
            }else if(e.clientX<0||e.clientY<0||e.clientX>=innerWidth||e.clientY>=innerHeight){
                if(!sections.has(drag))emit('detach',drag);
            }
        }
        cancel();
    });
    strip.addEventListener('lostpointercapture',cancel);
    strip.addEventListener('pointercancel',cancel);
    document.addEventListener('keydown',e=>{if(e.key==='Escape'&&origin)cancel()},true);
    document.addEventListener('click',e=>{
        if(ignoreClick){e.preventDefault();e.stopImmediatePropagation();return}
        const button=e.target.closest('[data-fold]');
        if(!button)return;
        const tab=byId(button.dataset.fold);
        if(tab?.group)emit('fold',tab.id,{index:tab.group.id});
    },true);
    document.addEventListener('contextmenu',e=>{
        const button=e.target.closest('[data-fold]');
        if(!button)return;
        e.preventDefault();e.stopImmediatePropagation();
        editGroup(+button.dataset.fold);
    },true);

    function editGroup(id){
        const source=byId(id);
        if(!source||source.hidden!==active.hidden||source.pinned)return;
        const available=state.tabs.filter(t=>t.hidden===source.hidden&&!t.pinned);
        const groups=new Map(available.filter(t=>t.group).map(t=>[String(t.group.id),t.group]));
        const tones=['Blue','Mint','Violet','Amber','Rose','Slate'];
        show('library');
        $('paneltitle').innerHTML=icon('FolderOpen')+'Tab group';
        const root=$('content');
        root.innerHTML=`<form id="live-editor" autocomplete="off">
            <label for="live-target">Group</label>
            <select class="field" id="live-target"><option value="new">New group</option>
                ${[...groups].map(([key,g])=>`<option value="${key}">${esc(g.name)}</option>`).join('')}</select>
            <label for="live-name">Name</label>
            <input class="field" id="live-name" placeholder="Group name" maxlength="60" required>
            <fieldset><legend>Color</legend>
                ${tones.map((color,i)=>`<label class="tint-${i}" title="${color}"><input type="radio" name="tone" value="${i}" aria-label="${color}"></label>`).join('')}
            </fieldset>
            <div class="group-choices"><b>Tabs</b>
                <div id="group-pages">${available.map(t=>`<label><input type="checkbox" value="${t.id}">
                    <bdi class="ell">${esc(sections.has(t.id)?'Settings':t.title||'New tab')}</bdi></label>`).join('')}</div>
            </div>
            <p>Drag another tab onto a group name to add it. Right-click the name to edit.</p>
            <div class="library-actions"><button type="button" id="live-cancel">Cancel</button>
            <button type="submit" id="group-save">Save group</button></div>
            <button type="button" id="live-clear">Ungroup all tabs</button>
        </form>`;
        const form=$('live-editor'),select=$('live-target'),name=$('live-name');
        const checkboxes=[...form.querySelectorAll('input[type=checkbox]')];
        const checked=()=>checkboxes.filter(box=>box.checked).map(box=>box.value);
        function update(){
            $('group-save').disabled=!name.value.trim()||!checked().length;
        }
        function load(){
            const group=groups.get(select.value);
            name.value=group?.name||'';
            form.elements.tone.value=String(group?.color??groups.size%tones.length);
            for(const box of checkboxes)box.checked=+box.value===id||!!group&&byId(box.value)?.group?.id===group.id;
            $('live-clear').hidden=!group;
            update();
        }
        select.value=source.group?String(source.group.id):'new';
        select.onchange=load;
        form.oninput=update;
        form.onsubmit=e=>{
            e.preventDefault();
            if($('group-save').disabled)return;
            emit('assign',id,{selection:select.value,value:name.value.trim(),index:+form.elements.tone.value,links:checked()});
            show('');
        };
        $('live-cancel').onclick=()=>show('');
        $('live-clear').onclick=()=>{
            const group=groups.get(select.value),member=available.find(t=>t.group?.id===group?.id);
            if(group&&member)emit('ungroup',member.id,{index:group.id});
            show('');
        };
        load();
        name.focus();name.select();
    }
    window.chrome.webview.addEventListener('message',({data:m})=>{
        if(m.kind==='editTabGroup')editGroup(m.id);
        if(m.kind==='state'&&hover&&!hover.isConnected)hide();
    });
})();
