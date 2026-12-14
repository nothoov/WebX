(function (percent, bands, milliseconds) {
    'use strict';
    const key = Symbol.for('WebX.mediaGain');
    if (typeof window[key] === 'function') return window[key](percent, bands, milliseconds);
    if (percent === 100 && !bands?.some(Boolean) && !milliseconds) return 0;

    // Each element can only be bound once. All players in this document
    // share one graph, including a clean path for ordinary volume changes.
    const wired = new WeakSet();
    let context, source, input, dry, wet, drive, filters = [];
    let level, eq, watching = false, status = 0;
    let delayMs, taps, appliedDelay = 0;

    function addBoost() {
        // WaveShaper clamps its input at ±1. Scale down by four, then restore
        // quiet samples exactly and round off peaks without lookahead delay.
        drive = context.createGain();
        drive.gain.value = level / 4;
        const ceiling = context.createWaveShaper();
        ceiling.curve = Float32Array.from({length:4097}, (_, i) => {
            const x = (i - 2048) / 512;
            if (Math.abs(x) <= 0.8) return x;
            return Math.sign(x) * (0.8 + 0.19 * Math.tanh((Math.abs(x) - 0.8) / 0.19));
        });
        wet = context.createGain();
        wet.gain.value = 0;
        input.connect(drive).connect(ceiling).connect(wet).connect(context.destination);
    }

    function addEqualizer() {
        let last = input;
        for (const hz of [60, 250, 1000, 4000, 12000]) {
            const filter = context.createBiquadFilter();
            filter.type = 'peaking';
            filter.frequency.value = Math.min(hz, context.sampleRate * 0.45);
            filter.Q.value = 0.9;
            filters.push(filter);
            last = last.connect(filter);
        }
        last.connect(drive);
        input.disconnect(drive);
    }

    function ramp(param, value, now, duration = 0.025) {
        const from = param.value;
        param.cancelScheduledValues(now);
        param.setValueAtTime(from, now);
        param.linearRampToValueAtTime(value, now + duration);
    }

    function adjustDelay(now, initial) {
        // Crossfade between fixed delays. Sweeping a live delayTime would
        // change pitch. Allocate the buffers only when a delay is requested.
        if (!taps) {
            taps = [1, 0].map(volume => {
                const delay = context.createDelay(1);
                const mix = context.createGain();
                mix.gain.value = volume;
                source.connect(delay).connect(mix).connect(input);
                return {delay, mix};
            });
            source.disconnect(input);
        }
        appliedDelay = delayMs;
        if (initial) {
            taps[0].delay.delayTime.value = delayMs / 1000;
            return;
        }
        taps[1].delay.delayTime.setValueAtTime(delayMs / 1000, now);
        ramp(taps[0].mix.gain, 0, now, 0.012);
        ramp(taps[1].mix.gain, 1, now, 0.012);
        taps.reverse();
        if (!delayMs) setTimeout(() => {
            if (!taps || delayMs || taps[1].mix.gain.value !== 0) return;
            source.connect(input);
            for (const tap of taps) {
                source.disconnect(tap.delay);
                tap.mix.disconnect();
            }
            taps = null;
        }, 80);
    }

    function adjust(initial = false) {
        const process = level > 1 || !!eq;
        if (process && !wet) addBoost();
        if (eq && !filters.length) addEqualizer();
        const now = context.currentTime;
        if (appliedDelay !== delayMs) adjustDelay(now, initial);
        ramp(dry.gain, process ? 0 : level, now);
        if (!wet) return;
        ramp(wet.gain, process ? 1 : 0, now);
        if (process) ramp(drive.gain, level / 4, now);
        filters.forEach((filter, i) => ramp(filter.gain, eq ? eq[i] : 0, now));
        if (!process) setTimeout(() => {
            // Retire the effects only after the crossfade finishes.
            if (!wet || level > 1 || eq || wet.gain.value !== 0) return;
            input.disconnect(filters[0] || drive);
            wet.disconnect();
            filters = [];
            wet = drive = null;
        }, 80);
    }

    function route(media) {
        if (!watching || wired.has(media) || !media.readyState || media.error) return 0;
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
                source = context.createGain();
                input = context.createGain();
                dry = context.createGain();
                dry.gain.value = Math.min(level, 1);
                source.connect(input).connect(dry).connect(context.destination);
                adjust(true);
                context.onstatechange = () => { if (context.state === 'running') scan(); };
            }
            // A suspended AudioContext would silence a playing video.
            if (context.state !== 'running') {
                resume();
                return navigator.userActivation.hasBeenActive ? 0 : 2;
            }
            context.createMediaElementSource(media).connect(source);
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
        status = 0;
        if (watching) {
            for (const media of document.querySelectorAll('audio,video'))
                status = Math.max(status, route(media));
        }
        return status;
    }
    function onMedia(e) {
        if (e.target instanceof HTMLMediaElement) status = Math.max(status, route(e.target));
    }
    const resources = new PerformanceObserver(list => {
        if (list.getEntries().some(r => r.initiatorType === 'video' || r.initiatorType === 'audio')) scan();
    });
    // Play and metadata events cover dynamically inserted players without a
    // document-wide observer running on every subtitle or clock update.
    function update(value, bands, milliseconds = 0) {
        level = value / 100;
        eq = bands?.some(Boolean) ? bands : null;
        delayMs = milliseconds;
        if (context) adjust();
        const active = level !== 1 || !!eq || delayMs > 0;
        if (watching === active) return status;
        watching = active;
        for (const event of ['loadedmetadata','playing'])
            if (watching) document.addEventListener(event, onMedia, true);
            else document.removeEventListener(event, onMedia, true);
        if (watching) resources.observe({type:'resource'});
        else resources.disconnect();
        return scan();
    }
    Object.defineProperty(update, 'connected', {value: media => wired.has(media)});
    Object.defineProperty(window, key, {value:update});
    document.addEventListener('pointerdown', resume, true);
    document.addEventListener('keydown', resume, true);
    window.addEventListener('pagehide', e => {
        if (!e.persisted && context) context.close().catch(() => {});
    });
    return update(percent, bands, milliseconds);
})
