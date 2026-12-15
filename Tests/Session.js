'use strict';

// node Tests/Session.js. Drive the actual shell and recovery message handlers
// with synthetic tabs, in-memory storage and no browser or network connection.
const assert = require('node:assert/strict');
const test = require('node:test');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const scripts = ['bookmark-sync.js', 'context.js', 'shell.js', 'recovery.js'].map(filename =>
    new vm.Script(fs.readFileSync(path.join(__dirname, '../UI', filename), 'utf8'), {filename}));

const noop = () => {};
const tab = (id, url = 'https://tab.test/' + id, hidden = false) => ({id, url, hidden});
const blank = tab(1, '');
const links = [tab(1).url, tab(2).url];

function shell(stored = {}, prefs = {}) {
    const storage = new Map(Object.entries(stored).map(([key, value]) => [key, JSON.stringify(value)]));
    const handlers = [], messages = [];
    const webview = {
        addEventListener(type, fn) { if (type === 'message') handlers.push(fn); },
        postMessage(data) { messages.push(JSON.parse(JSON.stringify(data))); }
    };
    const element = () => ({
        dataset: {}, firstElementChild: {}, classList: {toggle: noop, contains: () => false},
        setAttribute: noop, addEventListener: noop, before: noop, blur: noop, querySelector: noop,
        getBoundingClientRect: () => ({top: 0, left: 0, right: 1000})
    });
    const env = vm.createContext({
        localStorage: {
            getItem: key => storage.get(key) ?? null,
            setItem: (key, value) => storage.set(key, value),
            removeItem: key => storage.delete(key)
        },
        document: {body: element(), getElementById: element, querySelector: element,
            querySelectorAll: () => [], addEventListener: noop},
        window: {chrome: {webview}, addEventListener: noop},
        setInterval: noop, setTimeout: noop, clearTimeout: noop, ResizeObserver: class { observe() {} },
        initialPrefs: {engine: 'Google', startup: 'resume', saveHistory: true, ...prefs},
        innerWidth: 1000, devicePixelRatio: 1, icons: {}, brands: {}, sections: new Map(), openingSection: '',
        combineVisits: () => [], currentAddress: () => '', updatePreferences: noop, drawSavedBar: noop,
        hideHomeMatches: noop, syncDownloads: noop, refreshUpdates: noop, syncZoom: noop,
        navigateSettings: () => false, expandSiteSearch: text => text
    });
    for (const script of scripts) script.runInContext(env);
    env.show = noop; // No menus to dismiss on a startup URL navigation.
    const emit = data => handlers.forEach(fn => fn({data}));
    return {
        emit, storage, change: env.changePreferences,
        render(tabs = [blank], active = tabs[0].id, flags = {}) {
            emit({kind: 'state', tabs, active, startup: true, ...flags});
        },
        offer(live = false) { emit({kind: 'recoveryOffer', count: 0, live}); },
        sent: cmd => messages.filter(m => m.cmd === cmd),
        read: key => JSON.parse(storage.get(key) ?? 'null')
    };
}

test('normal startup waits for recovery and resumes the selected regular tab', () => {
    const ui = shell({session: links, sessionIndex: 1});
    ui.render();
    assert.deepEqual(ui.sent('recovery'), [{cmd: 'recovery', field: 'probe'}]);
    assert.deepEqual(ui.sent('restore'), []);
    ui.offer();
    assert.deepEqual(ui.sent('restore'), [{cmd: 'restore', links, index: 1}]);
    ui.render();
    assert.equal(ui.sent('recovery').length, 1);
});

test('legacy URL arrays and invalid indices default to the first safe page', () => {
    for (const index of [undefined, -1, 2, 0.5, '1', {}]) {
        const ui = shell({session: [null, 'file:///ignored', ...links, 'https://test/' + 'x'.repeat(8192)],
            ...(index === undefined ? {} : {sessionIndex: index})});
        ui.render();
        ui.offer();
        assert.deepEqual(ui.sent('restore'), [{cmd: 'restore', links, index: 0}]);
    }
    const ui = shell({session: {links}});
    ui.render();
    ui.offer();
    assert.deepEqual(ui.sent('restore'), []);
});

test('switching between unchanged tabs updates the index, including duplicate URLs', () => {
    const ui = shell();
    const tabs = [tab(1), tab(3, 'https://private.test/', true), tab(2), tab(4, links[0]), tab(6, ''),
        tab(5, 'https://long.test/' + 'x'.repeat(8192))];
    ui.render();
    ui.render(tabs, 2);
    assert.deepEqual(ui.read('session'), [...links, links[0]]);
    assert.equal(ui.read('sessionIndex'), 1);
    ui.render(tabs, 4);
    assert.equal(ui.read('sessionIndex'), 2);
    ui.render(tabs, 3);
    assert.equal(ui.read('sessionIndex'), 2);
    assert.deepEqual(ui.read('session'), [...links, links[0]]);
});

