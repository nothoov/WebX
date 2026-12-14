'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = fs.readFileSync(path.join(__dirname, '..', 'MiniMedia.js'), 'utf8');
const script = new vm.Script(source + '(action,index,value)', {filename:'MiniMedia.js'});

class Event {
    constructor(type, data) { this.type = type; Object.assign(this, data); }
}
function control(label, extra={}) {
    return {
        clicks:0, events:[], getAttribute(name) {return name==='aria-label'?label:null;},
        click(){this.clicks++;}, dispatchEvent(e){this.events.push(e);},
        ...extra
    };
}
function media(extra={}) {
    return {
        tagName:'AUDIO', readyState:4, paused:true, currentTime:10, duration:300, volume:0.5,
        seekable:{length:1,start:()=>0,end:()=>300},
        play(){this.paused=false;return Promise.resolve();}, pause(){this.paused=true;},
        ...extra
    };
}
function player(hostname, elements=[], nodes={}, session={}, window={},pathname='/') {
    const context=vm.createContext({
        location:{hostname,pathname}, document:{
            querySelector(s){return s.split(', ').map(k=>nodes[k]).find(Boolean)||null;},
            querySelectorAll(s){assert.equal(s,'video,audio');return elements;}
        },
        navigator:{mediaSession:session}, window, Event, MouseEvent:Event
    });
    return (action='read',index=-1,value=0)=>{
        Object.assign(context,{action,index,value});
        const result=script.runInContext(context);
        return JSON.parse(JSON.stringify(result));
    };
}
const text=textContent=>({textContent});
{
    const read=player('example.org');
    assert.equal(read(),null);
    assert.equal(read('play'),false);
    assert.equal(read('read',-3),null);
    const metadata={title:'Song',artist:'Artist'};
    const state=player('example.org',[],{},{metadata,playbackState:'playing'})();
    assert.equal(state.playing,true);
    for(const name of ['canPlay','canPrevious','canNext','canSeek','canVolume'])assert.equal(state[name],false);
    assert.equal(player('example.org',[],{},{metadata,playbackState:'none'})(),null);
}
{
    const items=[media({error:true}),media({paused:false,muted:true,tagName:'VIDEO'}),
        media({paused:false}),media({isConnected:false})];
    const selected=items[2];
    const run=player('example.org',items,{},{
        metadata:{title:'\n   Song \u202e   title  ',artist:'a'.repeat(179)+'🎧'},
        playbackState:'paused'
    });
    const state=run();
    assert.ok(Number.isInteger(state.score)&&state.score>0);
    assert.deepEqual(state,{
        index:2,score:state.score,title:'Song title',artist:'a'.repeat(179),playing:true,
        position:10,duration:300,volume:0.5,canSeek:true,canPlay:true,
        canPrevious:false,canNext:false,canVolume:true
    });
    assert.equal(run('read',1).volume,0);
    assert.equal(run('read',0),null);
    assert.equal(run('pause',9),false);
    assert.equal(run('play',3),false);
    assert.equal(run('pause',2),true);
    assert.equal(selected.paused,true);
    assert.equal(items[1].paused,false);
    assert.equal(run('play',2),true);
    assert.equal(selected.paused,false);
    selected.muted=true;
    assert.equal(run('volume',2,0.75),true);
    assert.equal(selected.volume,0.75);
    assert.equal(selected.muted,false);
    for(const bad of [-1,1.2,NaN,'0',Infinity])assert.equal(run('volume',2,bad),false);
    assert.equal(selected.volume,0.75);
    assert.equal(run('next',2),false);
    assert.equal(run('remove',2),false);
    assert.equal(run('seek',2,18.75),true);
    selected.seekable={length:2,start:i=>i?100:0,end:i=>i?300:20};
    for(const bad of [-1,40,301,NaN,'12',Infinity])assert.equal(run('seek',2,bad),false);
    assert.equal(selected.currentTime,18.75);
    assert.equal(run('seek',2,175),true);
    selected.duration=Infinity;
    assert.equal(run('read',2).canSeek,false);
    assert.equal(run('read',2).duration,0);
    assert.equal(run('seek',2,12),false);
    selected.paused=true;
    selected.play=()=>Promise.reject(new Error('Playback refused'));
    assert.equal(run('play',2),true);
    selected.play=()=>{throw new Error('Unavailable');};
    assert.equal(run('play',2),false);
    items.splice(2);
    assert.equal(run('read',2),null);
    assert.equal(run().index,1);
}
{
    const previous=control('Previous',{disabled:true}), next=control('Next');
    const main=media({tagName:'VIDEO',classList:{contains:c=>c==='html5-main-video'},paused:false});
    const run=player('www.youtube.com',[media({paused:false}),main],{
        '#movie_player .ytp-prev-button':previous,'#movie_player .ytp-next-button':next,
        'ytd-watch-metadata h1':text('A video'), '#owner #channel-name a':text('Channel')
    });
    const state=run();
    assert.equal(state.index,1);
    assert.equal(state.title,'A video');
    assert.equal(state.artist,'Channel');
    assert.equal(state.canNext,true);
    assert.equal(state.canPrevious,false);
    assert.equal(next.clicks,0);
    assert.equal(run('previous',1),false);
    assert.equal(run('next',1),true);
    assert.equal(next.clicks,1);
    next.hidden=true;
    assert.equal(run('next',1),false);
    previous.disabled=false;
    assert.equal(run('previous',1),true);
    assert.equal(previous.clicks,1);
}
{
    const play=control('Play');
    const nodes={'ytmusic-player-bar .play-pause-button':play,'ytmusic-player-bar .title':text('First')};
    const run=player('music.youtube.com',[],nodes);
    assert.equal(run().index,-2);
    assert.equal(run('pause',-2),true);
    assert.equal(play.clicks,0);
    assert.equal(run('play',-2),true);
    assert.equal(play.clicks,1);
    const pause=control('Pause');
    nodes['ytmusic-player-bar .play-pause-button']=pause;
    nodes['ytmusic-player-bar .title']=text('Second');
    assert.equal(run('read',-2).title,'Second');
    assert.equal(run('pause',-2),true);
    assert.equal(pause.clicks,1);
    delete nodes['ytmusic-player-bar .play-pause-button'];
    assert.equal(run('read',-2),null);
}
{
    const toggle=control('',{classList:{contains:key=>key==='playing'}});
    const timeline=control('',{getBoundingClientRect:()=>({left:20,width:400,top:8,height:8})});
    const nodes={
        '.playControls__play':toggle,'.playControls__prev':control('Previous'),'.playControls__next':control('Next'),
        '.playbackSoundBadge__titleLink':text('Cloud'),'.playbackSoundBadge__lightLink':text('Artist'),
        '.playbackTimeline__timePassed [aria-hidden="true"]':text('1:02:03'),
        '.playbackTimeline__duration [aria-hidden="true"]':text('1:20:00'),
        '.playbackTimeline__progressWrapper':timeline
    };
    const run=player('soundcloud.com',[media({tagName:'VIDEO',paused:false,muted:true})],nodes);
    const state=run();
    assert.equal(state.index,-2);
    assert.equal(state.position,3723);
    assert.equal(state.duration,4800);
    assert.equal(state.playing,true);
    assert.equal(state.canVolume,false);
    assert.equal(run('pause',-2),true);
    assert.equal(toggle.clicks,1);
    assert.equal(run('seek',-2,1200),true);
    assert.deepEqual(timeline.events.map(e=>[e.type,e.clientX,e.clientY]),
        [['mousedown',120,12],['mouseup',120,12],['click',120,12]]);
    assert.equal(player('evil-soundcloud.com',[],nodes)(),null);
    assert.equal(player('soundcloud.com.example.org',[],nodes)('play'),false);
}
{
    const timeline=control('',{min:'0',max:'1000'}), volume=control('',{min:'0',max:'1',value:'0.42'});
    const nodes={
        '[data-testid="control-button-playpause"]':control('Play'),
        '[data-testid="control-button-skip-forward"]':control('Next',{getAttribute:()=> 'true'}),
        '[data-testid="context-item-link"]':text('My song'),
        '[data-testid="playback-position"]':text('0:05'),'[data-testid="playback-duration"]':text('4:00'),
        '[data-testid="playback-progressbar"] input[type="range"]':timeline,
        'input[data-testid="volume-bar-slider"]':volume
    };
    const run=player('open.spotify.com',[],nodes);
    assert.equal(run().canNext,false);
    assert.equal(run().volume,0.42);
    assert.equal(run('seek',-2,60),true);
    assert.equal(timeline.valueAsNumber,250);
    assert.deepEqual(timeline.events.map(e=>e.type),['input','change']);
    assert.equal(run('volume',-2,0.6),true);
    assert.equal(volume.valueAsNumber,0.6);
    assert.equal(player('open.spotify.com',[media()],nodes)().index,0);
    const suggestion=control('Play');
    delete nodes['[data-testid="control-button-playpause"]'];
    nodes['[data-testid="play-pause-button"]']=suggestion;
    assert.equal(run('play',-2),false);
    assert.equal(suggestion.clicks,0);
    const preview=player('open.spotify.com',[],{'[data-testid="play-pause-button"]':suggestion,h1:text('Song')},{},{},'/embed/track/example');
    assert.equal(preview().title,'Song');
    assert.equal(preview('play',-2),true);
    assert.equal(suggestion.clicks,1);
}
{
    const calls=[];
    const kit={
        nowPlayingItem:{attributes:{name:'Music',artistName:'An artist',durationInMillis:222000}},
        currentPlaybackTime:13,volume:0.8,isPlaying:true,
        pause(){calls.push('pause');},skipToPreviousItem(){calls.push('previous');},
        skipToNextItem(){calls.push('next');},seekToTime(s){calls.push(s);}
    };
    const run=player('music.apple.com',[],{}, {},{MusicKit:{getInstance:()=>kit}});
    const state=run();
    assert.equal(state.title,'Music');
    assert.equal(state.artist,'An artist');
    assert.equal(state.playing,true);
    assert.equal(state.duration,222);
    assert.equal(state.canSeek,true);
    assert.deepEqual(calls,[]);
    for(const action of ['pause','previous','next','seek','volume'])assert.equal(run(action,-2,0.5),true);
    assert.deepEqual(calls,['pause','previous','next',0.5]);
    assert.equal(kit.volume,0.5);
    const fallback=player('music.apple.com',[media()],{},{},{MusicKit:{getInstance(){throw Error('Not ready');}}});
    assert.equal(fallback().index,0);
}
console.log('Mini player adapter tests passed.');
