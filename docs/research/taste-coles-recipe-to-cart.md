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
exists (body not observed). Same caveat: this is Taste's partner access, not something Mise should depend on.

## Not yet determined

The final Coles deep-link URL and parameter format (following the redirect may change a real trolley, so it waits
for a deliberate test), whether Coles needs sign-in first, and the swap/pantry request bodies.

## What this means for Mise

- Don't build on Northfork or Taste's partner identity: it is their commercial arrangement, even though the token
  is anonymous.
- The reusable idea is the **Coles deep link** (stockcodes + quantities, filled by coles.com.au in the family's own
  session). If Coles exposes it publicly, Mise could generate that link from its product links instead of (or
  before) ADR-0001's extension calling `PATCH /api/bff/trolley/store/{storeId}`. Revisit ADR-0001 once the link
  format is confirmed and the Coles terms are checked.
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
