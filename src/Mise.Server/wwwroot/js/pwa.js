// Mise as an installed app, and without a connection (sw.js serves the saved pages; ADR-0006).
//
// - The bar (#offline-bar, rendered hidden by MainLayout) says we're offline and when this page was saved.
// - Ticks on the shopping list ("Have it", "Need to buy" and the rows) work offline: each shows at once, is kept in
//   localStorage, the last answer for an item winning, and is sent once Mise answers again while the app is open.
//   Everything else that fails still gets the error toast (errors.js, which loads after this).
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
  var offline = saved !== null;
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

  function bar() {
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
    if (!offline || !weekOf(event.target) || !keep(event.target)) return;
    event.preventDefault();
    event.stopImmediatePropagation();
  }, true);

  document.addEventListener('htmx:beforeSend', function (event) {
    if (weekOf(event.detail.elt)) event.detail.xhr.timeout = 8000; // a shop's one bar of signal
  });

  function failed(event) {
    var detail = event.detail || {};
    if (detail.xhr && detail.xhr.getResponseHeader('X-Mise')) return; // Mise answered, with an error: errors.js says so
    wentOffline();
    if (weekOf(detail.elt) && keep(detail.elt)) event.stopImmediatePropagation(); // kept, so no "weren't saved"
  }
  document.addEventListener('htmx:sendError', failed);
  document.addEventListener('htmx:responseError', failed);
  document.addEventListener('htmx:timeout', failed);
  document.addEventListener('htmx:afterSwap', function () { if (waiting().length > 0) showTicks(); });

  // ---- Coming back ----

  function live(url, options) {
    var stop = new AbortController();
    var timer = setTimeout(function () { stop.abort(); }, 8000);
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

  async function reconnect() {
    if (sending || (!offline && waiting().length === 0)) return;
    sending = true;
    try {
      if (!(await live('/health/live')).response.ok) return;
      var ticks = waiting();
      var weeks = Array.from(new Set(ticks.map(function (tick) { return tick.week; })));
      for (var week of weeks) {
        try { await sendWeek(week, ticks.filter(function (tick) { return tick.week === week; })); } catch (e) { /* they wait for next time */ }
      }
      offline = false;
      bar();
      // The saved copy makes way for the real page, but not while someone is typing or has a sheet open.
      if ((saved || (ticks.length > 0 && document.getElementById('shopping-list'))) && !busy()) location.reload();
    } catch (e) {
      wentOffline();
    } finally {
      sending = false;
    }
  }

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

  var saving = null;
  function save() {
    clearTimeout(saving);
    saving = setTimeout(function () {
      if (!offline && navigator.serviceWorker && navigator.serviceWorker.controller) navigator.serviceWorker.controller.postMessage('save');
    }, 1500);
  }

  // Signing out leaves nothing behind: sw.js drops the pages, this drops the ticks.
  document.addEventListener('submit', function (event) {
    if (event.target instanceof HTMLFormElement && event.target.getAttribute('action') === '/signout') localStorage.removeItem(QUEUE);
  });
  document.addEventListener('htmx:afterRequest', function (event) {
    var config = event.detail.requestConfig;
    if (event.detail.successful && config && String(config.verb).toLowerCase() !== 'get') save();
  });

  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('/sw.js', { updateViaCache: 'none' }).catch(function () { /* no offline, nothing else changes */ });
    navigator.serviceWorker.addEventListener('controllerchange', save);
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

  function start() {
    var card = document.getElementById('install');
    if (card && installed) card.hidden = true;
    showTicks();
    reconnect();
    save();
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
