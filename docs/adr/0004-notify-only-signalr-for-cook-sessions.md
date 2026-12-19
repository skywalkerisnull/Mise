# ADR-0004 — A notify-only SignalR hub for cook sessions

## Status

Accepted
**Date:** 2026-12-19
**Amends:** ADR-0002 D1 (no SignalR circuit)
**Carve-out under:** ARCH-010 (a shape gRPC-JSON transcoding cannot express)

## Context

A cook session is several people cooking one recipe together, each on their own phone or on the kitchen
laptop. They claim steps, tick ingredients and steps, and run shared timers. Each of them needs to see the
others' ticks and claims within a second, or two people end up dicing the same onion.

ADR-0002 D1 rules out SignalR, because an interactive Blazor circuit holds each user's state on the server and
stalls the page when a phone's connection drops. Polling instead would mean every phone in the kitchen asking
for the whole session every second for an hour, almost always to hear that nothing changed. That is wasteful
and still slower than a push.

What the pages need is only a nudge: "session 42 is now at version 17". They already know how to fetch the
session, because that is how they load it.

## Decision

### D1 — One notify-only hub

One SignalR hub, `/hubs/cook` (`CookHub`), may notify open pages that a cook session changed.

- It needs a signed-in member (`MisePolicies.Member`), using the page's cookie. A bearer token is accepted on
  `/hubs` too, for the integration tests and the Coles extension. An unauthenticated request gets 401, never a
  sign-in redirect.
- Each session has a group, `cook-session:{id}`.
- The client can call one method, `Watch(sessionId)`, which adds the connection to that session's group after
  checking the session exists. It answers the session's current version (the same number `changed` carries), so a
  page whose session changed while it loaded, or while it was offline, knows it is behind and re-fetches.
- The server sends one message, `changed(sessionId, version)`, after every committed change to the session.
  `version` goes up by one with every change, so a page that already shows that version does nothing.

The hub carries no session state, in either direction.

### D2 — State changes stay REST and form posts

Every change to a session (start, join, claim, release, complete, tick, timers, finish) is a transcoded
`CookSessionService` RPC, called by the web through `MiseApiClient` and by the browser as a form post or an
htmx request. The hub never accepts a state change. A page that hears `changed` re-fetches its live region
with htmx, from the same endpoint a refresh would use.

### D3 — Pages work without it

Without JavaScript, or with the hub down, every cook page still works: each action is a plain form post or
GET, and a refresh shows the other cooks' changes. The step, all-steps and ingredients pages carry a
`<noscript>` 30-second refresh. The finish page does not, so a half-typed note is never lost. Timers count down
from server-stored end times, so a page that missed notifications agrees with the others as soon as it
re-reads.

### D4 — No Blazor circuit, no render mode

The hub is plain ASP.NET Core SignalR, mapped beside the static SSR pages. Components stay static SSR: never
`@rendermode`, a circuit or WebAssembly. The browser client (`wwwroot/js/signalr.min.js`, vendored) loads only
on cook mode pages and the Cook tab (for its kitchen timers, D6).

### D5 — The ARCH-010 carve-out

The API is proto-first and transcoded (ARCH-001–005), and transcoding cannot express a server push. The hub is
the documented carve-out for that one push channel. It is not an API. It exposes nothing a client can read or
change that `CookSessionService` doesn't, and `cook_sessions.proto` names it in its service comment. No other
hand-written endpoint sits beside the transcoded routes.

### D6 — Kitchen timers on the same hub (added 2026-12-19)

Kitchen timers (`KitchenTimerService`, `kitchen_timers.proto`) are free-form countdowns such as "Pasta, 10
minutes", standalone on the Cook tab or made in a cook session. They are part of cooking, so they share this hub
rather than open a second one:

- A second client method, `WatchKitchen()`, adds the connection to the household group `kitchen-timers` and
  answers the timers' current stamp (the latest change, in microseconds; 0 before the first).
- After every committed timer change the server sends `timersChanged(stamp)` to `kitchen-timers` and, for a
  session's timer, to that session's group too. A page whose timers are already at that stamp does nothing; a page
  in both groups hears it twice and re-fetches once.
- As with sessions, it carries no state: the pages re-fetch the timers over HTTP, and every change is a transcoded
  `KitchenTimerService` RPC or a form post. Without JavaScript the pages show each timer's end as a clock time and
  what was left when they rendered, with every button a plain form post.

This is still the one push channel and still cooking-only, so the "Revisit when" below is not yet met.

## Revisit when

- A second live feature wants push, such as the shopping list while two people shop. Then decide whether the hub
  becomes general (`/hubs/live`, one group per resource) rather than adding a second hub.
- The hub starts to carry state, or a client wants to change state through it. That would be a real-time API
  and needs its own decision, not this carve-out.

## Consequences

- **Positive.** Cooks see each other's changes within a second, without polling. There is still no circuit:
  dropping the connection loses only the nudges, and a reconnect re-fetches once. All state changes and their
  validation and authorisation stay in one place, the RPC handlers.
- **Negative.** A second channel to secure and to test (auth, groups, reconnects), and a vendored script to
  keep up to date. Every read re-plans the session and every nudge triggers a re-fetch from every open page,
  which is fine for a household-sized kitchen.
