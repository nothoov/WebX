// Run via Audio.ps1. Only the media source is substituted. WebView2 renders
// the same gain, filter and wave shaping nodes used by real players.
(async function testAudio(makeBooster) {
    function check(ok, label) {
        if (!ok) throw Error(label);
    }
    function fixture(...players) {
        const doc = new EventTarget();
        doc.querySelectorAll = () => players;
        return doc;
    }
    const media = {currentSrc:'data:audio/wav,', readyState:4, crossOrigin:null};
    for (const props of [{mediaKeys:{}}, {srcObject:{}}, {currentSrc:'https://another.test/audio'}]) {
        let touched = false;
        const boost = makeBooster(new EventTarget(), fixture({...media, ...props}), function() { touched = true; });
        check(boost(200) === 1 && !touched, 'Unsupported media must remain direct');
    }

    async function measure(hz, amplitude, volume, bands, reset, delayMs = 0) {
        const offline = new OfflineAudioContext(1, delayMs ? 57600 : 19200, 48000);
        const signal = offline.createBuffer(1, offline.length, offline.sampleRate);
        const samples = signal.getChannelData(0);
        for (let i=0; i<samples.length; i++)
            samples[i] = amplitude * Math.sin(2 * Math.PI * hz * i / offline.sampleRate);
        if (delayMs) samples[0] = amplitude;
        let connections = 0;
        Object.defineProperty(offline, 'state', {value:'running'});
        offline.createMediaElementSource = () => {
            ++connections;
            const source = offline.createBufferSource();
            source.buffer = signal;
            source.start();
            return source;
        };
        const boost = makeBooster(new EventTarget(), fixture(media), function() { return offline; });
        check(boost(volume, bands, delayMs) === 0, 'Routing');
        if (reset !== undefined) {
            offline.suspend(0.15).then(() => {
                boost(reset, null);
                return offline.resume();
            });
        }
        const audio = await offline.startRendering();
        check(connections === 1, 'Only one source per element');
        if (delayMs) {
            const output = audio.getChannelData(0);
            check(output[0] === 0 && output[delayMs * 48] === amplitude, 'Delay ' + delayMs + ' ms');
            return;
        }
        const tail = audio.getChannelData(0).subarray(volume === 0 ? 0 : -4800);
        let energy = 0, peak = 0;
        for (const x of tail) {
            energy += x * x;
            peak = Math.max(peak, Math.abs(x));
        }
        return {gain:Math.sqrt(2 * energy / tail.length) / amplitude, peak};
    }

    for (const [i,hz] of [60,250,1000,4000,12000].entries()) {
        const bands = [0,0,0,0,0];
        bands[i] = i % 2 ? -12 : 12;
        const {gain} = await measure(hz, 0.05, 100, bands);
        const db = 20 * Math.log10(gain);
        check(Math.abs(db - bands[i]) < 0.1, hz + ' Hz measured ' + db + ' dB');
    }
    const loud = [12,12,12,12,12];
    const {peak} = await measure(1000, 1, 300, loud);
    check(peak > 0.9 && peak < 1, 'Peak protection');
    check(Math.abs((await measure(1000, 0.1, 300)).gain - 3) < 0.001, 'Quiet samples receive full gain');
    check(Math.abs((await measure(1000, 1, 300, loud, 100)).gain - 1) < 0.0001, 'Unity bypass');
    check((await measure(1000, 1, 300, loud, 0)).peak === 0, 'Mute reaches silence');
    check((await measure(1000, 1, 0, loud)).peak === 0, 'Muted from first sample');
    await measure(0, 0.5, 100, null, undefined, 125);
    await measure(0, 0.5, 100, null, undefined, 1000);
    return 'OK';
})
