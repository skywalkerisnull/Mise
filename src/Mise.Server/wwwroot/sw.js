// Mise's service worker (ADR-0006, ADR-0007): Mise without a connection. Network first, always: a saved copy is only used
// when Mise doesn't answer. Saved are this and next week's plan and shopping list, and everything /offline/data lists:
// the recipes (this week's meals first), each day, the freezer, the pantry and so on. Each has a stamp, so only what has
// changed is fetched again. Cooking needs sums, not pages: /cook, the start sheet and cook mode get offline-cook.html,
// which works them out on the phone (js/cook-calc.js, js/offline-cook.js).
//
// "Doesn't answer" includes answers that aren't Mise's: away from home the proxy says 403 itself, and a café's Wi-Fi
// has its own login page. Mise marks every response with X-Mise, so anything without it counts as offline.
// Updates are forced. The server writes the build's id into VERSION, so every deploy is a different worker. Each response
// also says which build answered (X-Mise): the moment that isn't VERSION, this worker fetches its replacement, which loads
// every file afresh into a cache of its own, takes over without waiting, deletes the old cache, saves the weeks again and
// tells every open page to reload. To get rid of it altogether, deploy a sw.js that deletes the caches and unregisters.
//
// htmx requests and the API are never touched here; changes made offline are kept and sent by js/pwa.js.
'use strict';

const VERSION = '__MISE_VERSION__';
const SHELL = 'mise-shell-' + VERSION;
const PAGES = 'mise-pages-v1';
const SLOW = 5000;
const OFFLINE = '/offline.html';
const COOK = '/offline-cook.html';
const DATA = '/offline/data';
const FILES = [
  OFFLINE, COOK, '/manifest.webmanifest', '/css/mise.css', '/fonts/rubik-latin-wght-normal.woff2', '/icons/icon-192.png', '/icons/favicon-32.png',
  '/js/htmx.min.js', '/js/pwa.js', '/js/cook-calc.js', '/js/offline-cook.js', '/js/cook-sound.js', '/js/kitchen-timers.js', '/js/roast-timer.js', '/js/panel.js',
  '/js/search-select.js', '/js/board.js', '/js/errors.js', '/js/theme.js', '/js/notifications.js', '/js/find-product.js',
];

// Goes up at sign-out, so a page being saved just then isn't put back.
let signedOut = 0;

self.addEventListener('install', (event) => {
  event.waitUntil(caches.open(SHELL).then((cache) => cache.addAll(FILES.map((file) => new Request(file, { cache: 'reload' })))).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    for (const name of await caches.keys()) if (name !== SHELL && name !== PAGES) await caches.delete(name);
    // The page is asked for while this worker wakes up, which on a phone can take a while (Safari 15.4+, Chrome).
    if (self.registration.navigationPreload) await self.registration.navigationPreload.enable().catch(() => { /* not supported */ });
    await self.clients.claim();
    // Each page reloads, and asks for the pages to be saved again once nobody is tapping (js/pwa.js).
    for (const client of await self.clients.matchAll({ type: 'window' })) client.postMessage({ version: VERSION });
  })());
});

// A notification from Mise (Web Push, sent by the server's notifications): { title, body, url, tag }. One with the tag of
// one still showing replaces it (the same timer, the same meal). Every push must show something (iOS stops sending
// otherwise), so one that can't be read still says it's from Mise.
self.addEventListener('push', (event) => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch { /* not JSON: shown plainly */ }
  const options = {
    body: typeof data.body === 'string' ? data.body : '',
    icon: '/icons/icon-192.png',
    badge: '/icons/icon-192.png',
    data: { url: typeof data.url === 'string' && data.url.startsWith('/') && !data.url.startsWith('//') ? data.url : '/' },
  };
  if (typeof data.tag === 'string' && data.tag) { options.tag = data.tag; options.renotify = true; }
  event.waitUntil(self.registration.showNotification(typeof data.title === 'string' && data.title ? data.title : 'Mise', options));
});

