// Offline maintainer tool for WebX Guard. It parses pinned source as data.
// No resource modules are imported or evaluated. See README.md for the inputs.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { gzipSync, gunzipSync } = require('node:zlib');
const assert = require('node:assert/strict');
const read = file => fs.readFileSync(path.join(__dirname, file));
const inputs = JSON.parse(gunzipSync(read('inputs.json.gz')));
const manifest = JSON.parse(read('upstream.json'));
const source = name => Buffer.from(inputs[name], 'base64');
const text = name => source(name).toString('utf8');
assert.deepEqual(Object.keys(inputs), Object.keys(manifest));
for (const [name, spec] of Object.entries(manifest)) {
    assert.equal(createHash('sha256').update(source(name)).digest('hex'), spec.sha256, name);
}
function emit(name, data) {
    if (process.argv.includes('--verify')) {
        assert.equal(gunzipSync(read(name)).toString('utf8'), data, name);
    } else {
        fs.writeFileSync(path.join(__dirname, name), gzipSync(data, { level: 9 }));
    }
}

const resources = [];
const names = new Set();
function add(r) {
    for (const n of [r.name, ...r.aliases]) {
        assert(!names.has(n), 'Duplicate resource ' + n);
        names.add(n);
    }
    resources.push(r);
}
const mime = { gif:'image/gif', png:'image/png', js:'application/javascript',
    mp3:'audio/mp3', mp4:'video/mp4', txt:'text/plain', html:'text/html',
    xml:'text/xml', css:'text/css', json:'application/json', empty:'text/plain' };
const quoted = s => [...s.matchAll(/'([^']+)'/g)].map(m => m[1]);
const redirects = text('src/js/redirect-resources.js');
const excluded = new Set(['click2load.html', 'transcend-reject.js', 'fundingchoices-reject.js',
    'adthrive_abd.js', 'freestar_pubfig.js']);
for (const [, name, body] of redirects.matchAll(/^    \[ '([^']+)', \{([\s\S]*?)^    \} \],/gm)) {
    if (/requiresTrust:\s*true/.test(body) || excluded.has(name)) continue;
    const aliases = quoted(body.match(/\balias:\s*(\[[^\]]*\]|'[^']*')/)?.[1] || '');
    const type = mime[name.split('.').pop()];
    assert(type, name);
    const content = inputs['src/web_accessible_resources/' + name];
    assert.equal(typeof content, 'string', name);
    add({ name, aliases, kind: { mime: type }, content });
}

// uBO uses two static registration forms. Keep linked helpers as dependency
// resources so adblock-rust emits their definitions only once per document.
const functions = new Map(), registrations = new Map(), symbols = new Map();
for (const file of Object.keys(inputs).filter(f => /^src\/js\/.+\.js$/.test(f))) {
    const src = text(file);
    for (const m of src.matchAll(/^(?:export )?((?:function|class) (\w+)\b[\s\S]*?^\})/gm)) {
        assert(!functions.has(m[2]), 'Duplicate declaration ' + m[2]);
        functions.set(m[2], m[1]);
    }
    for (const [, key, body] of src.matchAll(/^(?:registerScriptlet\((\w+)\s*, |builtinScriptlets\.push\()\{([\s\S]*?)^\}\);/gm)) {
        const symbol = key || body.match(/\bfn:\s*(\w+)/)[1];
        const name = body.match(/\bname:\s*'([^']+)'/)[1];
        const aliases = quoted(body.match(/\baliases:\s*\[([^\]]*)\]/)?.[1] || '');
        const deps = body.match(/\bdependencies:\s*\[([^\]]*)\]/)?.[1] || '';
        const dependencies = deps.split(',').map(s => s.trim().replaceAll("'", '')).filter(Boolean);
        const requiresTrust = /\brequiresTrust:\s*true/.test(body) || name.startsWith('trusted-');
        assert(!registrations.has(name), 'Duplicate metadata ' + name);
        registrations.set(name, { symbol, aliases, dependencies, requiresTrust });
        symbols.set(symbol, name);
    }
}
const trusted = new Set(['trusted-replace-fetch-response.js', 'trusted-replace-xhr-response.js']);
function include(name) {
    if (names.has(name)) return;
    const { symbol, aliases, dependencies, requiresTrust } = registrations.get(name);
    const code = functions.get(symbol);
    assert(code, symbol);
    assert.equal(requiresTrust, trusted.has(name), name);
    const deps = dependencies.map(d => symbols.get(d) || d);
    for (const dep of deps) include(dep);
    const kind = name.endsWith('.fn') ? { mime:'fn/javascript' } : 'template';
    add({ name, aliases, dependencies: deps, kind, permission: requiresTrust ? 1 : 0,
        content: Buffer.from(code).toString('base64') });
}
// Exclude cookie and storage writers, automatic clicks and arbitrary code,
// navigation or user-agent changes. No filter is fetched at browser startup.
const allowed = [
    'abort-current-script', 'abort-on-property-read', 'abort-on-property-write',
    'abort-on-stack-trace', 'adjust-setInterval', 'adjust-setTimeout',
    'json-prune', 'json-prune-fetch-response', 'json-prune-xhr-response',
    'json-edit-fetch-response', 'json-edit-xhr-response', 'json-edit',
    'prevent-addEventListener', 'prevent-fetch', 'prevent-xhr', 'prevent-window-open',
    'prevent-setInterval', 'prevent-setTimeout', 'prevent-requestAnimationFrame',
    'remove-attr', 'remove-class', 'remove-node-text', 'set-constant', 'noeval-if',
    'call-nothrow', 'prevent-bab', 'prevent-innerHTML', 'prevent-refresh',
];
for (const key of allowed) include(key + '.js');
for (const name of trusted) include(name);
const scriptlets = new Set(resources.filter(r => r.kind === 'template' && !r.permission)
    .flatMap(r => [r.name, ...r.aliases]).map(s => s.replace(/\.js$/, '')));

