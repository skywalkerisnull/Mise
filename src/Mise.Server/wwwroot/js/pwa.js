// Mise as an installed app, and without a connection (sw.js serves the saved pages; ADR-0006).
//
// - The bar (#offline-bar, rendered hidden by MainLayout) says we're offline and when this page was saved.
// - Ticks on the shopping list ("Have it", "Need to buy" and the rows) work offline: each shows at once, is kept in
//   localStorage, the last answer for an item winning, and is sent once Mise answers again while the app is open.
// - Votes, pantry and freezer changes, meals removed, picked, added or cooked, a meal's "pick from these", serve time, meat weight and cooks (CHANGES) are kept the same way, in order,
//   each with an id so that sending it twice does it once (SentChangeMiddleware). The bar lists them, with Undo. One that
//   Mise refuses is dropped and the bar says why. js/offline-cook.js adds its own through window.misePwa.queue.
// - Everything else that fails still gets the error toast (errors.js, which loads after this).
// - An action that fails in live cook mode is kept if it's a step or an ingredient, and the page becomes the offline cook.
// - The saved pages are refreshed after each page load and each change made.
// - A new version of Mise is forced: sw.js replaces itself and tells every open page, and a page also asks whenever the app
//   is looked at and every few minutes. The page reloads at once, or the moment whatever is half typed, the open sheet
//   or cook mode is finished with; until then a bar offers "Update now".
// - "Install Mise" on the More page: the button where the browser can prompt (Android); hidden once installed.
(function () {
  'use strict';

  var QUEUE = 'mise-ticks';
  var CHECK = /^\/shopping\/(\d{4}-\d\d-\d\d)\/check$/;
  var saved = document.documentElement.getAttribute('data-saved');
  var standIn = document.documentElement.hasAttribute('data-offline'); // sw.js: this stands in for another page
  var offline = saved !== null || standIn;
  var user = (document.querySelector('meta[name=mise-user]') || { content: '' }).content;
  var sending = false;

  // ---- The ticks waiting to be sent: { "week key": { week, key, checked, at } } ----

  function read() { try { return JSON.parse(localStorage.getItem(QUEUE)) || {}; } catch (e) { return {}; } }
  function write(queue) { try { localStorage.setItem(QUEUE, JSON.stringify(queue)); return true; } catch (e) { return false; } }
  function waiting() { var q = read(); return Object.keys(q).map(function (id) { return q[id]; }); }

  function weekOf(form) {
    var match = form instanceof HTMLFormElement && CHECK.exec(form.getAttribute('action') || '');
    return match ? match[1] : null;
  }

  function keep(form) {
    var data = new FormData(form);
    var week = weekOf(form);
    var queue = read();
    var checked = data.get('checked') === 'true';
    data.getAll('key').concat(data.getAll('keys')).forEach(function (key) {
      queue[week + ' ' + key] = { week: week, key: key, checked: checked, at: Date.now() + Math.random() };
    });
    if (!write(queue)) return false;
    showTicks();
    return true;
  }

  // ---- Showing them on the list as it was saved ----

  function showTicks() {
    waiting().forEach(function (tick) {
      var list = document.getElementById('shopping-list');
      if (!list || !list.querySelector('form[action="/shopping/' + tick.week + '/check"]')) return;
      list.querySelectorAll('[data-item-key]').forEach(function (row) { if (row.dataset.itemKey === tick.key) showRow(row, tick.checked); });
      list.querySelectorAll('[data-check-key]').forEach(function (row) { if (row.dataset.checkKey === tick.key) showAnswer(row, tick.checked); });
    });
    count();
    bar();
  }

  function showRow(row, checked) {
    var button = row.querySelector('[role=checkbox]');
    var name = row.querySelector('.row__title').textContent.trim();
    row.classList.toggle('checked', checked);
    row.querySelector('input[name=checked]').value = String(!checked);
    button.classList.toggle('row--done', checked);
    button.setAttribute('aria-checked', String(checked));
    button.setAttribute('aria-label', checked ? 'Need ' + name + ' after all' : 'Already have ' + name);
    var box = button.querySelector('.check');
    box.className = checked ? 'check check--on' : 'check';
    box.innerHTML = checked
      ? '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5 12l5 5 9-10"/></svg>'
      : '';
  }

  function showAnswer(row, checked) {
    row.classList.add('shopping-check__item--answered');
    row.querySelectorAll('.shopping-check__answers form').forEach(function (form) {
      var on = form.elements.checked.value === String(checked);
      var button = form.querySelector('button');
      button.classList.toggle('answer--on', on);
      button.setAttribute('aria-pressed', String(on));
    });
  }

  function count() {
    var list = document.getElementById('shopping-list');
    if (!list || (!saved && waiting().length === 0)) return;
    var left = {};
    list.querySelectorAll('[data-item-key]:not(.checked)').forEach(function (row) { left[row.dataset.itemKey] = true; });
    var total = list.querySelector('#shopping-to-buy .t-num');
    if (total) total.textContent = '(' + Object.keys(left).length + ')';
    var chip = list.querySelector('.shopping-check__count');
    if (chip) {
      var open = list.querySelectorAll('.shopping-check__item:not(.shopping-check__item--answered)').length;
      chip.textContent = open === 0 ? 'All checked ✓' : open + ' to check';
    }
  }

  // ---- The other changes waiting to be sent, oldest first: [{ id, url, fields: [[name, value]], label, user, undo }] ----

  var OUTBOX = 'mise-outbox';
  var PROBLEMS = 'mise-problems';
  function list(name) { try { return JSON.parse(localStorage.getItem(name)) || []; } catch (e) { return []; } }
  function setList(name, value) { try { localStorage.setItem(name, JSON.stringify(value)); return true; } catch (e) { return false; } }

  function title(form) {
    var place = form.closest('.entry, .tile, .tonight, .row, li');
    var el = place && place.querySelector('h3, .row__title, .tile__title');
    return el ? el.textContent.trim() : 'a meal';
  }
  function said(form) {
    var button = form.querySelector('button');
    return (button && (button.getAttribute('aria-label') || button.textContent.trim())) || 'A change';
  }
  function gone(form) {
    var row = form.closest('.entry, .row');
    if (row) row.style.display = 'none';
  }
  function press(form, text) {
    var button = form.querySelector('button');
    if (button) { button.disabled = true; button.textContent = text; }
  }

  // Which forms can wait: their address, what the bar calls it, and how it shows on the page meanwhile.
  var CHANGES = [
    { url: /^\/plan\/entries\/[^/]+\/vote$/,
      label: function (form) {
        var button = form.querySelector('button'), name = button.firstChild ? button.firstChild.textContent.trim() : '';
        return button.classList.contains('vote-btn') ? 'Vote: ' + name : said(form);
      },
      show: function (form) {
        var button = form.querySelector('button'), mine = button.getAttribute('aria-pressed') !== 'true';
        var group = form.closest('.vote-options, section');
        (group || form).querySelectorAll('form[action$="/vote"] button').forEach(function (b) { vote(b, b === button && mine); });
      } },
    { url: /^\/plan\/entries\/[^/]+\/delete$/, label: function (form) { return 'Remove ' + title(form); }, show: gone },
    { url: /^\/plan\/entries\/[^/]+\/choose$/, label: function (form) { return 'Pick ' + title(form); }, show: function (form) { press(form, 'Picked'); } },
    { url: /^\/plan\/entries\/[^/]+\/picks$/, label: function (form) { return title(form) + ': picks'; }, show: function (form) { press(form, 'Saved'); } },
    { url: /^\/plan\/entries\/[^/]+\/serve-time$/, label: function (form) { return title(form) + ': serve time'; }, show: function (form) { press(form, 'Saved'); } },
    { url: /^\/plan\/entries\/[^/]+\/roast$/, label: function (form) { return title(form) + ': meat weight'; }, show: function (form) { press(form, 'Saved'); } },
    { url: /^\/plan\/entries\/[^/]+\/cooks$/, label: function (form) { return title(form) + ': who\'s cooking'; }, show: function (form) { press(form, 'Saved'); } },
    { url: /^\/plan\/entries\/[^/]+\/(cook|had)$/, label: function (form) { return title(form) + ': had it'; }, show: function (form) { press(form, 'Cooked ✓'); } },
    { url: /^\/plan\/[\d-]+\/entries$/, label: null, show: null },
    { url: /^\/pantry$/, label: function (form) { return 'Add ' + form.elements.name.value.trim(); }, show: null, reset: true },
    { url: /^\/pantry\/[^/]+\/delete$/, label: said, show: gone },
    { url: /^\/pantry\/[^/]+\/season$/, label: said, show: function (form) {
      var b = form.querySelector('button');
      if (b.hasAttribute('aria-checked')) b.setAttribute('aria-checked', String(b.getAttribute('aria-checked') !== 'true'));
    } },
    { url: /^\/freezer$/, label: function (form) { var r = form.querySelector('[name=recipeId]:checked'); return 'Freeze ' + (form.elements.name.value.trim() || (r && r.closest('label') ? r.closest('label').textContent.trim() : 'a meal')); }, show: null, reset: true },
    { url: /^\/freezer\/[^/]+\/adjust$/, label: said, show: function (form, change) {
      var row = form.closest('.row'), value = row && row.querySelector('.stepper__value'), text = row && row.querySelector('.item-amount');
      if (!value) return;
      var n = Math.max(0, Math.min(100, Number(value.textContent) + Number(field(change, 'delta'))));
      value.textContent = n;
      if (text) text.textContent = n === 1 ? '1 portion' : n + ' portions';
    } },
    { url: /^\/freezer\/[^/]+\/delete$/, label: said, show: gone },
    { url: /^\/freezer\/[^/]+$/, label: function (form) { return 'Edit ' + form.elements.name.value.trim(); }, show: null },
  ];

  function vote(button, on) {
    button.setAttribute('aria-pressed', String(on));
    if (button.classList.contains('vote-btn')) { button.classList.toggle('vote-btn--mine', on); return; }
    button.classList.toggle('btn--primary', on);
    button.classList.toggle('btn--secondary', !on);
    button.textContent = on ? 'Your vote' : 'Vote';
  }

  function field(change, name) { var f = change.fields.find(function (x) { return x[0] === name; }); return f ? f[1] : null; }
  function kindOf(url) { return CHANGES.find(function (c) { return c.url.test(url); }); }

  function queue(url, fields, label, options) {
    options = options || {};
    var change = { id: newId(), url: url, fields: fields, label: label, user: options.user || user, undo: options.undo !== false };
    forgetTabs();
    if (!setList(OUTBOX, list(OUTBOX).concat(change))) return null;
    bar();
    return change;
  }
  function newId() {
    if (crypto.randomUUID) return crypto.randomUUID();
    var b = crypto.getRandomValues(new Uint8Array(16));
    b[6] = (b[6] & 15) | 64; b[8] = (b[8] & 63) | 128;
    return Array.from(b, function (x, i) { return ([4, 6, 8, 10].indexOf(i) >= 0 ? '-' : '') + x.toString(16).padStart(2, '0'); }).join('');
  }

  // A form that can wait: keeps it and shows it done. False when it can't.
  function take(form) {
    if (!(form instanceof HTMLFormElement) || form.method !== 'post') return false;
    if (weekOf(form)) return keep(form);
    var url = form.getAttribute('action') || '';
    if (form.closest('#cook-live')) return leaveLive(form, url);
    var kind = kindOf(url);
    if (!kind || !kind.label || !form.reportValidity()) return false;
    var fields = Array.from(new FormData(form)).filter(function (f) { return f[0] !== '__RequestVerificationToken' && typeof f[1] === 'string'; });
    var change = queue(url, fields, kind.label(form));
    if (!change) return false;
    if (kind.show) kind.show(form, change);
    if (kind.reset) form.reset();
    return true;
  }

  // Live cook mode without Mise: keep what was pressed, and load again, which sw.js answers with the offline cook.
  function leaveLive(form, url) {
    if (!navigator.serviceWorker || !navigator.serviceWorker.controller) return false;
    var step = /\/steps\/(\d+)\/complete$/.exec(url), tick = /\/ingredients\/(\d+)\/tick$/.exec(url);
    if (/\/finish$/.test(url)) return false;
    if (step) queue(url, form.elements.reopen ? [['reopen', form.elements.reopen.value]] : [], 'Step ' + step[1], { undo: false });
    if (tick) queue(url, [['ticked', form.elements.ticked.value]], 'An ingredient ticked', { undo: false });
    if (/\/timers\/start$/.test(url) && form.elements.step) sessionStorage.setItem('mise-start-timer', form.elements.step.value);
    var on = new URL(location.href);
    if (step && form.elements.next) on.searchParams.set('step', Number(step[1]) + 1);
    location.replace(on.href);
    if (on.href === location.href) location.reload();
    return true;
  }

  // On a page as it was saved: everything since, again.
  function showChanges() {
    list(OUTBOX).forEach(function (change) {
      var kind = kindOf(change.url);
      if (kind && kind.show) document.querySelectorAll('form[action="' + CSS.escape(change.url).replace(/\\([/-])/g, '$1') + '"]').forEach(function (form) {
        if (kind.url.source.indexOf('adjust') < 0 || field(change, 'delta') === String(form.elements.delta.value)) kind.show(form, change);
      });
      var date = field(change, 'date');
      if (/^\/plan\/[\d-]+\/entries$/.test(change.url) && date) added(change, date);
    });
  }
  function added(change, date) {
    var on = location.pathname.endsWith('/day/' + date) ? document.getElementById('day-' + field(change, 'slot')) : document.querySelector('.week-tiles .tile[data-date="' + date + '"] .tile__body');
    if (!on) return;
    var line = document.createElement('span');
    line.className = 't-small';
    line.textContent = change.label + ' · waiting to be sent';
    if (on.id) on.after(line); else on.append(line);
  }

  // What's waiting or refused, under the bar's line.
  function sync() {
    var changes = list(OUTBOX), problems = list(PROBLEMS), after = document.getElementById('offline-bar');
    var el = document.getElementById('sync-bar');
    if (!after || (changes.length === 0 && problems.length === 0)) { if (el) el.remove(); return; }
    var open = el && el.querySelector('details') && el.querySelector('details').open;
    if (!el) { el = document.createElement('div'); el.id = 'sync-bar'; el.className = 'offline-bar sync-bar'; after.after(el); }
    el.textContent = '';
    problems.forEach(function (problem) { var p = document.createElement('p'); p.setAttribute('role', 'alert'); p.textContent = "Couldn't save “" + problem.label + '”. ' + problem.why; el.append(p); });
    if (problems.length > 0) el.append(button('OK', function () { setList(PROBLEMS, []); sync(); }));
    if (changes.length === 0) return;
    var details = document.createElement('details'), summary = document.createElement('summary'), ul = document.createElement('ul');
    details.open = !!open;
    summary.textContent = (changes.length === 1 ? '1 change' : changes.length + ' changes') + ' to send';
    changes.forEach(function (change) {
      var li = document.createElement('li');
      li.textContent = change.label + ' ';
      if (change.undo) li.append(button('Undo', function () {
        setList(OUTBOX, list(OUTBOX).filter(function (c) { return c.id !== change.id; }));
        location.reload();
      }, 'Undo ' + change.label));
      ul.append(li);
    });
    details.append(summary, ul);
    el.append(details);
  }
  function button(text, click, label) {
    var b = document.createElement('button');
    b.type = 'button'; b.className = 'link-btn'; b.textContent = text;
    if (label) b.setAttribute('aria-label', label);
    b.addEventListener('click', click);
    return b;
  }

  function bar() {
    sync();
    var el = document.getElementById('offline-bar');
    if (!el) return;
    var ticks = waiting().length;
    el.hidden = !offline;
    if (!offline) return;
    var text = "You're offline.";
    if (saved) {
      var at = new Date(saved);
      var time = at.toLocaleTimeString('en-AU', { hour: 'numeric', minute: '2-digit' });
      var today = at.toDateString() === new Date().toDateString();
      text += ' Saved ' + (today ? 'today' : at.toLocaleDateString('en-AU', { weekday: 'short', day: 'numeric', month: 'short' })) + ' at ' + time + '.';
    }
    if (ticks > 0) text += ' ' + (ticks === 1 ? '1 tick' : ticks + ' ticks') + " will be sent when you're back.";
    if (el.textContent !== text) el.textContent = text;
  }

  // ---- Going offline: a request Mise itself didn't answer ----

  function wentOffline() { offline = true; bar(); }

  // Known to be offline: don't wait for the request to fail.
  document.addEventListener('submit', function (event) {
    if (!offline || !take(event.target)) return;
    event.preventDefault();
    event.stopImmediatePropagation();
  }, true);

  document.addEventListener('htmx:beforeSend', function (event) {
    var url = event.detail.elt instanceof HTMLFormElement ? event.detail.elt.getAttribute('action') || '' : '';
    if (weekOf(event.detail.elt) || kindOf(url)) event.detail.xhr.timeout = 8000; // a shop's one bar of signal
  });

  function failed(event) {
    var detail = event.detail || {};
    if (detail.xhr && detail.xhr.getResponseHeader('X-Mise')) return; // Mise answered, with an error: errors.js says so
    wentOffline();
    if (take(detail.elt)) event.stopImmediatePropagation(); // kept, so no "weren't saved"
  }
  document.addEventListener('htmx:sendError', failed);
  document.addEventListener('htmx:responseError', failed);
  document.addEventListener('htmx:timeout', failed);
  document.addEventListener('htmx:afterSwap', function () { if (waiting().length > 0) showTicks(); });

  // ---- Coming back ----

  function live(url, options, wait) {
    var stop = new AbortController();
    var timer = setTimeout(function () { stop.abort(); }, wait || 8000);
    options = Object.assign({ credentials: 'same-origin', cache: 'no-store', signal: stop.signal }, options);
    options.headers = Object.assign({ 'X-Mise-Live': '1' }, options.headers);
    return fetch(url, options).then(function (response) {
      if (!response.headers.has('X-Mise')) throw new Error('not Mise');
      return response.text().then(function (text) { return { response: response, text: text }; });
    }).finally(function () { clearTimeout(timer); });
  }

  // Sends a week's ticks: a fresh page for its antiforgery token, then one post per answer. Signed out, they wait.
  async function sendWeek(week, ticks) {
    var page = await live('/shopping/' + week);
    if (!page.response.ok || page.response.redirected) throw new Error('not signed in');
    var token = new DOMParser().parseFromString(page.text, 'text/html').querySelector('input[name=__RequestVerificationToken]');
    if (!token) throw new Error('no token');
    for (var checked of [true, false]) {
      var some = ticks.filter(function (tick) { return tick.checked === checked; });
      if (some.length === 0) continue;
      var body = new URLSearchParams({ __RequestVerificationToken: token.value, checked: String(checked) });
      some.forEach(function (tick) { body.append('keys', tick.key); });
      var sent = await live('/shopping/' + week + '/check', { method: 'POST', body: body, headers: { 'HX-Request': 'true' } });
      if (!sent.response.ok || sent.response.redirected) throw new Error(String(sent.response.status));
      // Answered again meanwhile: that answer still has to go.
      var queue = read();
      some.forEach(function (tick) { var id = week + ' ' + tick.key; if (queue[id] && queue[id].at === tick.at) delete queue[id]; });
      write(queue);
    }
  }

  function busy() {
    return document.querySelector('dialog[open], #cook-live') !== null
      || (document.activeElement !== null && document.activeElement.matches('input:not([type=hidden]), textarea, select'))
      || Array.prototype.some.call(document.querySelectorAll('main input[type=text], main input[type=number], main textarea'), function (el) { return el.value !== el.defaultValue; });
  }

  // Sends the other changes in order, as plain form posts: refused ones come back to a page with error= in its address.
  // False when they have to wait (signed out, or as somebody else).
  async function sendChanges() {
    if (list(OUTBOX).length === 0) return true;
    var page = await live('/more');
    var doc = new DOMParser().parseFromString(page.text, 'text/html');
    var token = doc.querySelector('input[name=__RequestVerificationToken]'), who = doc.querySelector('meta[name=mise-user]');
    if (!page.response.ok || page.response.redirected || !token || !who) return false;
    for (var change; (change = list(OUTBOX)[0]);) {
      if (change.user && change.user !== who.content) return false;
      var body = new URLSearchParams({ __RequestVerificationToken: token.value });
      change.fields.forEach(function (f) { body.append(f[0], f[1]); });
      var answer = (await live(change.url, { method: 'POST', body: body, headers: { 'X-Mise-Change': change.id } }, 20000)).response;
      if (answer.status >= 500) throw new Error(String(answer.status));
      var at = new URL(answer.url), why = at.searchParams.get('error');
      if (!why && (!answer.ok || at.pathname === '/denied')) why = answer.status === 404 ? "It's no longer there." : "You can't do that.";
      if (why) setList(PROBLEMS, list(PROBLEMS).concat({ label: change.label, why: why }).slice(-10));
      setList(OUTBOX, list(OUTBOX).filter(function (c) { return c.id !== change.id; }));
    }
    return true;
  }

  var stuck = false;
  async function reconnect() {
    var some = waiting().length > 0 || (list(OUTBOX).length > 0 && !stuck);
    if (sending || (!offline && !some)) return;
    sending = true;
    try {
      if (!(await live('/health/live')).response.ok) return;
      var ticks = waiting();
      var weeks = Array.from(new Set(ticks.map(function (tick) { return tick.week; })));
      for (var week of weeks) {
        try { await sendWeek(week, ticks.filter(function (tick) { return tick.week === week; })); } catch (e) { /* they wait for next time */ }
      }
      stuck = !(await sendChanges());
      offline = false;
      bar();
      // offline-cook.js may have somewhere better to go, or a cook to finish.
      if (!document.dispatchEvent(new CustomEvent('mise:back', { cancelable: true }))) return;
      // The saved copy makes way for the real page, but not while someone is typing or has a sheet open.
      if ((saved || standIn || (some && !document.getElementById('cook-live'))) && !busy()) location.reload();
    } catch (e) {
      wentOffline();
    } finally {
      sending = false;
    }
  }

  // ---- Tabs that answer at once ----
  // (sw.js has the browser fetch the page while it wakes up.)

  var TABS = '.tabbar a, .nav a';
  function tabOf(event) { return event.target instanceof Element ? event.target.closest(TABS) : null; }
  function plainClick(event) { return !event.defaultPrevented && !(event.button > 0) && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey; }
  // The tapped tab is the lit one straight away, and the old one again if this page is come back to.
  var lit = null;
  function light(tab) {
    var bar = tab.closest('nav'), old = bar.querySelector('[aria-current="page"]');
    if (old === tab) return;
    lit = { tab: tab, old: old };
    if (old) old.removeAttribute('aria-current');
    tab.setAttribute('aria-current', 'page');
  }
  // Before anything else hears the click (htmx included), so the time is the tap's.
  document.addEventListener('click', function (event) {
    var link = event.target instanceof Element && event.target.closest('a[href]');
    if (link) try { sessionStorage.setItem('mise-tap', JSON.stringify({ href: link.href, at: performance.timeOrigin + performance.now() })); } catch (e) { /* private mode */ }
    var tab = tabOf(event);
    if (tab && plainClick(event)) light(tab);
  }, true);

  // ---- Pages swapped in, and fetched ahead ----
  // Every link within Mise's own pages (#app) swaps the page in place rather than loading it (on an iPhone a new page waits
  // 150-400 ms before Safari starts reading it). Once a page has been left alone for a moment the tabs and any [data-ahead]
  // links are fetched, and a tap within FRESH shows one at once; any other link is fetched from the moment a finger lands.
  // Any change made here throws them away, so a page from before it is never shown. Swapped in as MainLayout's hx-boost
  // would (#app, the title, the address); a page that can't be had, or isn't one of MainLayout's, loads the ordinary way.
  var NOT_SWAPPED = /^\/(cook\/(sessions|offline)|signout|signin|signin-oidc|offline|v1|hubs|mcp|timing|health)(\/|$)|\.[a-z0-9]+$/i;
  function swappable(event) {
    var a = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!a || !a.closest('#app') || a.target || a.hasAttribute('download') || a.hasAttribute('data-panel') || a.hasAttribute('hx-get')) return null;
    var url = new URL(a.href, location.href);
    if (url.origin !== location.origin || NOT_SWAPPED.test(url.pathname)) return null;
    if (url.hash && url.pathname === location.pathname && url.search === location.search) return null;
    return a;
  }
  var ahead = {}, FRESH = 30000, AHEAD_AFTER = 2000, aheadTimer = null, taps = 0;
  function fetchTab(href) {
    var entry = { at: Date.now() };
    entry.page = fetch(href, { credentials: 'same-origin', headers: { 'HX-Request': 'true', 'HX-Boosted': 'true', 'X-Mise-Live': '1' } }).then(function (r) {
      var build = r.headers.get('X-Mise');
      if (!r.ok || r.redirected || !build) throw new Error('not Mise');
      return r.text().then(function (html) { return { html: html, build: build, server: /app;dur=([\d.]+)/.exec(r.headers.get('Server-Timing') || '') }; });
    });
    entry.page.catch(function () { if (ahead[href] === entry) delete ahead[href]; });
    ahead[href] = entry;
    return entry;
  }
  function freshTab(href) { var e = ahead[href]; return e && Date.now() - e.at < FRESH ? e : null; }
  function forgetTabs() { ahead = {}; }
  function fetchAheadSoon() {
    clearTimeout(aheadTimer);
    aheadTimer = setTimeout(function () {
      if (offline || document.hidden || !window.htmx) return;
      document.querySelectorAll(TABS + ', [data-ahead] a[href]').forEach(function (a) {
        if (a.offsetParent !== null && a.href !== location.href && !freshTab(a.href)) fetchTab(a.href);
      });
    }, AHEAD_AFTER);
  }
  document.addEventListener('pointerdown', function (event) {
    var link = swappable(event);
    if (link && !offline && window.htmx && !(event.button > 0) && !freshTab(link.href)) fetchTab(link.href);
  }, { passive: true });
  document.addEventListener('click', function (event) {
    var tab = swappable(event);
    if (!tab || offline || !window.htmx || !plainClick(event)) return;
    event.preventDefault();
    event.stopPropagation();
    var href = tab.href, tapped = performance.now(), mine = ++taps, entry = freshTab(href), wasAhead = !!entry;
    entry = entry || fetchTab(href);
    entry.page.then(function (got) {
      if (mine !== taps) return; // another tab was tapped meanwhile
      delete ahead[href];
      if (got.html.indexOf('id="app"') < 0) { location.assign(href); return; } // not one of MainLayout's pages
      swap = { at: tapped, asked: tapped, answered: performance.now(), server: got.server, how: wasAhead ? 'ahead, ' + Math.round((Date.now() - entry.at) / 1000) + ' s old' : 'on press' };
      htmx.swap('#app', got.html, { swapStyle: 'outerHTML' }, { select: '#app' });
      history.pushState({ htmx: true }, '', href);
      window.scrollTo(0, 0);
      newest(got.build);
    }, function () { if (mine === taps) location.assign(href); });
  }, true);
  document.addEventListener('submit', function (event) { if (event.target instanceof HTMLFormElement && event.target.method === 'post') forgetTabs(); });
  document.addEventListener('htmx:afterRequest', function (event) {
    var config = event.detail.requestConfig;
    if (config && String(config.verb).toLowerCase() !== 'get') forgetTabs();
  });
  window.addEventListener('pageshow', function (event) {
    if (!event.persisted || !lit) return;
    lit.tab.removeAttribute('aria-current');
    if (lit.old) lit.old.setAttribute('aria-current', 'page');
    lit = null;
  });

  // ---- A new version of Mise ----

  var version = (document.querySelector('meta[name=mise-version]') || { content: '' }).content;
  var lastLook = Date.now();

  async function look() {
    if (offline || document.hidden || !version) return;
    lastLook = Date.now();
    try {
      newest((await live('/health/live')).response.headers.get('X-Mise'));
    } catch (e) { /* reconnect() deals with being offline */ }
  }

  // Told which build is running now. Reloads once for each, whatever happens: never a loop.
  var wanted = null;
  function newest(now) {
    if (!version || !now || now === version || sessionStorage.getItem('mise-reloaded') === now) return;
    wanted = now;
    if (navigator.serviceWorker) navigator.serviceWorker.getRegistration().then(function (r) { if (r) r.update(); }).catch(function () { });
    update(false);
  }

  function update(now) {
    if (wanted === null || offline) return;
    var el = document.getElementById('update-bar');
    if (!now && busy()) { if (el) el.hidden = false; return; }
    sessionStorage.setItem('mise-reloaded', wanted);
    sessionStorage.removeItem(SAVED_AT); // the new build's pages are saved once things are quiet
    wanted = null;
    location.reload();
  }
  setInterval(function () { update(false); }, 2000);
  document.addEventListener('click', function (event) {
    if (event.target instanceof Element && event.target.closest('#update-now')) update(true);
  });
  setInterval(function () { if (Date.now() - lastLook > 300000) look(); }, 30000);

  window.addEventListener('online', reconnect);
  window.addEventListener('offline', wentOffline);
  document.addEventListener('visibilitychange', function () { if (!document.hidden) { reconnect(); look(); } });
  setInterval(function () { if (!document.hidden) reconnect(); }, 15000);

  // ---- Keeping the saved pages fresh ----

  // After a page load only every few minutes (each save asks Mise for everything's stamps and the weeks again), but always
  // after a change or an update. Never while someone is tapping about: on an iPhone the worker's saving holds up the next
  // page by a few hundred milliseconds, so it waits for the screen to be left alone for a few seconds.
  var saving = null, pending = false, SAVED_AT = 'mise-saved-at', EVERY = 300000, QUIET = 4000;
  function save(loaded) {
    if (loaded === true && Date.now() - Number(sessionStorage.getItem(SAVED_AT) || 0) < EVERY) return;
    pending = true;
    later();
  }
  function later() {
    if (!pending) return;
    clearTimeout(saving);
    saving = setTimeout(function () {
      if (!offline && navigator.serviceWorker && navigator.serviceWorker.controller) {
        pending = false;
        sessionStorage.setItem(SAVED_AT, Date.now());
        navigator.serviceWorker.controller.postMessage('save');
      }
    }, QUIET);
  }
  ['pointerdown', 'keydown', 'scroll'].forEach(function (name) { document.addEventListener(name, later, { passive: true, capture: true }); });

  // Signing out leaves nothing behind: sw.js drops the pages, this drops the ticks.
  document.addEventListener('submit', function (event) {
    if (event.target instanceof HTMLFormElement && event.target.getAttribute('action') === '/signout') {
      [QUEUE, OUTBOX, PROBLEMS, 'mise-cooks'].forEach(function (name) { localStorage.removeItem(name); });
    }
    if (event.target instanceof HTMLFormElement && event.target.method === 'post') sessionStorage.removeItem(SAVED_AT);
  });
  document.addEventListener('htmx:afterRequest', function (event) {
    var config = event.detail.requestConfig;
    if (event.detail.successful && config && String(config.verb).toLowerCase() !== 'get') save();
  });

  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('/sw.js', { updateViaCache: 'none' }).catch(function () { /* no offline, nothing else changes */ });
    navigator.serviceWorker.addEventListener('controllerchange', function () { save(); });
    navigator.serviceWorker.addEventListener('message', function (event) { if (event.data && event.data.version) newest(event.data.version); });
  }

  // ---- Install ----

  var installed = matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
  if (installed && navigator.storage && navigator.storage.persist) navigator.storage.persist();
  var prompt = null;
  window.addEventListener('beforeinstallprompt', function (event) {
    prompt = event;
    var button = document.getElementById('install-button');
    if (button) { event.preventDefault(); button.hidden = false; }
  });
  document.addEventListener('click', function (event) {
    if (!prompt || !(event.target instanceof Element) || !event.target.closest('#install-button')) return;
    prompt.prompt();
    prompt = null;
    document.getElementById('install-button').hidden = true;
  });

  function forget(id) {
    try {
      var cooks = JSON.parse(localStorage.getItem('mise-cooks')) || {};
      delete cooks[id];
      localStorage.setItem('mise-cooks', JSON.stringify(cooks));
    } catch (e) { /* none kept */ }
  }

  // The recipe search asks Mise; on the saved list it looks through the rows.
  var searching = false;
  function searchOffline() {
    var box = location.pathname === '/recipes' && document.querySelector('main input[name=q]');
    if (!saved || !box || searching) return;
    searching = true;
    box.addEventListener('input', function () {
      var want = box.value.trim().toLowerCase();
      document.querySelectorAll('.recipe-row').forEach(function (row) { row.style.display = row.textContent.toLowerCase().indexOf(want) >= 0 ? '' : 'none'; });
    });
    document.addEventListener('htmx:beforeRequest', function (event) { if (offline && event.detail.elt.contains(box)) event.preventDefault(); });
  }

  window.misePwa = { queue: queue, waiting: function () { return list(OUTBOX); }, forget: forget, offline: function () { return offline; } };

  // What each page needs, loaded or swapped in.
  function page() {
    var card = document.getElementById('install');
    if (card && installed) card.hidden = true;
    showTicks();
    showChanges();
    searchOffline();
  }

  // ---- Tabs swapped in place (MainLayout's hx-boost) ----
  // Anything but Mise's own good answer (no answer, an error, the proxy away from home) loads the tab the ordinary way,
  // which the worker answers, from what's saved if need be. A saved page being looked at does the same, to leave it.
  var swap = null;
  function ordinary(detail) { location.assign(detail.pathInfo && detail.pathInfo.requestPath || location.href); }
  document.addEventListener('htmx:beforeRequest', function (event) {
    if (!event.detail.boosted) return;
    if (offline) { event.preventDefault(); ordinary(event.detail); return; }
    var tap = null;
    try { tap = JSON.parse(sessionStorage.getItem('mise-tap')); sessionStorage.removeItem('mise-tap'); } catch (e) { /* none */ }
    swap = { at: tap ? tap.at - performance.timeOrigin : performance.now(), asked: performance.now() };
  });
  document.addEventListener('htmx:beforeSwap', function (event) {
    if (!event.detail.boosted) return;
    var xhr = event.detail.xhr, build = xhr.getResponseHeader('X-Mise');
    if (!build || xhr.status >= 400) {
      event.detail.shouldSwap = false;
      event.detail.isError = false;
      ordinary(event.detail);
      return;
    }
    if (swap) { swap.answered = performance.now(); swap.server = /app;dur=([\d.]+)/.exec(xhr.getResponseHeader('Server-Timing') || ''); }
    newest(build);
  });
  document.addEventListener('htmx:sendError', function (event) { if (event.detail.boosted) ordinary(event.detail); });
  document.addEventListener('htmx:afterSettle', function () {
    if (!swap || !swap.answered) return;
    var s = swap;
    swap = null;
    page();
    document.dispatchEvent(new CustomEvent('mise:page'));
    save(true);
    fetchAheadSoon();
    requestAnimationFrame(function () {
      setTimeout(function () {
        var r = function (x) { return Math.round(x); }, shown = performance.now() - s.at;
        send({ path: location.pathname, tap: r(shown), worker: -1, fetch: r(s.asked - s.at), ttfb: r(s.answered - s.at), server: s.server ? r(Number(s.server[1])) : -1,
          end: r(s.answered - s.at), interactive: r(shown), paint: r(shown), files: 'swapped in' + (s.how ? ' (' + s.how + ')' : '') });
      }, 0);
    });
  });

  function start() {
    page();
    fetchAheadSoon();
    // Back in the live session: what this phone kept of it is old.
    var cook = document.getElementById('cook-live');
    if (cook && !offline) forget('session-' + cook.dataset.session);
    reconnect();
    save(true);
    timing();
  }

  // At once: the next tap may come within a second, and keepalive sees it out.
  function send(report) {
    fetch('/timing', { method: 'POST', credentials: 'same-origin', keepalive: true, headers: { 'Content-Type': 'application/json', 'X-Mise-Live': '1' }, body: JSON.stringify(report) }).catch(function () { /* only a measurement */ });
  }

  // How long this page took, from the tap that opened it (PageTiming on the server logs it). Times only.
  function timing() {
    if (offline || !window.PerformanceObserver) return;
    var n = performance.getEntriesByType('navigation')[0];
    if (!n || n.type !== 'navigate') return;
    var tap = null;
    try { tap = JSON.parse(sessionStorage.getItem('mise-tap')); sessionStorage.removeItem('mise-tap'); } catch (e) { /* none */ }
    new PerformanceObserver(function (list, observer) {
      var paint = list.getEntries().find(function (e) { return e.name === 'first-contentful-paint'; });
      if (!paint) return;
      observer.disconnect();
      var server = (n.serverTiming || []).find(function (t) { return t.name === 'app'; });
      var r = function (x) { return Math.round(x || 0); };
      var report = {
        path: location.pathname, tap: tap && tap.href === location.href ? r(performance.timeOrigin + paint.startTime - tap.at) : -1,
        worker: r(n.workerStart), fetch: r(n.fetchStart), ttfb: r(n.responseStart), server: server ? r(server.duration) : -1,
        end: r(n.responseEnd), interactive: r(n.domInteractive), paint: r(paint.startTime),
        // Each script and stylesheet: name, asked at, worker took it at, answered at, done at (ms), and whether it came over the network.
        files: performance.getEntriesByType('resource').filter(function (e) { return /\/(css|js)\//.test(e.name); }).map(function (e) {
          return e.name.replace(/^.*\/|\?.*$/g, '').replace(/\.(min\.)?(js|css)$/, '') + ' ' + [e.startTime, e.workerStart, e.responseStart, e.responseEnd].map(r).join('/') + (e.transferSize > 0 ? ' net' : '');
        }).join(', '),
      };
      send(report);
    }).observe({ type: 'paint', buffered: true });
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
