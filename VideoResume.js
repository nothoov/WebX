// This function has no access to browser storage. The host asks for a sample,
// then may return a single time for that same media instance.
(() => {
    'use strict';
    const slot = Symbol.for('WebX.videoResume');
    if (window[slot]) return window[slot]();

    const youtube = /^(?:(?:www\.|m\.|music\.)?youtube\.com|(?:www\.)?youtube-nocookie\.com)$/.test(location.hostname);
    const excluded = '.ad-showing,.ad-interrupting,.video-ads,.ima-ad-container,.vjs-ad-playing,' +
        '.ad-container,.video-ad,[data-ad],.trailer,[data-trailer],.video-preview,.ytp-inline-preview-ui,.ytp-live';
    const events = new AbortController();
    let serial = 0, current, previous, exit, loading = false;

    function timestamp(url) {
        const hash = new URLSearchParams(url.hash.slice(1));
        const text = hash.get('t') ?? url.searchParams.get('t') ?? url.searchParams.get('start') ??
            url.searchParams.get('time_continue');
        if (text == null) return -1;
        const match = /^(?:(\d+)h)?(?:(\d+)m)?(?:(\d+(?:\.\d+)?)s?)?$/i.exec(text.split(',')[0]);
        return match ? (+match[1] || 0) * 3600 + (+match[2] || 0) * 60 + (+match[3] || 0) : 0;
    }
    function identity(v) {
        if (!v?.isConnected || !v.videoWidth || v.srcObject || v.error || v.loop ||
            !Number.isFinite(v.duration) || v.duration <= 0 || v.closest(excluded) ||
            !Number.isFinite(v.currentTime)) return;
        const page = new URL(location.href);
        const start = timestamp(page);
        if (youtube) {
            const id = page.pathname === '/watch' ? page.searchParams.get('v') :
                /^\/(?:embed|shorts|live)\/([\w-]+)/.exec(page.pathname)?.[1];
            const player = v.closest('#movie_player,.html5-video-player');
            if (!player || !id || !/^[\w-]{11}$/.test(id)) return;
            // A playlist can change the address before replacing the stream.
            // Never associate the old clock with the incoming video ID.
            const data = player.getVideoData?.();
            const details = player.getPlayerResponse?.()?.videoDetails;
            const actual = data?.video_id || details?.videoId || player.closest('[video-id]')?.getAttribute('video-id') ||
                window.ytInitialPlayerResponse?.videoDetails?.videoId;
            if (actual !== id || data?.isLive || details?.isLive || data?.isAd) return;
            return {key:'yt/' + id, start};
        }
        if (v.currentSrc.length > 8192) return;
        if (!v.controls && document.pictureInPictureElement !== v &&
            (v.clientWidth < 220 || v.clientHeight < 120 || (v.muted && v.autoplay))) return;
        // A blob URL is unique to one load. Keep the page identity for
        // MediaSource players and check the duration again in the host.
        for (const field of ['t','start','time_continue']) page.searchParams.delete(field);
        if (/^#t=/.test(page.hash)) page.hash = '';
        const source = v.currentSrc.startsWith('blob:') ? '' : v.currentSrc.split('#')[0];
        return {key:page.href + '\n' + source, start};
    }
    function select() {
        let best = null, score = -1;
        const nodes = document.querySelectorAll(youtube ? '#movie_player video,.html5-video-player video' : 'video');
        for (const v of nodes) {
            const info = identity(v);
            if (!info || info.key.length > 8192) continue;
            const rank = (document.pictureInPictureElement === v ? 1e10 : 0) +
                (v.paused ? 0 : 1e9) + (v.controls ? 1e8 : 0) + Math.min(v.clientWidth * v.clientHeight, 1e8);
            if (rank > score) { best = {v, ...info}; score = rank; }
        }
        return best;
    }
    function sample(item) {
        const {v, key, start, token} = item;
        const ended = v.ended || v.currentTime === v.duration;
        return {token, key, start, at:v.currentTime, duration:v.duration, paused:v.paused, ended,
            ready:!v.seeking && !!v.seekable.length};
    }
    // Retain just the latest outgoing clock when a site recycles a player
    // without a document navigation. Never save an ad's time as the movie's.
    function remember(event) {
        if (!current || (event.target !== current.v && event.type !== 'yt-navigate-start')) return;
        const v = current.v;
        if (event.type === 'timeupdate' && Math.abs(current.last.at-v.currentTime) < 0.5) return;
        if (v.currentSrc === current.src && identity(v)?.key === current.key) current.last = sample(current);
    }
    const listener = {capture:true, signal:events.signal};
    for (const type of ['timeupdate','pause','seeking','seeked','ended','yt-navigate-start'])
        document.addEventListener(type, remember, listener);
    document.addEventListener('emptied', e => { if (current?.v === e.target) loading = true; }, listener);

    window[slot] = (token, seconds) => {
        const choice = select();
        if (choice) {
            const {v, key, start} = choice;
            const same = current?.v === v && current.key === key && current.start === start;
            if (!same) {
                // Some players update both the URL and metadata before the
                // old MediaSource detaches. Wait for the new clock/stream.
                if (youtube && current?.v === v && current.key !== key && !loading &&
                    current.src === v.currentSrc && v.currentTime > 1 &&
                    v.currentTime >= current.last.at - 0.5) return token ? false : {old:current.last};
                previous = current?.last;
                current = {...choice, token:performance.timeOrigin + '/' + (++serial)};
            }
            current.src = v.currentSrc;
            loading = false;
            if (token) {
                if (token !== current.token || v.seeking || v.ended ||
                    Math.abs(v.currentTime - current.last.at) > 1 || seconds >= v.duration) return null;
                for (let i=0; i<v.seekable.length; i++) {
                    if (seconds >= v.seekable.start(i) && seconds <= v.seekable.end(i)) {
                        // fastSeek rounds to a keyframe. Preserve the fractional
                        // media time and leave pause, rate and volume untouched.
                        v.currentTime = seconds;
                        current.last = sample(current);
                        return true;
                    }
                }
                return false;
            }
            current.last = sample(current);
        }
        if (token) return false;
        const result = {now:choice ? current.last : null, old:previous || (choice ? null : current?.last)};
        previous = null;
        if (current && !current.v.isConnected) current = null;
        return result;
    };
    // NavigationStarting is too late to submit another script to the old
    // document. The host may await one final sample from this document.
    window[slot].onExit = () => new Promise(resolve => {
        exit = resolve;
        addEventListener('pagehide', () => resolve(window[slot]()), {...listener, once:true});
    });
    window[slot].stop = () => {
        events.abort();
        exit?.(null);
        delete window[slot];
    };
    return window[slot]();
})()