// Tapped: to Mise's open window, taken to the notification's page (cook mode, the plan's day, the Cook tab), else a new one.
self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const url = new URL(event.notification.data && event.notification.data.url || '/', self.location.origin).href;
  event.waitUntil((async () => {
    const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    const open = windows.find((client) => new URL(client.url).origin === self.location.origin);
    if (open) {
      const focused = await open.focus();
      if (focused && focused.url !== url && 'navigate' in focused) return focused.navigate(url).catch(() => self.clients.openWindow(url));
      return focused;
    }
    return self.clients.openWindow(url);
  })());
});

self.addEventListener('message', (event) => {
  if (event.data === 'save') event.waitUntil(saveAll());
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
  if (request.headers.has('X-Mise-Live')) return;
  if (request.method === 'POST' && request.mode === 'navigate') event.respondWith(post(request));
  if (request.method !== 'GET') return;
  if (request.mode === 'navigate') event.respondWith(page(event, url));
  else if (url.pathname === DATA || /^\/offline\/recipes\//.test(url.pathname)) event.respondWith(data(request, url.pathname));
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

// A file named by its content (?v=) or a font never changes, so a kept one is used without asking.
async function asset(event) {
  const cache = await caches.open(SHELL);
  const url = new URL(event.request.url);
  const fixed = url.searchParams.has('v') || url.pathname.startsWith('/fonts/');
  if (fixed) {
    const kept = await cache.match(event.request);
    if (kept) return kept;
  }
  try {
    const response = await fetch(event.request, { cache: fixed ? 'default' : 'no-cache' });
    if (response.ok && isMise(response)) {
      // Only what the server says is that content: mid-deploy, the other build answers with its own.
      if (!url.search || /immutable/.test(response.headers.get('Cache-Control'))) event.waitUntil(cache.put(event.request, response.clone()));
      return response;
    }
    return (await cache.match(url.pathname)) || response;
  } catch (error) {
    const saved = await cache.match(url.pathname);
    if (saved) return saved;
    throw error;
  }
}

// A form post with nobody to answer it: say so in Mise's own words.
async function post(request) {
  try {
    const response = await fetch(request);
    if (response.type === 'opaqueredirect' || isMise(response)) return response;
  } catch { /* offline */ }
  return shell(OFFLINE);
}

async function data(request, key) {
  try {
    const response = await fetch(request);
    if (isMise(response)) return response;
  } catch { /* offline */ }
  return (await (await caches.open(PAGES)).match(key)) || Response.error();
}

async function page(event, url) {
  const key = keyOf(url);
  const started = Date.now();
  const generation = signedOut;
  // Asked for by the browser while this worker woke up, where it can (navigation preload).
  const preloaded = event.preloadResponse ? event.preloadResponse.catch(() => undefined) : Promise.resolve(undefined);
  const network = preloaded.then((response) => response || fetch(event.request)).then((response) => {
    // A redirect (to sign in) can't be read here: the browser follows it.
    if (response.type === 'opaqueredirect') return response;
    if (!isMise(response)) return null;
    if (key && WEEK.test(key) && keepable(url)) event.waitUntil(store(key, response.clone(), generation, started));
    return response;
  }, () => null);

  const saved = (key && await load(key)) || (COOKING.test(url.pathname) ? await shell(COOK) : null);
  const slow = saved ? new Promise((resolve) => setTimeout(resolve, SLOW, null)) : network;
  if (saved) event.waitUntil(network);
  return (await Promise.race([network, slow])) || saved || shell(OFFLINE);
}

const ID = '[0-9a-fA-F-]{36}';
const DAY = '\\d{4}-\\d\\d-\\d\\d';
const WEEK = new RegExp(`^/(plan|shopping)/${DAY}$`);
// What offline-cook.html can stand in for.
const COOKING = new RegExp(`^/cook(/offline|/sessions/${ID}(/.*)?)?$|^/recipes/${ID}/prep$|^/plan/${DAY}/add$`);
const SAVED = new RegExp(`^/(plan/${DAY}/day/${DAY}|recipes(/${ID})?|freezer|pantry|takeaway|people|roasts|more)$`);

// A page with no data of its own, told that it stands in for another.
async function shell(file) {
  const saved = await caches.match(file);
  if (!saved) return Response.error();
  const html = (await saved.text()).replace('<html ', '<html data-offline ');
  return new Response(html, { headers: { 'Content-Type': 'text/html; charset=utf-8' } });
}

// Weeks run Saturday to Friday; any date in one addresses it, and /plan and /shopping are this week's.
function weekOf(date) {
  const start = new Date(date.getFullYear(), date.getMonth(), date.getDate() - ((date.getDay() + 1) % 7));
  const two = (n) => String(n).padStart(2, '0');
  return `${start.getFullYear()}-${two(start.getMonth() + 1)}-${two(start.getDate())}`;
}

function keyOf(url) {
  if (url.pathname === '/') return '/plan/' + weekOf(new Date());
  if (url.pathname === '/settings') return '/more';
  if (SAVED.test(url.pathname)) return url.pathname;
  const match = /^\/(plan|shopping)(?:\/(\d{4})-(\d\d)-(\d\d))?\/?$/.exec(url.pathname);
  if (!match) return null;
  return `/${match[1]}/` + weekOf(match[2] ? new Date(+match[2], match[3] - 1, +match[4]) : new Date());
}

// Not a page with an error or a search on it.
const keepable = (url) => [...url.searchParams.keys()].every((name) => name === 'view');

// Two saves can overlap: the one asked for last is kept.
async function store(key, response, generation, started, stamp) {
  if (!response.ok || response.redirected) return null;
  const body = await response.text();
  if (generation !== signedOut) return null;
  const cache = await caches.open(PAGES);
  const saved = await cache.match(key);
  if (saved && Date.parse(saved.headers.get('X-Saved')) > started) return null;
  const headers = { 'Content-Type': response.headers.get('Content-Type'), 'X-Saved': new Date(started).toISOString(), 'X-Stamp': stamp || '' };
  await cache.put(key, new Response(body, { headers }));
  return body;
}

// A saved page says so on <html>, which js/pwa.js turns into the "You're offline" bar.
async function load(key) {
  const saved = await (await caches.open(PAGES)).match(key);
  if (!saved) return null;
  const html = (await saved.text()).replace('<html ', `<html data-saved="${saved.headers.get('X-Saved')}" `);
  return new Response(html, { headers: { 'Content-Type': 'text/html; charset=utf-8' } });
}

// One at a time; asked again meanwhile, it goes once more at the end.
let saving = null;
let again = false;
function saveAll() {
  if (saving) {
    again = true;
    return saving;
  }
  saving = (async () => {
    do {
      again = false;
      await saveOnce();
    } while (again);
  })().catch(() => { /* offline, or signed out: keep what's saved */ }).finally(() => { saving = null; });
  return saving;
}

async function saveOnce() {
  const generation = signedOut;
  const get = async (key, stamp) => {
    const started = Date.now();
    const response = await fetch(key, { credentials: 'same-origin' });
    if (!isMise(response)) throw new Error('not Mise');
    return store(key, response, generation, started, stamp);
  };

  const now = new Date();
  const weeks = [weekOf(now), weekOf(new Date(now.getFullYear(), now.getMonth(), now.getDate() + 7))];
  const keep = new Set([DATA]);
  for (const week of weeks) for (const kind of ['shopping', 'plan']) keep.add(`/${kind}/${week}`);
  await Promise.all([...keep].filter((key) => key !== DATA).map((key) => get(key)));
  const text = await get(DATA);
  if (!text) return;

  const cache = await caches.open(PAGES);
  const queue = [];
  for (const { url, stamp } of JSON.parse(text).saves) {
    keep.add(url);
    const saved = await cache.match(url);
    if (!saved || saved.headers.get('X-Stamp') !== stamp) queue.push([url, stamp]);
  }
  // A few at a time, in order; one that fails is tried again next time.
  await Promise.all([1, 2, 3].map(async () => {
    while (queue.length > 0 && generation === signedOut) {
      const [url, stamp] = queue.shift();
      await get(url, stamp);
    }
  }));
  for (const request of await cache.keys()) if (!keep.has(new URL(request.url).pathname)) await cache.delete(request);
}
