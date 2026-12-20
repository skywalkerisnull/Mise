# ADR-0001 — Filling the Coles trolley

## Status

Accepted
**Date:** 2026-12-17
**Deviates from:** ARCH-070 (Blazor Server + MudBlazor by default), for the trolley-fill component only

## Context

Mise turns a week's meal plan into a shopping list, and the shopping list should end up in the family's Coles online trolley. Coles has no public API for this.

Open-source meal planners that do it rely on undocumented coles.com.au web endpoints:

- `PATCH /api/bff/trolley/store/{storeId}` with a product id (the stockcode in the product URL) and a quantity. The quantity **sets** the line total rather than adding to it. A plain cookie-based request is rejected (401); it needs the auth headers the site sends in its own requests.
- `/api/bff/products` for search. Versioned `_next` data paths embed the current `__NEXT_DATA__.buildId`.

Prior art: common-origin/meal-agent #184/#188, sora4222/smart-home-groceries-listing #3, aramosJRV/meal-planner #23/#29.

These endpoints can change without notice. Calling them from our server would also mean holding the family's Coles credentials or session tokens.

## Decision

### D1 — Mise owns the list; the browser fills the trolley

The Mise backend produces the shopping list, with each item resolved to a Coles stockcode and quantity. A small browser extension runs in the family's own logged-in coles.com.au tab. It fetches the list from Mise and applies it to the trolley there.

### D2 — The server never holds Coles credentials

No Coles username, password, cookie or token is stored by Mise or sent to it.

### D3 — Read, then set

The extension reads the current trolley, computes each line's target quantity, and sets it. It then re-reads the trolley to confirm the result and reports any line that did not land back to Mise.

### D4 — Links as the fallback

When the extension fails or is not installed, Mise shows each item as a link to its Coles product or search page, so the shopper can add it by hand.

### D5 — Stockcode mapping is Mise data

The mapping from an ingredient to a preferred Coles product is stored and edited in Mise. It is not re-derived on every run. This is `ProductLinkService`: a household default per ingredient, which a recipe can override.

### D6 — The whole integration is behind a feature flag

Everything Coles-specific sits behind one flag, the `Coles` configuration section (`ColesOptions`): `Enabled` gates the integration, and `PartnerHost` (default `mise`) is the partner identity it would present as (reserved: nothing reads it yet). The flag is **off by default**: Mise is internet-facing, the extension isn't built, and the Coles terms of service haven't been checked (see "Revisit when"), so a stock install exposes nothing Coles-specific. It is turned on, per environment, once the integration is ready. Behind it so far: the extension marking a week `SHOPPED_VIA_COLES` (`SetShoppingListShopped` refuses it with `FAILED_PRECONDITION` while the flag is off). Product links to coles.com.au are **not** behind it (changed 2026-12-20: they were at first): a link is an address the household pastes, and Mise never contacts the shop. Any later Coles surface (the trolley push) reads the same flag.

## Why the deviation from ARCH-070

The trolley can only be filled from inside an authenticated Coles page. Mise's own web UI (ADR-0002) cannot run there. Everything else in Mise stays on the platform defaults.

## Revisit when

- Coles publishes a supported API for third-party trolley access.
- The endpoints change so often that the extension costs more to keep alive than the links fallback saves.
- Coles's terms of service turn out to prohibit this use. This has not been checked yet; check it before shipping the extension.

## Consequences

- **Positive.** No Coles credentials in our system. Breakage is confined to one small component, and the fallback keeps the feature usable.
- **Negative.** A second front-end technology to maintain, and a manual install per browser. It depends on undocumented endpoints that will break without warning.
