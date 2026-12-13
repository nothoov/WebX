'use strict';

const siteDefaults = [
    {name:'GitHub', keyword:'@gh', url:'https://github.com/search?q=%s'},
    {name:'YouTube', keyword:'@yt', url:'https://www.youtube.com/results?search_query=%s'},
    {name:'Wikipedia', keyword:'@wiki', url:'https://en.wikipedia.org/wiki/Special:Search?search=%s'}
];

function validSiteTemplate(url) {
    // A search term may occur in the path, query, or fragment, never in the authority.
    if (typeof url !== 'string' || url.length > 4096 || url.split('%s').length !== 2 ||
        /[\s\\<>"\p{Cc}\p{Cf}]|%(?!s|[A-Fa-f\d]{2})/u.test(url) ||
        !/^https?:\/\/[^/?#@%]+[/?#]/i.test(url)) return false;
    try {
        const parsed = new URL(url);
        return !!parsed.hostname && !parsed.username && !parsed.password &&
            parsed.href.includes('%s');
    } catch { return false; }
}

function siteSearches() {
    const values = read('siteSearch', siteDefaults);
    if (!Array.isArray(values)) return siteDefaults.slice();
    return values.filter(site => typeof site?.name === 'string' && !!site.name.trim() && site.name.length <= 60 &&
        typeof site.keyword === 'string' && /^@[a-z0-9_-]{1,24}$/.test(site.keyword) &&
        validSiteTemplate(site.url));
}

function expandSiteSearch(text) {
    const match = /^(@[a-z0-9_-]{1,24})\s+(.+)$/i.exec(text.trim());
    if (!match) return text;
    const site = siteSearches().find(s => s.keyword === match[1].toLowerCase());
    if (!site) return text;
    const query = encodeURIComponent(match[2].toWellFormed())
        .replace(/[!'()*]/g, c => '%' + c.charCodeAt(0).toString(16).toUpperCase());
    return site.url.replace('%s', query);
}

function drawSearchSettings(box) {
    const sites = siteSearches();
    const example = sites[0]?.keyword;
    box.innerHTML = `
        <label for="default-engine">Default search engine</label>
        <select id="default-engine">${providers.map(p => `<option ${p === prefs.engine ? 'selected' : ''}>${esc(p)}</option>`).join('')}</select>
        <hr><h3>Site search</h3>
        <p>${example ? `Type a shortcut followed by your search terms in either search bar. Try <b>${esc(example)} music</b>.` : 'Add a shortcut to search a site directly from either search bar.'}</p>
        ${sites.map((s, i) => `<div class="record">
            <button class="item" data-site="${i}" title="Edit ${esc(s.name)}">
                ${icon('Search')}<span class="ell" dir="auto">${esc(s.name)}<small dir="ltr">${esc(s.keyword)} · ${esc(new URL(s.url).host)}</small></span>
                ${icon('Pencil')}
            </button>
        </div>`).join('')}
        ${item('Plus', 'Add site search', 'id="add-site"')}
        <hr>${item('Settings', 'All settings', 'data-pane="settings"')}`;

    $('default-engine').onchange = e => change('engine', e.target.value);
    $('add-site').onclick = () => editSite(-1);
    box.querySelectorAll('[data-site]').forEach(button => {
        button.onclick = () => editSite(Number(button.dataset.site));
    });

    function editSite(index) {
        const site = sites[index] || {name:'', keyword:'', url:''};
        box.innerHTML = `
            <h3>${index < 0 ? 'Add site search' : 'Edit site search'}</h3>
            <form id="site-form" autocomplete="off">
                <label for="site-name">Name</label>
                <input class="field" id="site-name" maxlength="60" value="${esc(site.name)}" placeholder="Example" required>
                <label for="site-keyword">Shortcut</label>
                <input class="field" id="site-keyword" maxlength="25" value="${esc(site.keyword)}" placeholder="@example" spellcheck="false" required>
                <label for="site-template">Search URL</label>
                <input class="field" id="site-template" maxlength="4096" value="${esc(site.url)}" placeholder="https://example.com/search?q=%s" spellcheck="false" required>
                <p>Replace the search terms in the URL with <b>%s</b>.</p>
                <p id="site-error" role="alert"></p>
                <button type="submit" class="primary">Save site search</button>
                <button type="button" class="secondary" id="cancel-site">Cancel</button>
            </form>
            ${index >= 0 ? '<hr><button class="secondary" id="remove-site">Remove site search</button>' : ''}`;
        box.scrollTop = 0;
        $('site-name').focus();
        const back = () => { drawSearchSettings(box); box.scrollTop = 0; };
        $('cancel-site').onclick = back;
        if (index >= 0) $('remove-site').onclick = () => {
            sites.splice(index, 1);
            save('siteSearch', sites);
            back();
        };
        $('site-form').onsubmit = e => {
            e.preventDefault();
            const name = $('site-name').value.trim();
            const keyword = '@' + $('site-keyword').value.trim().toLowerCase().replace(/^@/, '');
            const url = $('site-template').value.trim();
            const fail = (field, message) => {
                $('site-error').textContent = message;
                $(field).focus();
            };
            if (!name) return fail('site-name', 'Enter a name.');
            if (!/^@[a-z0-9_-]{1,24}$/.test(keyword))
                return fail('site-keyword', 'Use up to 24 letters, numbers, hyphens or underscores after @.');
            if (sites.some((s, i) => i !== index && s.keyword === keyword))
                return fail('site-keyword', 'This shortcut is already in use.');
            if (!validSiteTemplate(url))
                return fail('site-template', 'Use an HTTP or HTTPS address with one %s after the host and no sign-in details.');
            sites[index < 0 ? sites.length : index] = {name, keyword, url};
            save('siteSearch', sites);
            back();
        };
    }
}
