(function (percent) {
    'use strict';
    const key = Symbol.for('WebX.mediaGain');
    if (typeof window[key] === 'function') return window[key](percent);
    if (percent === 100) return 0;

    // A media element can only be bound once. Keep one output per document
    // and reuse it at unity when the slider is reset.
    const wired = new WeakSet();
    let context, gain, level = 1, watching = false;
    function route(media) {
        if (level === 1 || wired.has(media) || !media.readyState || media.error) return 0;
        if (media.srcObject || media.mediaKeys || !media.currentSrc) return 1;
        try {
            const url = new URL(media.currentSrc);
            if (url.protocol !== 'data:' && !(url.protocol === 'blob:' && url.origin === self.origin)) {
                // currentSrc alone cannot detect redirects to an opaque resource.
                // Without affirmative CORS or resource timing evidence, leave playback alone.
                if (media.crossOrigin === null) {
                    if (url.origin !== self.origin || url.origin === 'null') return 1;
                    const entry = performance.getEntriesByName(url.href, 'resource')
                        .findLast(r => r.initiatorType === media.localName);
                    if (!entry || !entry.responseStatus) return 1;
                }
            }
            if (!context) {
                context = new AudioContext({latencyHint:'interactive'});
                gain = context.createGain();
                gain.gain.value = level;
                gain.connect(context.destination);
                context.onstatechange = () => { if (context.state === 'running') scan(); };
            }
            // A suspended AudioContext would silence a playing video.
            if (context.state !== 'running') {
                resume();
                return navigator.userActivation.hasBeenActive ? 0 : 2;
            }
            context.createMediaElementSource(media).connect(gain);
            wired.add(media);
            return 0;
        } catch {
            // The site's own Web Audio graph may already own this element.
            return 1;
        }
    }
    function resume() {
        if (context && context.state === 'suspended') context.resume().catch(() => {});
    }
    function scan() {
        let status = 0;
        if (level !== 1) {
            for (const media of document.querySelectorAll('audio,video'))
                status = Math.max(status, route(media));
        }
        return status;
    }
    function onMedia(e) {
        if (e.target instanceof HTMLMediaElement) route(e.target);
    }
    const resources = new PerformanceObserver(list => {
        if (list.getEntries().some(r => r.initiatorType === 'video' || r.initiatorType === 'audio')) scan();
    });
    // Play and metadata events cover dynamically inserted players without a
    // document-wide observer running on every subtitle or clock update.
    function update(value) {
        level = value / 100;
        if (gain) gain.gain.setTargetAtTime(level, context.currentTime, 0.012);
        if (watching !== (level !== 1)) {
            watching = level !== 1;
            for (const event of ['loadedmetadata','playing'])
                if (watching) document.addEventListener(event, onMedia, true);
                else document.removeEventListener(event, onMedia, true);
            if (watching) {
                resources.observe({type:'resource'});
            } else {
                resources.disconnect();
            }
        }
        return scan();
    }
    Object.defineProperty(update, 'connected', {value: media => wired.has(media)});
    Object.defineProperty(window, key, {value:update});
    document.addEventListener('pointerdown', resume, true);
    document.addEventListener('keydown', resume, true);
    window.addEventListener('pagehide', e => {
        if (!e.persisted && context) context.close().catch(() => {});
    });
    return update(percent);
})