// The Chromium desktop capabilities available to the bundled filter lists.
// Includes are supplied individually by the manifest, never loaded from URLs.
const capabilities = { env_chromium:true, env_firefox:false, env_mobile:false,
    env_safari:false, env_mv3:false, cap_html_filtering:false, cap_ipaddress:false,
    ext_ubol:false, ext_devbuild:false };
const normal = new Set(), special = new Set();
for (const file of Object.keys(inputs).filter(f => f.startsWith('lists/'))) {
    const stack = [];
    for (const raw of text(file).split(/\r?\n/)) {
        const line = raw.trim();
        if (line.startsWith('!#if ')) {
            const flag = line.slice(5).trim();
            const key = flag.replace(/^!/, '');
            assert(Object.hasOwn(capabilities, key), 'Unknown filter capability ' + key);
            stack.push(capabilities[key] !== flag.startsWith('!'));
        } else if (line === '!#else') {
            assert(stack.length);
            stack.push(!stack.pop());
        } else if (line === '!#endif') {
            assert(stack.length);
            stack.pop();
        } else if (!stack.includes(false) && line && !line.startsWith('!') && !line.startsWith('[Adblock')) {
            // Allow only literal key replacements. Broad text patterns can
            // consume playback metadata between two ad fields. Desktop XHR
            // uses json-prune-xhr-response to remove specific keys instead.
            if (file === 'lists/filters.txt' &&
                /^(?:www\.youtube\.com##\+js\(trusted-rpfr|tv\.youtube\.com##\+js\(trusted-replace-xhr-response), '"ad(?:Placements|Slots)"', '"no_ads"', /.test(line)) {
                special.add(line);
                continue;
            }
            if (file === 'lists/quick-fixes.txt' &&
                line === `www.youtube.com##+js(trusted-rpfr, '"adSlots"', '"no_ads"', /get_watch?)`) {
                special.add(line);
                continue;
            }
            const script = line.match(/##\+js\(([^,)]+)/);
            if (script) {
                if (!scriptlets.has(script[1].trim())) continue;
                const targets = line.split('##')[0].split(',');
                if (!targets.some(d => /^[\w-]+\.[\w.*-]+$/.test(d))) continue;
                if (targets.includes('*') || /userAgent|attestationRequest|document\.cookie/.test(line)) continue;
            }
            normal.add(line);
        }
    }
    assert.equal(stack.length, 0, 'Unbalanced directives in ' + file);
}
assert.equal(special.size, 4, 'Review trusted rules before refreshing');
assert([...normal].some(rule => rule.startsWith('www.youtube.com##+js(json-prune-xhr-response, adPlacements adSlots ')));
const trustedText = [...special].join('\n') + '\n';
assert.equal(createHash('sha256').update(trustedText).digest('hex'),
    '4483c4f5208a6f41f7a5c7cc1cf1e78db0843602dbdc2127940c5bd04c4adda1',
    'Review all trusted rules before updating their pinned hash');
assert(normal.size > 100000);
assert(normal.has('m.youtube.com,music.youtube.com,tv.youtube.com,www.youtube.com,youtubekids.com,youtube-nocookie.com##+js(set, ytInitialPlayerResponse.adSlots, undefined)'));
assert(names.has('noopjs') && names.has('set.js') && names.has('trusted-rpfr.js'));
emit('filters.txt.gz', [...normal].join('\n') + '\n');
emit('trusted.txt.gz', trustedText);
emit('resources.json.gz', JSON.stringify(resources));
console.log(normal.size, 'ordinary rules,', special.size, 'trusted rules,', resources.length, 'resources');
