(function miniMedia(action,index,value){
    'use strict';
    // Re-read the player and its controls on each invocation. A single-page
    // application can replace either without a WebView navigation.
    const reading=action==='read', empty=reading?null:false;
    if(!Number.isInteger(index)||index< -2)return empty;
    try{
        const host=location.hostname.toLowerCase();
        const query=selector=>document.querySelector(selector);
        const clean=text=>typeof text==='string'?text.replace(/[\p{Cc}\p{Cf}\s]+/gu,' ').trim()
            .slice(0,180).replace(/[\uD800-\uDBFF]$/,''):'';
        const text=selector=>clean(query(selector)?.textContent);
        const clock=selector=>{
            const s=text(selector);
            if(!/^\d{1,3}:\d\d(?::\d\d)?$/.test(s))return 0;
            return s.split(':').reduce((n,part)=>60*n+Number(part),0);
        };
        const enabled=el=>el&&!el.disabled&&!el.hidden&&el.getAttribute('aria-disabled')!=='true'&&
            el.getAttribute('aria-hidden')!=='true'&&el.style?.display!=='none'?el:null;
        const button=selector=>enabled(query(selector));
        const number=n=>Number.isFinite(n)&&n>=0?n:0;
        const session=navigator.mediaSession;
        let title=clean(session?.metadata?.title), artist=clean(session?.metadata?.artist);
        let playing=session?.playbackState==='playing'?true:session?.playbackState==='paused'?false:null;
        let toggle,previous,next,timeline,volumeBar,kit,position=0,duration=0;
        const youtube=/(^|\.)youtube(?:-nocookie)?\.com$/.test(host);
        const soundcloud=/(^|\.)soundcloud\.com$/.test(host);
        const spotify=host==='open.spotify.com';
        if(host==='music.youtube.com'){
            toggle=button('ytmusic-player-bar #play-pause-button, ytmusic-player-bar .play-pause-button');
            previous=button('ytmusic-player-bar .previous-button');
            next=button('ytmusic-player-bar .next-button');
            title||=text('ytmusic-player-bar .title');
            artist||=text('ytmusic-player-bar .byline');
        }else if(youtube){
            toggle=button('#movie_player .ytp-play-button');
            previous=button('#movie_player .ytp-prev-button');
            next=button('#movie_player .ytp-next-button');
            title||=text('ytd-watch-metadata h1, .ytp-title-link');
            artist||=text('#owner #channel-name a');
        }else if(soundcloud){
            toggle=button('.playControls__play');
            previous=button('.playControls__prev');
            next=button('.playControls__next');
            title||=text('.playbackSoundBadge__titleLink');
            artist||=text('.playbackSoundBadge__lightLink');
            if(toggle?.classList)playing=toggle.classList.contains('playing');
            position=clock('.playbackTimeline__timePassed [aria-hidden="true"]');
            duration=clock('.playbackTimeline__duration [aria-hidden="true"]');
            timeline=button('.playbackTimeline__progressWrapper');
        }else if(spotify){
            toggle=button('[data-testid="control-button-playpause"], [data-testid="now-playing-bar"] [data-testid="play-pause-button"]');
            if(location.pathname?.startsWith('/embed/')){
                toggle||=button('[data-testid="play-pause-button"]');
                title||=text('h1');
                artist||=text('[data-testid="creator-link"], h2');
            }
            previous=button('[data-testid="control-button-skip-back"]');
            next=button('[data-testid="control-button-skip-forward"]');
            title||=text('[data-testid="context-item-link"]');
            artist||=text('[data-testid="context-item-info-artist"]');
            position=clock('[data-testid="playback-position"]');
            duration=clock('[data-testid="playback-duration"]');
            timeline=button('[data-testid="playback-progressbar"] input[type="range"], input[data-testid="progress-bar-scrubber"]');
            volumeBar=button('input[data-testid="volume-bar-slider"], [data-testid="volume-bar"] input[type="range"], .volume-bar input[type="range"]');
        }else if(/^(?:(?:classical|embed)\.)?music\.apple\.com$/.test(host)){
            try{
                const instance=window.MusicKit?.getInstance?.();
                const song=instance?.nowPlayingItem;
                if(song){
                    kit=instance;
                    title||=clean(song.attributes?.name||song.name);
                    artist||=clean(song.attributes?.artistName||song.artistName);
                    position=number(kit.currentPlaybackTime);
                    duration=number(kit.currentPlaybackDuration)||number(song.attributes?.durationInMillis)/1000;
                    if(typeof kit.isPlaying==='boolean')playing=kit.isPlaying;
                }
            }catch{} // MusicKit can still be starting. Fall back to the web player.
            toggle=button('.chrome-player__playback-controls button[data-testid="play-pause"], .playback-controls__play');
            previous=button('.playback-controls__previous');
            next=button('.playback-controls__next');
        }
        if(toggle){
            const label=toggle.getAttribute('aria-label')||toggle.title||'';
            if(/^pause\b/i.test(label))playing=true;
            if(/^play\b/i.test(label))playing=false;
        }

        let score=0,media=null,selected=-2;
        if(index!==-2){
            const list=document.querySelectorAll('video,audio');
            for(let i=index<0?0:index;i<list.length&&(index<0||i===index);i++){
                const m=list[i];
                if(m.error||m.isConnected===false||!(m.readyState||m.srcObject||m.currentSrc||m.src))continue;
                const rank=1+(!m.paused&&!m.ended?800000000:0)+(!m.muted&&m.volume>0?200000000:0)+
                    (document.pictureInPictureElement===m?400000000:0)+
                    (youtube&&m.classList?.contains('html5-main-video')?300000000:0)+
                    Math.min(100000000,Math.floor(number(m.videoWidth*m.videoHeight)));
                if(rank>score){score=rank;media=m;selected=i}
            }
        }
        if(index>=0&&!media)return empty;
        // Music sites can use a detached player while showing silent previews.
        const kitAction=method=>typeof kit?.[method]==='function';
        if(index===-1&&(kitAction(playing?'pause':'play')||((soundcloud||spotify)&&toggle&&
            (playing===true||title||duration)&&(!media||(playing===true&&media.paused)||
            (media.tagName==='VIDEO'&&(media.muted||!media.volume)))))){
            media=null;selected=-2;
        }
        if(media){
            playing=!media.paused&&!media.ended;
            position=number(media.currentTime);
            duration=number(media.duration);
            title||=clean(media.title);
        }else{
            if(!(kit||toggle||(session?.metadata&&playing!==null))||!(title||artist||position||duration||playing===true))return empty;
            score=kit||toggle?(playing?1050000000:250000000):1;
        }

        const canPlay=!!media||!!(toggle&&playing!==null)||kitAction(playing?'pause':'play');
        const canSeek=duration>0&&!!(media?media.seekable?.length:kitAction('seekToTime')||timeline);
        const canPrevious=!!previous||kitAction('skipToPreviousItem');
        const canNext=!!next||kitAction('skipToNextItem');
        const owner=media||kit;
        const canVolume=Number.isFinite(owner?.volume)||!!volumeBar;
        const bounds=input=>[Number(input.min||0),Number(input.max||100)];
        const fraction=input=>{
            const [min,max]=bounds(input);
            return max>min?(Number(input.value)-min)/(max-min):0;
        };
        if(reading){
            const v=owner?.muted?0:Number.isFinite(owner?.volume)?owner.volume:volumeBar?fraction(volumeBar):1;
            return {index:selected,score,title,artist,playing:!!playing,position,duration,volume:Math.min(1,number(v)),
                canSeek,canPlay,canNext,canPrevious,canVolume};
        }

        // Never dispatch an action during inspection. Keep all commands scoped
        // to the chosen player and report acceptance, not future playback.
        const dispatch=result=>{result?.catch?.(()=>{});return result!==false};
        const slide=(input,f)=>{
            const [min,max]=bounds(input);
            if(!(max>min))return false;
            input.valueAsNumber=min+(max-min)*f;
            for(const name of ['input','change'])input.dispatchEvent(new Event(name,{bubbles:true}));
            return true;
        };
        if(action==='previous'||action==='next'){
            const target=action==='next'?next:previous;
            if(target){target.click();return true}
            const method=action==='next'?'skipToNextItem':'skipToPreviousItem';
            return kitAction(method)&&dispatch(kit[method]());
        }
        if(action==='play'||action==='pause'){
            if(!canPlay)return false;
            if(playing===(action==='play'))return true;
            if(media)return dispatch(media[action]());
            if(kitAction(action))return dispatch(kit[action]());
            if(toggle&&playing!==null){toggle.click();return true}
        }
        if(!Number.isFinite(value)||value<0)return false;
        if(action==='volume'&&canVolume&&value<=1){
            if(!Number.isFinite(owner?.volume))return slide(volumeBar,value);
            owner.volume=value;
            if(value>0&&owner.muted)owner.muted=false;
            return true;
        }
        if(action==='seek'&&canSeek&&value<=duration){
            if(media){
                const ranges=media.seekable;
                for(let i=0;i<ranges.length;i++){
                    if(value>=ranges.start(i)&&value<=ranges.end(i)){media.currentTime=value;return true}
                }
                return false;
            }
            if(kitAction('seekToTime'))return dispatch(kit.seekToTime(value));
            if(!soundcloud)return slide(timeline,value/duration);
            const r=timeline.getBoundingClientRect();
            if(!r.width||!r.height)return false;
            const point={bubbles:true,clientX:r.left+r.width*value/duration,clientY:r.top+r.height/2};
            for(const name of ['mousedown','mouseup','click'])timeline.dispatchEvent(new MouseEvent(name,point));
            return true;
        }
        return false;
    }catch{return empty}
})
