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

Everything Coles-specific sits behind one flag, the `Coles` configuration section (`ColesOptions`): `Enabled` gates the integration, and `PartnerHost` (default `mise`) is the name the trolley link gives as where the visit came from (D7). The flag is **off by default**, so a stock install exposes nothing Coles-specific; ours turns it on in `deploy/docker-compose.yml`. Behind it: the shopping list's `coles_trolley` and marking a week `SHOPPED_VIA_COLES` (`SetShoppingListShopped` refuses it with `FAILED_PRECONDITION` while the flag is off). Product links to coles.com.au are **not** behind it (changed 2026-12-20: they were at first): a link is an address the household pastes, and Mise never contacts the shop.

### D7 — A link fills the trolley; no extension for now (2026-12-23)

Coles accepts a list in an address: `https://coles.com.au/ext-cart?cid=mise:referral:recipes&product_ids={stockcode}_{quantity},…` ([research](../research/taste-coles-recipe-to-cart.md)). Opened in the family's own browser it adds those products to their trolley; tried on a real trolley on 2026-12-23, under Mise's own name. Mise writes that address (`ColesTrolleyLink`) from what's still to buy and its product links, and the shopping page shows it as "Send to Coles" to parents. Mise itself still never calls Coles and holds nothing of theirs (D2).

This replaces the extension of D1 and D3 as the first way to fill the trolley. The extension stays the plan only if the link stops working or falls short. Coles **adds** what the link names to what's in the trolley, so `SendToColes` remembers the packs sent for a week (`coles_sends`) and gives only what's new since; "Send it all again" is there for when it never arrived. What Mise can't do this way is read the trolley back, so the shopper checks it there.

### D8 — Products are found in the family's own browser and sent back (2026-12-23)

(Since D9 this is the way for what the search in Mise doesn't have.) Coles answers a plain request from a server with a bot check, and its search only answers its own pages, so Mise doesn't call it, disguise itself or borrow anyone's session (D2). Instead "Find on Coles" opens Coles' search for the ingredient in the shopper's browser, and they send the product they pick back: Android's share sheet (`share_target` in the manifest), a paste, or a bookmark that passes on the page's address. Everything Mise needs (stockcode, name, pack size) is in that address. `/products/shared` is a GET any site could open, so it only fills in the form; nothing is saved until they tap Save.

### D9 — "Find on Coles" shows products inside Mise (2026-12-23)

Sending a product back is slow on a phone, so "Find on Coles" lists products in Mise, and one tap links one. They come from the product search behind recipe sites' "Shop at Coles" button ([research](../research/taste-coles-recipe-to-cart.md)), asked by Mise's server under the name in `Coles:SearchPartner` (empty, the default, is no search; ours sets it in `deploy/docker-compose.yml`). It gets the words searched for and a store number, only when someone searches; its token is kept in memory only. `ProductRanking` puts the products in order, since the search doesn't. Each has its photo, which the shopper's browser loads straight from Coles' public picture server (`productimages.coles.com.au`, by stockcode); the addresses the search gives are behind a bot check, so they aren't used.

Everything a search finds is kept in Postgres (`ProductCache`: `shop_products`, `product_searches`, `product_search_results`), and the same words are answered from it for 30 days, a day when nothing was found. Old prices are fine here. If the search stops answering, what was kept still does, whatever its age. The token isn't kept.

It isn't all of Coles' range, its prices are for a general store, and it doesn't say what's in stock, so D8 stays for the rest. Not chosen: Coles' own search from the server (it would mean passing for a browser to get by its bot check), an iframe (Coles forbids it) and a browser extension (no use on phones). Revisit if the search stops answering: Mise says so and D8 still works.

## Why the deviation from ARCH-070

The trolley can only be filled from inside an authenticated Coles page. Mise's own web UI (ADR-0002) cannot run there. Everything else in Mise stays on the platform defaults.

## Revisit when

- Coles publishes a supported API for third-party trolley access.
- The endpoints change so often that the extension costs more to keep alive than the links fallback saves.
- Coles changes or withdraws the link. Before building the extension instead, check Coles's terms of service for it.

## Consequences

- **Positive.** No Coles credentials in our system. Breakage is confined to one small component, and the fallback keeps the feature usable.
- **Negative.** A second front-end technology to maintain, and a manual install per browser. It depends on undocumented endpoints that will break without warning.
