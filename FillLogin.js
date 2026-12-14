(function(expected, automatic, username, secret) {
    'use strict';
    // Runs in the top frame's isolated world. First call checks the form without
    // login data. The second rechecks the live document before changing fields.
    const blocked = 'unavailable';
    const current = () => window === top && isSecureContext && location.origin === expected &&
        document.visibilityState === 'visible' && !document.prerendering && (!automatic || document.hasFocus());
    if (!current()) return blocked;
    const shown = el => el.isConnected && !el.matches(':disabled,[readonly]') && !el.closest('[hidden],[inert],[aria-hidden=true]') &&
        el.checkVisibility({opacityProperty:true, visibilityProperty:true}) &&
        el.getBoundingClientRect().width > 8 && el.getBoundingClientRect().height > 8;
    const passwords = [...document.querySelectorAll('input[type=password i]')].filter(shown);
    if (passwords.length !== 1) return blocked;
    const pass = passwords[0], form = pass.form;
    if (!form || !form.contains(pass) || pass.value || form.querySelector('[autocomplete~="new-password" i],[autocomplete~="one-time-code" i]')) return blocked;
    const attr = (el, name) => Element.prototype.getAttribute.call(el, name) || '';
    const inputs = [...form.querySelectorAll('input')].filter(el => el.form === form && shown(el));
    const users = inputs.filter(el => /^(text|email|tel)$/.test(el.type));
    if (users.length > 1 || inputs.filter(el => el.type === 'password').length !== 1) return blocked;
    const user = users[0];
    // A separate password step needs an explicit user choice. Never submit it.
    if (!user && (automatic || !pass.matches('[autocomplete~="current-password" i]'))) return blocked;
    if (user && !user.matches('input[autocomplete~="username" i],input[autocomplete~="email" i],input[type=email i]') &&
        !/user|login|email|account|identifier/i.test(user.name + ' ' + user.id)) return blocked;
    const submits = [...form.querySelectorAll('button,input')].filter(el => el.form === form && el.type === 'submit' && shown(el));
    const button = submits[0];
    if (submits.length !== 1) return blocked;
    const label = [button.textContent, attr(button,'aria-label'), button.value, button.id].join(' ');
    const signal = [form.id, attr(form,'name'), attr(form,'action'), location.pathname, label].join(' ');
    if (/sign[-_ ]?up|register|create[-_ ]?(?:account|user)|reset|new[-_ ]?password|forgot|change[-_ ]?password|delete[-_ ]?account/i.test(signal)) return blocked;
    if (automatic && !/log[-_ ]?(in|on)|sign[-_ ]?in/i.test(signal)) return blocked;
    if (!/log[-_ ]?(in|on)|sign[-_ ]?in/i.test(signal) && !pass.matches('[autocomplete~="current-password" i]')) return blocked;

    function valid() {
        if (!current() || (user && (!shown(user) || user.form !== form)) || !shown(pass) || !shown(button) ||
            pass.form !== form || button.form !== form || pass.type !== 'password' || button.type !== 'submit') return false;
        if (document.querySelector('base[target]') || button.hasAttribute('formaction') ||
            button.hasAttribute('formtarget') || button.hasAttribute('formmethod')) return false;
        const action = new URL(attr(form,'action') || location.href, document.baseURI);
        return action.origin === expected && action.protocol === 'https:' && !action.username && !action.password &&
            attr(form,'method').toLowerCase() === 'post' && /^(_self)?$/i.test(attr(form,'target'));
    }
    if (!valid() || automatic && user.value) return blocked;
    if (secret === null) return 'ready';
    if (!secret || pass.maxLength >= 0 && secret.length > pass.maxLength) return blocked;
    if (user && (!username || user.value && user.value !== username ||
        user.maxLength >= 0 && username.length > user.maxLength)) return blocked;

    const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
    function fill(el, value) {
        if (el.value === value) return;
        setValue.call(el, value);
        el.dispatchEvent(new Event('input', {bubbles:true}));
        el.dispatchEvent(new Event('change', {bubbles:true}));
    }
    if (user) fill(user, username);
    if (!valid() || user && user.value !== username || pass.value) return blocked;
    fill(pass, secret);
    if (!valid() || user && user.value !== username || pass.value !== secret) return blocked;
    if (!automatic || !HTMLFormElement.prototype.checkValidity.call(form)) return 'filled';
    if (!valid()) return blocked;
    HTMLFormElement.prototype.requestSubmit.call(form, button);
    return 'submitted';
})
