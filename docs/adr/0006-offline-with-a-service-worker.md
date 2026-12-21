# ADR-0006 — Offline reading with a service worker

## Status

Accepted
**Date:** 2026-12-20

## Context

Mise is installed on the family's phones and used in shops, where signal is poor. Until Entra ID replaces the mock sign-in
the proxy also answers 403 to anything outside the house, so the shopping list is needed exactly where Mise can't be reached.
ADR-0002 keeps rendering on the server: there is no client-side app to run offline.

## Decision

- **D1: save rendered pages.** `sw.js` keeps the rendered `/plan/{week}` and `/shopping/{week}` pages for this week and next.
  Nothing else is saved; other pages show `offline.html`. The worker never answers the API, htmx or form posts.
- **D2: network first, always.** A saved copy is used only when Mise fails to answer, or takes over 5 seconds. A response
  without the `X-Mise` header isn't Mise's and counts as no answer.
- **D3: only shopping ticks are written offline.** `js/pwa.js` keeps the last answer per item in localStorage and posts them
  through the normal form endpoint when Mise answers, with a fresh antiforgery token. The last answer sent wins, as it does
  online. Everything else says it wasn't saved.
- **D4: a deploy replaces the client.** The build's id (`AppVersion`) is in the page, on every response and
  written into the worker. A worker that sees another id on a response fetches its replacement, which takes over at once with
  a cache of its own, deletes the old one and makes every open page reload. A page also asks for itself when the app is looked
  at. Someone mid-edit or cooking gets an "Update now" bar, and the reload as soon as they finish. Scripts and the stylesheet are
  linked by a hash of their content (`AssetVersions`) and kept for good; asked for by their plain name they are `no-cache`.
- **Saving waits for quiet.** The pages are saved again after a change, an update, or a page load at most every 5 minutes, and
  only once the screen has been left alone for 4 seconds: on an iPhone the worker's saving held up the next page by 100–300 ms
  (measured with `PageTiming`).
- **D5: signing out clears the device**: the saved pages and any unsent ticks.

## Consequences

- The household's plan and shopping list are readable on an unlocked phone without signing in, until sign-out.
- iOS has no background sync: ticks are sent when the app is next open and online.
- A broken worker is fixed by the next deploy. To remove it, deploy a `sw.js` that deletes the caches and unregisters.

## Revisit when

Offline needs more than ticks (planning, recipes), or the list is wanted live in the shop, which needs Entra ID first.