test('a capped session includes the active page and restores its relative index', () => {
    const tabs = Array.from({length: 30}, (_, i) => tab(i + 1));
    const ui = shell();
    ui.render();
    ui.render(tabs, 30);
    const session = ui.read('session'), sessionIndex = ui.read('sessionIndex');
    assert.equal(session.length, 24);
    assert.equal(session[sessionIndex], tabs[29].url);
    const next = shell({session, sessionIndex});
    next.render();
    next.offer();
    assert.deepEqual(next.sent('restore'), [{cmd: 'restore', links: session, index: sessionIndex}]);
});

test('opening a blank or private tab preserves the last regular selection beyond tab 24', () => {
    const tabs = Array.from({length: 30}, (_, i) => tab(i + 1));
    for (const extra of [tab(31, ''), tab(31, 'https://private.test/', true)]) {
        const ui = shell();
        ui.render();
        ui.render(tabs, 30);
        ui.render([...tabs, extra], 31);
        const saved = ui.read('session');
        assert.equal(saved.length, 24);
        assert.equal(saved[ui.read('sessionIndex')], tabs[29].url);
    }
});

test('startup skips private, nonempty and non-startup windows, plus live and history-off sessions', () => {
    for (const [tabs, flags] of [[[blank], {startup: false}], [[blank], {privateWindow: true}],
        [[tab(1, '', true)], {}], [[tab(1)], {}], [[blank, tab(2)], {}]]) {
        const ui = shell({session: links});
        ui.render(tabs, 1, flags);
        assert.deepEqual(ui.sent('recovery'), []);
        assert.deepEqual(ui.sent('restore'), []);
    }
    for (const [prefs, live] of [[{saveHistory: false}, false], [{startup: 'new'}, false],
        [{startup: 'url', startUrl: links[1]}, false], [{}, true]]) {
        const ui = shell({session: links}, prefs);
        ui.render();
        ui.offer(live);
        assert.deepEqual(ui.sent('restore'), []);
        assert.deepEqual(ui.sent('navigate').map(m => m.url), prefs.startup === 'url' ? [links[1]] : []);
    }
});

test('private windows never overwrite a regular session', () => {
    const ui = shell({session: links, sessionIndex: 1});
    ui.render([blank], 1, {privateWindow: true});
    ui.render([tab(1, 'https://private.test/', true)], 1, {privateWindow: true});
    assert.deepEqual(ui.read('session'), links);
    assert.equal(ui.read('sessionIndex'), 1);
});

test('navigation cannot persist a new session when history or resume is off', () => {
    for (const prefs of [{saveHistory: false}, {startup: 'new'}]) {
        const ui = shell({}, prefs);
        ui.render();
        ui.render([tab(1), tab(2)], 2);
        ui.render([tab(1), tab(2)], 1);
        assert.equal(ui.storage.has('session'), false);
        assert.equal(ui.storage.has('sessionIndex'), false);
    }
});

test('pinning in place is saved, restores in order, and excludes private tabs', () => {
    const ui = shell();
    ui.render();
    ui.render([tab(1), tab(2)], 2);
    ui.render([{...tab(1), pinned: true}, tab(2)], 2);
    assert.equal(ui.read('sessionPins'), 1);
    ui.render([{...tab(1), pinned: true}, {...tab(3, 'https://private.test/', true), pinned: true}, tab(2)], 2);
    const session = ui.read('session'), sessionPins = ui.read('sessionPins'), sessionIndex = ui.read('sessionIndex');
    const next = shell({session, sessionPins, sessionIndex});
    next.render();
    next.offer();
    assert.deepEqual(next.sent('restore'), [{cmd: 'restore', links, index: 1, pinnedCount: 1}]);
    ui.render([tab(1), tab(2)], 2);
    assert.equal(ui.storage.has('sessionPins'), false);
});

test('a capped session keeps pinned tabs and the active page', () => {
    const tabs = Array.from({length: 30}, (_, i) => ({...tab(i+1), pinned: i < 2}));
    const ui = shell();
    ui.render();
    ui.render(tabs, 30);
    assert.equal(ui.read('sessionPins'), 2);
    assert.equal(ui.read('session').length, 24);
    assert.deepEqual(ui.read('session').slice(0, 2), links);
    assert.equal(ui.read('session')[ui.read('sessionIndex')], tabs[29].url);
});

test('history clearing, history opt-out and changing startup remove all session keys', () => {
    for (const clear of [ui => ui.emit({kind: 'cleared'}), ui => ui.emit({kind: 'recoveryCleared'}),
        ui => ui.change({saveHistory: false}), ui => ui.change({startup: 'new'})]) {
        const ui = shell({session: links, sessionIndex: 1, sessionPins: 1});
        ui.render();
        clear(ui);
        assert.equal(ui.storage.has('session'), false);
        assert.equal(ui.storage.has('sessionIndex'), false);
        assert.equal(ui.storage.has('sessionPins'), false);
    }
});
