// Mise's service worker (ADR-0006): the week's plan and shopping list can be read with no connection. Network first,
// always: a saved copy is only used when Mise doesn't answer. Pages are saved for this week and next; nothing else is.
//
// "Doesn't answer" includes answers that aren't Mise's: away from home the proxy says 403 itself, and a café's Wi-Fi
// has its own login page. Mise marks every response with X-Mise, so anything without it counts as offline.
// Updates are forced. The server writes the build's id into VERSION, so every deploy is a different worker. Each response
// also says which build answered (X-Mise): the moment that isn't VERSION, this worker fetches its replacement, which loads
// every file afresh into a cache of its own, takes over without waiting, deletes the old cache, saves the weeks again and
// tells every open page to reload. To get rid of it altogether, deploy a sw.js that deletes the caches and unregisters.
//
// Form posts, htmx requests and the API are never touched here; ticks made offline are kept and sent by js/pwa.js.
'use strict';

const VERSION = '__MISE_VERSION__';
const SHELL = 'mise-shell-' + VERSION;
const PAGES = 'mise-pages-v1';
const SLOW = 5000;
const OFFLINE = '/offline.html';
const FILES = [
  OFFLINE, '/manifest.webmanifest', '/css/mise.css', '/fonts/rubik-latin-wght-normal.woff2', '/icons/icon-192.png', '/icons/favicon-32.png',
  '/js/htmx.min.js', '/js/pwa.js', '/js/cook-sound.js', '/js/kitchen-timers.js', '/js/roast-timer.js', '/js/panel.js',
  '/js/search-select.js', '/js/board.js', '/js/errors.js', '/js/theme.js',
];

// Goes up at sign-out, so a page being saved just then isn't put back.
let signedOut = 0;

self.addEventListener('install', (event) => {
  event.waitUntil(caches.open(SHELL).then((cache) => cache.addAll(FILES.map((file) => new Request(file, { cache: 'reload' })))).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    for (const name of await caches.keys()) if (name !== SHELL && name !== PAGES) await caches.delete(name);
    await self.clients.claim();
    for (const client of await self.clients.matchAll({ type: 'window' })) client.postMessage({ version: VERSION });
    await saveWeeks();
  })());
});

self.addEventListener('message', (event) => {
  if (event.data === 'save') event.waitUntil(saveWeeks());
});

self.addEventListener('fetch', (event) => {
  const request = event.request;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  if (request.method === 'POST' && url.pathname === '/signout') {
    signedOut++;
    event.waitUntil(caches.delete(PAGES));
    return;
  }
  if (request.method !== 'GET' || request.headers.has('X-Mise-Live')) return;
  if (request.mode === 'navigate') event.respondWith(page(event, url));
  else if (/^\/(css|js|fonts|icons)\/|^\/manifest\.webmanifest$/.test(url.pathname)) event.respondWith(asset(event));
});

// Whether Mise itself answered; and if it's another build than this worker, get that build's worker (asked for once).
let asked = VERSION;
function isMise(response) {
  const version = response.headers.get('X-Mise');
  if (version && version !== VERSION && version !== asked) {
    asked = version;
    self.registration.update().catch(() => { asked = VERSION; });
  }
  return version !== null;
}

async function asset(event) {
  const cache = await caches.open(SHELL);
  try {
    const response = await fetch(event.request, { cache: 'no-cache' });
    if (response.ok && isMise(response)) {
      event.waitUntil(cache.put(event.request, response.clone()));
      return response;
    }
    return (await cache.match(event.request)) || response;
  } catch (error) {
    const saved = await cache.match(event.request);
    if (saved) return saved;
    throw error;
  }
}

async function page(event, url) {
  const key = keyOf(url);
  const started = Date.now();
  const generation = signedOut;
  const network = fetch(event.request).then((response) => {
    // A redirect (to sign in) can't be read here: the browser follows it.
    if (response.type === 'opaqueredirect') return response;
    if (!isMise(response)) return null;
    if (key && keepable(url)) event.waitUntil(store(key, response.clone(), generation, started));
    return response;
  }, () => null);

  const saved = key ? await load(key) : null;
  const slow = saved ? new Promise((resolve) => setTimeout(resolve, SLOW, null)) : network;
  if (saved) event.waitUntil(network);
  return (await Promise.race([network, slow])) || saved || (await caches.match(OFFLINE)) || Response.error();
}

// Weeks run Saturday to Friday; any date in one addresses it, and /plan and /shopping are this week's.
function weekOf(date) {
  const start = new Date(date.getFullYear(), date.getMonth(), date.getDate() - ((date.getDay() + 1) % 7));
  const two = (n) => String(n).padStart(2, '0');
  return `${start.getFullYear()}-${two(start.getMonth() + 1)}-${two(start.getDate())}`;
}

function keyOf(url) {
  if (url.pathname === '/') return '/plan/' + weekOf(new Date());
  const match = /^\/(plan|shopping)(?:\/(\d{4})-(\d\d)-(\d\d))?\/?$/.exec(url.pathname);
  if (!match) return null;
  return `/${match[1]}/` + weekOf(match[2] ? new Date(+match[2], match[3] - 1, +match[4]) : new Date());
}

// Not a page with an error or a search on it.
const keepable = (url) => [...url.searchParams.keys()].every((name) => name === 'view');

// Two saves can overlap: the one asked for last is kept.
async function store(key, response, generation, started) {
  if (!response.ok || response.redirected) return;
  const html = await response.text();
  if (generation !== signedOut) return;
  const cache = await caches.open(PAGES);
  const saved = await cache.match(key);
  if (saved && Date.parse(saved.headers.get('X-Saved')) > started) return;
  await cache.put(key, new Response(html, { headers: { 'Content-Type': 'text/html; charset=utf-8', 'X-Saved': new Date(started).toISOString() } }));
}

// A saved page says so on <html>, which js/pwa.js turns into the "You're offline" bar.
async function load(key) {
  const saved = await (await caches.open(PAGES)).match(key);
  if (!saved) return null;
  const html = (await saved.text()).replace('<html ', `<html data-saved="${saved.headers.get('X-Saved')}" `);
  return new Response(html, { headers: { 'Content-Type': 'text/html; charset=utf-8' } });
}

async function saveWeeks() {
  const now = new Date();
  const weeks = [weekOf(now), weekOf(new Date(now.getFullYear(), now.getMonth(), now.getDate() + 7))];
  const generation = signedOut;
  for (const week of weeks) {
    for (const key of [`/shopping/${week}`, `/plan/${week}`]) {
      try {
        const started = Date.now();
        const response = await fetch(key, { credentials: 'same-origin' });
        if (isMise(response)) await store(key, response, generation, started);
      } catch { /* offline, or signed out: keep what's saved */ }
    }
  }
  const cache = await caches.open(PAGES);
  for (const request of await cache.keys()) {
    if (new URL(request.url).pathname.split('/')[2] < weeks[0]) await cache.delete(request);
  }
}
