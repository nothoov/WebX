(function inspectVideo(index) {
    'use strict';
    const videos = document.querySelectorAll('video');
    // A short seek asks the player's decoder to realign its media clocks.
    // Do this only on explicit request, on a single running, seekable video.
    if (index >= 0) {
        const v = videos[index];
        if (!v || v.paused || v.seeking || v.ended || v.srcObject || v.error) return false;
        const t = v.currentTime;
        try {
            for (let i = 0; i < v.seekable.length; ++i) {
                const start = v.seekable.start(i);
                if (start < t && t <= v.seekable.end(i)) {
                    v.currentTime = Math.max(start, t - 0.08);
                    return true;
                }
            }
        } catch {}
        return false;
    }

    let best = null;
    const connected = window[Symbol.for('WebX.mediaGain')]?.connected;
    videos.forEach((v,i) => {
        if (!v.videoWidth || !v.videoHeight || v.error || v.ended) return;
        const rect = v.getBoundingClientRect();
        const area = Math.min(1e8, Math.round(rect.width * rect.height));
        const playing = !v.paused;
        const audible = !v.muted && v.volume > 0;
        const score = area + (playing ? 800000000 : 0) + (audible ? 200000000 : 0) +
            (document.fullscreenElement?.contains(v) ? 400000000 : 0);
        if (best && score <= best.score) return;
        const q = v.getVideoPlaybackQuality?.();
        best = {index:i, score, playing, width:v.videoWidth, height:v.videoHeight,
            dropped:q?.droppedVideoFrames ?? -1, total:q?.totalVideoFrames ?? -1,
            routed:typeof connected === 'function' && connected(v) === true};
    });
    return best;
})
