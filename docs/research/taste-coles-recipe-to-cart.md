# How taste.com.au sends recipes to Coles (observed 2026-12-19)

Source: live inspection in a real browser (Forge session 26763801-fdcb-45f2-90f9-3cd1969c5681). Read-only; no
tokens or personal data recorded.

## Mechanism

- **Widget**: a third-party recipe-to-cart vendor, **Northfork** (`widgets.northfork.se/dist/northfork.widgets.js`,
  `nfw-*` classes). Page anchors: `div.nfw-add-to-cart[data-recipe-id][data-portions][data-customer-id]` and
  `div.nfw-cart[data-username=taste][data-store-id=<Coles store>][data-cart-type=drawer]`.
- **Auth**: anonymous, partner-level. `POST https://content-cart-api-prod-au-auth.northfork.se/token` with
  `{"host":"taste"}` returns a 24 h Cognito JWT (username `taste`, product provider Coles,
  `pushToCartLinkType: "deep"`). No key or user login. The visitor is just a 32-hex `customerId` on the page.
- **API** (`https://content-cart-api-prod-au.northfork.se`, Bearer token):
  `GET /recipes/{id}` (ingredients with `productIds`), `POST /recipes/resolve` (match to a store's products),
  `GET /products/search`, `GET /stores`, carts: `POST /carts`, `GET /carts?customerId=…`, `PATCH /carts/{id}`,
  `POST /carts/{id}/recipes`, `DELETE /carts/{id}/recipes/{recipeId}`, `PUT|PATCH /carts/{id}/products`.
  A cart line carries `externalId` (7-digit, likely the Coles stockcode), `ean`, `quantity`, `size`,
  `unitOfOrder`, `isCommon` (pantry staple), `strategy`, price.
- **The shopping list lives in Northfork's cart**, not in Coles. Swap, quantities and "Pantry staples" exclusion
  are Northfork features.
- **Handoff**: "Shop now at Coles" opens `…/carts/{cartId}/href/impact`, a 302 redirect through the Impact
  affiliate network to a **Coles deep link**. Northfork never writes the Coles trolley; coles.com.au does it in the
  shopper's own session after the redirect.

## Product search (observed)

`GET /products/search?storeId={colesStoreId}&storeProvider=coles&query={text}` (or `externalProductIds=a,b`)
returns up to 25 items: `external_id` (Coles stockcode), `ean`, title/brand, `grocery_name` (Northfork's normalised
ingredient, e.g. "Chicken breast skinless fillet"), images, price in cents with unit price, pack `size`, dietary
attributes, and a `substitute_identifier` (likely the Swap group). It is a curated, ingredient-tagged subset, not
the full Coles catalogue (5 results for chicken breast fillets, 9 for balsamic vinegar). `POST /recipes/resolve`
exists (body not observed).

Tried with 24 of the family's ingredients on 2026-12-23: 20 found the right kind of product, with Coles' own prices for the three checked. `limit` is at most 100 and
`offset` counts pages. Results come by name, not by fit. `GET /stores?zip=…&providers=coles` answers with no stores.

## The Coles deep link (confirmed 2026-12-23)

A throwaway cart holding two products and no recipes (`POST /carts` with `recipes: []` and
`extraProducts: [{id: <stockcode>, quantity}]`), its `href/impact` read without following it, redirects to:

```
https://coles.com.au/ext-cart?cid=taste:referral:recipes&product_ids=5988586_2,8465788_2
```

`product_ids` is a comma-separated list of `{stockcode}_{quantity}`; `cid` names the partner. Nothing else is in it: no
cart id, no token, no store. So Mise can write this link from its own product links, without Northfork.

`cid` is only a label for where the visit came from: the same link with `cid=mise:referral:recipes` fills the trolley just
as well (tried 2026-12-23).

It **adds** to the trolley: opened twice, 2 of each became 4 (tried 2026-12-23).

Not yet known: whether it needs a sign-in first, what it does with a product that's out of stock, and how long a list it takes.

## What this means for Mise

- Mise writes the deep link itself, under its own name (`Coles:PartnerHost`, default `mise`). It uses nothing of Taste's.
- Nothing needs Northfork's API, its token or its cart to fill a trolley. Its product search is the only part that would.
- ADR-0001's extension (`PATCH /api/bff/trolley/store/{storeId}`) is only needed if the link falls short.
- Northfork's model matches Mise's: ingredient → store product with pack size, pantry staples flagged, per-line
  quantity and swap.

## Token endpoint probe (2026-12-19)

Tested `POST https://content-cart-api-prod-au-auth.northfork.se/token`:

- The `host` field is an allowlist, not free-form. `taste` → 200 with a token; `mise`, a random string, and an
  empty value all → 401. Each partner token's `meta.account` fixes its providers (taste → Coles).
- The token is **not origin-gated**. A `taste` token drives `GET /products/search?storeId=…&storeProvider=coles&query=…`
  from a plain server-side request (no `Origin`, `Referer` or browser `User-Agent`): HTTP 200, full product results
  (name, Coles stockcode, EAN, pack size, price). Adding a `taste.com.au` Origin/Referer changes nothing.

No token value was stored.
