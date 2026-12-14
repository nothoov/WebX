// Install before the first player response is assigned. The native engine
// supplies the page scriptlets separately. This covers the other response
// formats that reach WebView2, including prefetched playlist entries.
((origins, embedder) => {
    'use strict';
    if (!origins.includes(location.origin)) return;
    if (embedder) {
        const chain = location.ancestorOrigins;
        if (window === top || !/^\/embed\//.test(location.pathname) ||
            !chain?.length || chain[chain.length - 1] !== embedder) return;
    } else if (window !== top) return;

    let enabled = true;
    document.addEventListener('webx-player-stop', () => { enabled = false; });
    document.addEventListener('webx-player-start', () => { enabled = true; });
    const parse = JSON.parse, stringify = JSON.stringify;
    const own = Object.hasOwn, isArray = Array.isArray;
    const adKeys = ['adPlacements', 'adSlots', 'playerAds'];
    const adField = /adPlacements|adSlots|playerAds/;
    const prefix = /^(?:\uFEFF)?(?:\)\]\}'[ \t]*\r?\n)?\s*(?=[{\[])/;

    function prune(player) {
        if (!player || typeof player !== 'object') return false;
        let changed = false;
        for (const key of adKeys) {
            if (own(player, key) && Reflect.deleteProperty(player, key)) changed = true;
        }
        return changed;
    }

    // Follow only known player envelopes. Do not scan arbitrary properties of
    // watch pages, comments, unrelated API data or media manifests.
    function cleanEntry(entry, direct) {
        if (!entry || typeof entry !== 'object') return false;
        let changed = false;
        if (direct || (own(entry, 'videoDetails') && typeof entry.videoDetails?.videoId === 'string' &&
            (own(entry, 'streamingData') || own(entry, 'playabilityStatus')))) changed = prune(entry);
        if (own(entry, 'playerResponse')) changed = prune(entry.playerResponse) || changed;
        if (own(entry, 'response')) changed = prune(entry.response?.playerResponse) || changed;
        if (own(entry, 'endpoint') || own(entry, 'watchEndpoint')) {
            const watch = entry.endpoint?.watchEndpoint || entry.watchEndpoint;
            changed = prune(watch?.unserializedPrefetchData?.playerResponse) || changed;
        }
        if (own(entry, 'player') || own(entry, 'args')) {
            const args = entry.player?.args || entry.args;
            if (args && typeof args === 'object') {
                changed = prune(args.raw_player_response) || changed;
                if (typeof args.player_response === 'string') {
                    const filtered = cleanText(args.player_response, 'serialized');
                    if (filtered !== args.player_response) {
                        args.player_response = filtered;
                        changed = true;
                    }
                }
            }
        }
        return changed;
    }
    function clean(value, direct) {
        if (!enabled || !value || typeof value !== 'object') return false;
        try {
            if (!isArray(value)) return cleanEntry(value, direct);
            let changed = false;
            for (let i = 0; i < Math.min(value.length, 64); i++)
                changed = cleanEntry(value[i], false) || changed;
            return changed;
        } catch { return false; }
    }
    function cleanText(text, target) {
        if (!enabled || typeof text !== 'string' || text.length > 8 * 1024 * 1024 || !adField.test(text)) return text;
        const header = prefix.exec(text);
        if (!header) return text;
        try {
            const value = parse(text.slice(header[0].length));
            // Embedded player_response is a single player, never another envelope.
            if (target === 'serialized' ? prune(value) : clean(value, target === 'player'))
                return header[0] + stringify(value);
        } catch { /* Partial, non-JSON or streaming responses pass through. */ }
        return text;
    }
    function route(url) {
        if (!enabled || !url || !url.startsWith(location.origin + '/')) return '';
        const path = url.slice(location.origin.length).split(/[?#]/, 1)[0];
        if (path === '/youtubei/v1/player') return 'player';
        if (/^\/(?:playlist|watch|youtubei\/v1\/(?:get_watch|navigation\/resolve_url|next))$/.test(path))
            return 'envelope';
        return '';
    }

    JSON.parse = function parsePlayer(text, reviver) {
        const value = Reflect.apply(parse, this, arguments);
        if (enabled && typeof reviver !== 'function') clean(value, false);
        return value;
    };
    for (const method of ['json', 'text']) {
        const read = Response.prototype[method];
        Response.prototype[method] = function readPlayer() {
            const response = Reflect.apply(read, this, arguments);
            const target = route(this.url);
            if (!target) return response;
            return response.then(value => {
                if (method === 'text') return cleanText(value, target);
                clean(value, target === 'player');
                return value;
            });
        };
    }
    for (const key of ['response', 'responseText']) {
        const proto = XMLHttpRequest.prototype;
        const descriptor = Object.getOwnPropertyDescriptor(proto, key);
        if (!descriptor?.get || !descriptor.configurable) continue;
        const get = descriptor.get;
        Object.defineProperty(proto, key, { ...descriptor, get() {
            const value = Reflect.apply(get, this, []);
            if (!enabled || this.readyState !== 4) return value;
            const target = route(this.responseURL);
            if (target && typeof value === 'string') return cleanText(value, target);
            if (target && this.responseType === 'json') clean(value, target === 'player');
            return value;
        }});
    }
    for (const key of ['ytInitialPlayerResponse', 'ytInitialData']) {
        if (Object.getOwnPropertyDescriptor(window, key)) continue;
        let current;
        Object.defineProperty(window, key, { configurable:true, enumerable:true,
            get() { return current; },
            set(value) {
                clean(value, key === 'ytInitialPlayerResponse');
                current = value;
            }
        });
    }
})
