'use strict';

// Run with node Tests/AddressMatches.cjs. Load WebX's actual matching and
// display functions with inert event targets and an in-memory browsing list.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const events = {addEventListener() {}};
const element = () => ({...events, style: {}, setAttribute() {}});
const github = 'https://github.com/';
const visit = (title, url) => ({title, url});
const visits = [
    visit('GitHub dashboard', github),
    visit('Recent notes', 'https://example.org/notes'),
    visit('Older duplicate', github),
    ...Array.from({length: 6}, (_, i) => visit('Page ' + i, 'https://example.org/' + i))
];
const env = vm.createContext({
    URL, $: element,
    document: {...events, body: {append() {}}, createElement: element},
    window: {...events, chrome: {webview: events}},
    active: {id: 1}, state: {tabs: []}, prefs: {saveHistory: true},
    historyLog: visits,
    bookmarks: [visit('Saved notes', 'https://example.org/notes'), visit('Recipes', 'https://recipes.test/')],
    shortcuts: [['GitHub', github], ['Gmail', 'https://mail.google.com/']]
});
for (const file of ['context.js', 'addressbar.js']) {
    vm.runInContext(fs.readFileSync(path.join(__dirname, '../UI', file), 'utf8'), env, {filename: file});
}
const matches = env.localAddressMatches;
const urls = (query, limit) => Array.from(matches(query, limit), item => item.url);
const labels = query => Array.from(matches(query), item => item.label);

assert.deepEqual(urls(''), [github, 'https://example.org/notes', 'https://example.org/0',
    'https://example.org/1', 'https://example.org/2']);
assert.deepEqual(labels('   '), Array(5).fill('History'));
assert.deepEqual(urls('', 1), [github]);
assert.equal(matches('example', 2).length, 2);
assert.equal(matches('', 0).length, 0);
assert.deepEqual(labels('  GitHuB  '), ['History']);
assert.equal(matches('github')[0].title, 'GitHub dashboard');
assert.deepEqual(labels('notes'), ['History']);
assert.deepEqual(labels('recipes'), ['Bookmark']);
assert.deepEqual(labels('gmail'), ['Shortcut']);
assert.deepEqual(urls('@gh github'), []);

env.state.tabs = [
    {id: 1, url: 'https://current.test/'},
    {id: 2, url: github},
    {id: 3, url: 'https://hidden.test/', hidden: true}
];
assert.deepEqual(labels('github'), ['Switch tab']);
assert.equal(matches('github')[0].tab, 2);
assert.equal(matches('')[0].label, 'History');
assert.deepEqual(urls('hidden.test'), []);
assert.deepEqual(urls('current.test'), []);
env.historyLog = [visit('Local file', 'file:///test'), visit('Credentials', 'https://user@example.org/')];
assert.deepEqual(urls(''), []);
env.historyLog = [];
assert.deepEqual(urls(''), []);
env.historyLog = visits;
const often={...visit('Frequent','https://example.org/often'),visits:7};
env.historyLog=[...visits, often];
assert.equal(matches('example')[0].url, often.url);
assert.equal(matches('')[0].url, github);
env.historyLog=visits;
env.prefs.saveHistory = false;
assert.deepEqual(urls(''), []);
assert.deepEqual(urls('recent notes'), []);
assert.deepEqual(labels('notes'), ['Bookmark']);
env.prefs.saveHistory = true;
for (const [target, key] of [[env.active, 'hidden'], [env.state, 'privateWindow']]) {
    target[key] = true;
    for (const query of ['', 'github', 'recent notes', 'gmail', 'recipes']) assert.deepEqual(urls(query), []);
    target[key] = false;
}
console.log('Passed local address matching, history priority, limits and privacy checks.');
