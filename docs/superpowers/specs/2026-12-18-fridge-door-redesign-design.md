# Fridge door redesign, takeaway, leftovers, people and live cooking

Date: 2026-12-18. Exploration: https://claude.ai/artifact/HM5JnFXi4U9wz1rX5PF5Jt. Screens and flows:
https://claude.ai/artifact/J7oxjV4qYcbtx78cffdtdp. Style guide: the "Mise design system" artifact. Shared stylesheet:
`mise.css` (becomes `wwwroot/css/mise.css`).

## Why

The current UI reads as a template: cream background, one terracotta accent, Georgia headings, and a plan page
that is mostly forms (an add form per slot per day, 21 a week). Nothing tells a planned meal from an option, a
freezer meal or a cooked one. The family also needs nights that aren't cooked from a recipe: **takeaway** and
**leftovers**.

Success: on a phone, anyone in the family can see tonight and the rest of the week at a glance, tell each kind of
meal apart by colour, and a parent can add a dinner in a couple of taps.

## Goals

1. A new look ("Fridge door") across **every** page, in **light and dark**.
2. A plan view built for scanning, phone first.
3. Adding a meal through one sheet instead of per-slot forms.
4. New meal kinds: **takeaway** (from saved places) and **leftovers** (linked to an earlier meal).
5. **People**: who's eating, portions, allergies and dislikes drive servings and warnings.
6. **Live cooking**: a shared cook session several people join; step-by-step mode with scaled ingredients,
   step timers worked out from the start inputs (servings, weight, doneness), claims and ticks synced live.
7. A style guide and component library (design-system artifact now; BlazingStory project in the repo at build).

## Non-goals

- No change to auth, roles, hosting, or the Coles integration.
- No client-side framework; still Blazor static SSR + htmx (ADR-0002). Every action still works as a plain form post.
- No takeaway ordering, prices or menus inside Mise (a place may link out to its menu).

## Anti-goals

- Dark mode that glares: bright solid colour fills on a dark page (rejected twice in mockups).
- Colour as the only signal: every meal kind also has an icon and a word.

## Decisions made with the user

- **Device:** phone first, and a **separate desktop design** (sidebar + planning board + shelf), not the phone stretched.
  Phone navigation is a bottom tab bar: Plan, Recipes, Cook, Shopping, More.
- **Direction:** "Fridge door" (B). Rubik type, navy ink, sunflower / peach / sky / violet meal colours.
- **Dark mode:** near-black ink background; the Tonight card is **outlined** (violet border, not filled); week tiles
  are dark with a **solid colour day block** ("magnet") and the icon in that colour. Light mode mirrors it: white
  Tonight card with violet outline; light-grey tiles with the same colour day blocks.
- **Leftovers:** linked to an earlier meal; that meal's servings for shopping go up so enough is bought.
- **Takeaway:** picked from **saved favourite places**, so kids can vote between places.

## Design system (tokens)

`tokens.css` is replaced; raw colours stay only there (ARCH-071). Light values are the default; dark values apply under
`[data-theme=dark]` and under `prefers-color-scheme: dark` when the theme is `auto`.

| Token | Light | Dark |
|---|---|---|
| ink (text) | #1A2238 | #FFFFFF |
| muted text | #4A5370 | #B5BBD3 |
| page background | #FFFFFF | #0F1220 |
| surface (tiles, inputs) | #F1F2F7 | #1A1E30 |
| raised (chips, round buttons) | #EEF0F6 | #23283D |
| border | #D9DDEA | #33395A |
| recipe | #FFD34E | #FFC800 |
| leftovers | #FFB38A | #FF8A4C |
| freezer | #9FD3F5 | #4DB8FF |
| takeaway / Tonight outline | #7C3AED (outline, chip); #C9B6FF (block) | #A78BFA |
| primary button | navy fill, white text | white fill, ink text |

Meal-kind colours are used **only** for the day block, the type icon and small chips, never as large fills in dark
mode. Text on a colour block is always ink #1A2238 / #0F1220. Check every pairing at 4.5:1 (3:1 for ≥24 px).

Type: **Rubik** 400/500/700/800, **self-hosted** woff2 in `wwwroot/fonts` (no Google Fonts request: privacy and
the internet-facing CSP). Headline 34/800, section 20/800, tile title 17/700, body 15/400, small 13/500.

Shape: tiles 18 px radius, Tonight card 24 px, buttons 14–16 px, chips pill. Touch targets ≥ 44 px.

## Theme switching

- Default `auto` follows the device. A menu control offers Auto / Light / Dark, stored in a `mise-theme` cookie
  (1 year, not httpOnly not needed, SameSite=Lax), set by a plain form post (`POST /theme`) that redirects back.
- The layout reads the cookie server-side and renders `<html data-theme="...">`, so there is no flash.

## Layout and navigation

- Header: "mise" wordmark, Shopping button with the unticked-item count, menu button.
- The menu is a `<details>`-based sheet (no JS needed) listing: Plan, What can we make, Pantry, Freezer, Shopping,
  Recipes, Roast guides (parents), theme switch, signed-in name, Sign out.
- Every page gets the new tokens and components (buttons, chips, tiles, inputs, sheets). Pages: Plan, Shopping, Cook
  (What can we make), Pantry, Freezer, Recipes list/view/edit/prep, Roasts list/edit, Denied, NotFound, Home.
  Structure of non-plan pages stays as it is; they are restyled, not redesigned.

## Plan view

As in the mockups:

1. **Tonight card** (only when the viewed week contains today): label "Tonight · Saturday 19", meal title (34/800),
   kind chip, and up to two actions depending on kind: takeaway → "Open menu" (if the place has a menu link) and
   "Change"; recipe → "Start prepping" (when a roast guide is linked) or "Recipe"; freezer / leftovers → "Change".
   No dinner tonight → "Nothing planned for tonight" with "Add dinner".
2. **Week header** "Rest of the week" (or "This week" when today isn't in it) with previous/next week buttons.
3. **One tile per remaining day**, dinner only: day block (colour by kind), title, one line of detail
   ("Recipe · serves 6 + 4 for Monday", "Leftovers from Sunday", "Freezer · frozen 3 October",
   "Takeaway · Rosso's"), kind icon. Tapping a tile opens that day.
4. **Vote tile** when a day has options: dashed outline, "Vote for dinner", one big button per option showing voter
   names; the caller's vote is the filled button. Parents also get "Pick" on each option (inside the day view).
5. **Empty day:** "Nothing yet · Tap to add dinner" with a + button.
6. Breakfast and lunch appear on a day's tile only when planned (one small line each); they are added from the day view.

**Desktop (≥ 64rem) is its own layout, not the phone stretched**: a *planning board* (mockups row "Desktop
planning board").

- **Sidebar** (left, ~208 px): wordmark, nav with icons (Plan, What can we make, Pantry, Freezer, Shopping with
  count, Recipes, Roast guides), and at the bottom the Auto / Light / Dark switch and Sign out.
- **Board** (centre): week title, previous / This week / next, Shopping list button; then a grid of 7 days
  (Sat–Fri) × Breakfast / Lunch / Dinner. Today's column header is outlined violet and tonight's dinner card is
  outlined (as the phone Tonight card). Cards show the kind's colour block + icon, title, one detail line and,
  where relevant, one action (Open menu, Roast timer). Votes show inline with big option buttons. Empty cells are
  dashed outlines; clicking one opens the add panel for that day and slot.
- **Shelf** (right, ~300 px), "Add to the week": search across recipes, places and freezer batches, then sections:
  **Use soon** (stale freezer batches, leftovers still in date), **From the garden: <item>** (recipes matching
  in-season garden items via MatchRecipes), **Our takeaway places**, and Browse all recipes.
- **Drag and drop**: drag a shelf item onto a cell to plan it; drag a planned card to another cell to move it.
  A drop target shows a dashed violet outline ("Drop to plan Friday dinner"). Small vanilla JS
  (`wwwroot/js/board.js`, HTML5 drag events) posts the same form the click path posts, then htmx swaps the board.
  **Fallback**: every shelf item and card has a click/menu path ("Plan for…" day + slot picker, "Move to…") that
  works as a plain form post without JS (ADR-0002). Moving needs a new RPC (below).

**Day view** (`/plan/{week}/day/{date}`, also loaded into a sheet by htmx): the day's slots with their entries and
actions (vote, pick, cooked, remove, add). This replaces the per-day forms in `DayCard`.

## Adding a meal

`/plan/{week}/add?date=&slot=` is a full page and, with htmx, opens in a bottom sheet (`<dialog>`). Without JS the
links simply navigate.

- Kind buttons: **Cook** (recipe), **Freezer**, **Leftovers**, **Takeaway**. Choosing one re-renders the sheet body
  (htmx GET with `kind=`; plain link without JS).
- Cook: recipe search/list, servings, extra to freeze. Servings stay blank to follow who's eating (the placeholder is
  what that works out to); the −/+ step from the placeholder, and a step that lands back on it leaves the box blank, so
  typed servings are only ever stored when a parent changes them. **Just for the freezer** (a tick under the recipes):
  a bulk cook nobody eats. Ticked, the sheet asks only for **Portions to freeze** (default 8) and hides who's eating,
  servings, extra to freeze, other days and the vote button. It plans `freezer_cook` (below) on the opened day.
  Freezer: batches oldest first with portions left.
  Leftovers: planned meals from the previous 6 days (see rules; 4 to 6 days earlier are flagged "freeze some"). Takeaway: saved places, most-ordered first, plus
  "New place" (parents) and an optional note.
- Two submit buttons: **Plan …** and **Add as an option to vote on** (as today's `mode=plan|vote`).

## Data and API (additive, `mise.plans.v1`)

`MealEntry` gains:

- `MealKind kind = 14`: `MEAL_KIND_UNSPECIFIED`, `RECIPE`, `FREEZER`, `LEFTOVERS`, `TAKEAWAY`. On create,
  unspecified means "infer from which id is set" so existing clients keep working. Output always set.
- `string leftovers_of_entry_id = 15`: the source entry, for LEFTOVERS.
- `string takeaway_place_id = 16`: for TAKEAWAY.
- `string note = 17`: free text, any kind, ≤ 200 chars (e.g. "Two large, one garlic bread").

New RPC `MoveMealEntry` (`POST /v1/meal-entries/{id}:move`, body `date`, `slot`): parents only; moves an entry
(and keeps its votes) to another day/slot. Moving a leftovers source later than its leftovers, or leftovers more than
6 days after the source, is refused (FAILED_PRECONDITION).

Exactly one of recipe_id / freezer_batch_id / leftovers_of_entry_id / takeaway_place_id is set, matching `kind`
(INVALID_ARGUMENT otherwise). A DB check constraint enforces the same.

New `TakeawayService` (`proto/mise/plans/v1/takeaway.proto`), routes under `/v1/takeaway-places`:
List / Create / Update / Delete. `TakeawayPlace`: `id`, `name` (required, ≤ 80, unique case-insensitively),
`menu_url` (optional, http/https only), `note`, `order_count` and `last_ordered` (output only, computed from PLANNED
takeaway entries on or before today). Parents create/edit/delete; everyone reads. Deleting a place used by entries:
entries keep their title snapshot, `takeaway_place_id` is set null (FK SET NULL), kind stays TAKEAWAY.

### Leftovers rules

- The source must be a **PLANNED** entry of kind RECIPE (cooked food; takeaway leftovers can be planned as takeaway
  with a note) on an **earlier date, at most 6 days before**, in any week. *(Was 3; widened 2026-12-19 for cook-once
  batches, e.g. Monday's pasta bake eaten as every weekday lunch.)* Up to **3 days** is the fridge window. **4 to 6
  days** after is allowed but flagged: `MealEntry.leftovers_past_fridge` (output only) is true and the plan shows the
  non-blocking warning "Cooked 4+ days earlier — freeze some portions", suggesting `extra_to_freeze` on the source.
  The other rules are unchanged: the source must be a PLANNED recipe, deleting or skipping it is refused while
  leftovers depend on it, and moves re-check the window (now 1 to 6 days).
- A leftovers entry's `servings` (default 4) are **added to the source recipe's servings on the shopping list**,
  in the week the source is in. The source tile shows "serves 6 + 4 for Monday".
- Removing or un-choosing the source is refused with FAILED_PRECONDITION ("Monday's leftovers come from this meal;
  remove them first"). Leftovers entries snapshot the title "Leftovers: <source title>" at create; the UI shows
  "Leftovers from Sunday".
- Leftovers can be candidates (voted on) like anything else; only a PLANNED leftovers entry adds servings.
- Never on the shopping list themselves.

### Takeaway on the list

Takeaway nights add nothing to the shopping list.

### This week's meals on the shopping list (2026-12-19)

Replaces the bare servings stepper, which read as ambiguous ("we have the servings AND the people eating, and it's per
day: pressing + I'm not sure what it means"). Each recipe meal row says, in words:

- **Who it feeds**: "Feeds 4 · Everyone", "Feeds 3 · Mum, Dad and Sam", from who's eating; planned leftovers add
  "· +3 for leftovers Wed". For a parent it is a link that opens the existing who's-eating sheet for that meal (`from=shopping`:
  saving swaps the list back in, or redirects to `/shopping/{week}` without JS). That is how the head count changes.
- **Extra for the freezer**: the row's one stepper, on its own line under the title (44 px −/+, value "None" /
  "+1 portion" / "+4 portions", `aria-live`), setting `extra_to_freeze` through `SetMealEntryExtraToFreeze`
  (`POST /v1/meal-entries/{id}:extraToFreeze`). This is how you "make extra for the freezer" for a normal meal.
- **Buying for 8 serves**: feeds + leftovers + extra for the freezer, the basis of the quantities, then "3 to buy".
- **Typed servings** only as a secondary "Adjust serves…" (a small inline number, blank or equal to what who's eating
  works out to = keep following it). When set and different: "Cooking 6 serves (you changed this) · Reset". Never set
  implicitly; an override equal to who's eating isn't shown as a change.
- **Freezer cook** rows (below) read "Freezer cook · 8 portions", in the freezer colour, with the stepper on the
  portions (at least 1).

Children see the same words without links or steppers.

### Freezer cook (bulk cooking for the freezer)

`MealEntry.freezer_cook` (additive, set on create only): a PLANNED RECIPE meal nobody eats. It has no eaters and serves 0,
and it takes nobody from the slot, so the household's dinner is still the other meal there. It buys for its
`extra_to_freeze` (at least 1) only. Plan tiles, the board and the day sheet show it as "Freezer cook · 8 portions" with
the freezer colour block and icon. `:cook` and a cook session's Finish freeze the portions as a batch, as for any
extra to freeze. Refused: with eaters, servings, no portions, as an option to vote on, or for a kind other than recipe.

## Roles

Unchanged pattern: parents plan, pick, remove and manage places; children vote and view. Server re-checks every
mutating RPC (IDN-032/034).

## Testing (ADR-1008, ARCH-063)

- Unit: shopping list with leftovers adding servings; kind inference and validation; leftovers date window.
- Integration (Testcontainers): create each kind; mismatched kind/id rejected; leftovers source deletion refused;
  takeaway place CRUD and role checks; order_count.
- E2E (Playwright, both htmx and no-JS): add takeaway from a saved place via the sheet; add leftovers and see the
  source's servings go up on the shopping list; vote between two takeaway places; theme switch persists and
  `data-theme` renders server-side.
- Verdicts only from Meridian via `scripts/test.sh` (currently no `mise` project: report "no verdict").

## Approaches considered

1. **Restyle in place + new plan components (chosen).** Replace tokens and CSS, rebuild the plan and add-meal
   components, add kinds via additive proto fields. Fits ADR-0002 and keeps every existing route.
2. **A CSS framework (Tailwind/Bootstrap).** Rejected: adds a build step and a generic look; tokens already exist.
3. **Interactive Blazor for the sheet.** Rejected: ADR-0002 forbids render modes; htmx + `<dialog>` covers it.

## Left to the builder

- Exact component split (e.g. `MealTile`, `TonightCard`, `AddMealSheet`) and CSS file organisation.
- Icon set: inline stroke SVGs as in the mockups.
- Recipe search inside the sheet: reuse `/recipes/_results`.
- Wide-screen grid breakpoints.

## People (who's eating)

`mise.household.v1` `PeopleService` (`/v1/people`): `Person` = id, name, role link (optional, to a signed-in
identity), `portion` (0.5 / 0.75 / 1 / 1.5), `allergies[]`, `dislikes[]`, `avatar_colour` (p1–p5). Parents edit.
A meal entry gains `repeated string eater_ids = 18` (empty = everyone). Default servings = ceil(sum of portions).
Recipes are checked against eaters' allergies (ingredient whole-word match via `IngredientMatch`): an allergy shows
a danger alert ("Contains peanuts — Ella is allergic"), a dislike a muted note. Warnings never block.

## Live cooking

- **Step timing rules** (recipe data): each method step gets an optional rule: `NONE`, `FIXED{minutes}`,
  `PER_KG{minutes_per_kg, plus_minutes}`, `ROAST_GUIDE` (uses the recipe's roast profile and doneness). Stored as
  columns on a new `recipe_steps` table (method moves from text to rows; the text form still edits it, with a rule
  control per step).
- **Cook session** (`mise.cooking.v1` `CookSessionService`, `/v1/cook-sessions`): Start (recipe or meal entry,
  servings, weight_grams, doneness, serve_time, cook person ids) → returns the session with scaled ingredients
  (per step) and computed step timers (from the rules and `RoastCalculator`). Join, ClaimStep, ReleaseStep,
  CompleteStep, StartTimer / PauseTimer / ResetTimer, Finish (marks the meal cooked; extra portions → new freezer
  batch). Any member may cook; ticks and claims are per person.
- **Live updates (ADR-0002 amendment, to be written as ADR-0004)**: a notify-only SignalR hub
  (`/hubs/cook`, cookie auth, group per session) broadcasts "session changed (version n)". The page's small script
  (`wwwroot/js/cook-live.js`) tells htmx to re-fetch the affected fragments. No Blazor circuit, no render mode; all
  state changes are still normal form posts/REST calls, so the page works (without live updates) when JS is off.
  Timers are computed client-side from server-stored start times, so every screen agrees.
- **Screens**: Cook tab (tonight, sessions in progress, join), Start cooking sheet/dialog (who's eating, servings,
  weight, doneness, serve time or start now, who's cooking, live preview of scaling and timeline), cook mode (phone:
  one step at a time with Previous / All steps / Next, step ingredients, timer, claims, mini timers; desktop/tablet:
  ingredients | steps | timers + cooks), all-steps overview, timer done, finished (freeze extras), roast timeline.
  Wake lock keeps the screen on during a session.
- **Kitchen timers** (`mise.cooking.v1` `KitchenTimerService`, `/v1/kitchen-timers`): free-form household timers
  ("Pasta, 10 minutes"), standalone on the Cook tab or made in a session (`cook_session_id`). The server stores the
  end time and reads DONE once it passes; Pause / Resume / AddTime (+1 min) / Dismiss for any member. The same hub
  sends `timersChanged(stamp)` (ADR-0004 D6). Cook tab: a "Kitchen timers" area; cook mode: a compact strip (phone)
  and the timers column (desktop); "Pasta is done" alarm with Dismiss / +1 min; a count on the Cook tab.

## Style guide and component library

`mise.css` is the single source: tokens for both themes, and every component class. The design-system artifact
documents tokens, foundations, every component with variants and states, and the Blazor mapping. At build time a
`ui/Mise.Stories` BlazingStory project (dev-only, its own interactive render mode, never deployed) gets one story
per component state, rendering the same Razor components the app uses (`Web/Components/Ui/*`).

## Who's home (absences)

A person can be marked **out** for a day and slot (e.g. "Ella at Nan's", Fri dinner), before or after the meal is
planned. `PeopleService.SetAbsence` / `ClearAbsence` (`/v1/absences`, fields date, slot, person_id, note; parents
set anyone, a child may set themselves). A meal's default eaters = everyone minus absences for that date+slot, so
servings and the shopping list follow who is home. Phone: the day sheet and tiles show "3 of 4 home" with the
absent avatar struck through; desktop: board cells show small avatars and an "out" marker. Absence in a week with
no meal planned yet still shows on the day.

## Meals that didn't happen (defer / skip)

`MealPlanService.DeferMealEntry` (`POST /v1/meal-entries/{id}:defer`, body: `to_date`, `to_slot`, `reason`) and
`SkipMealEntry` (`:skip`, reason). Parents only.

- **Move to another night**: the entry moves; if the target already has a PLANNED dinner the two **swap**
  (confirmed in the UI). The entry records `deferred_from` (date) and keeps `shopping_week` = the week it was
  bought for, so its ingredients stay on that week's list and are not added again to the new week.
  Moving more than 3 days shows a fresh-ingredients warning. Leftovers rules re-check after a move.
- **Turn into leftovers**: when it was cooked but not eaten: marks the entry cooked and creates a LEFTOVERS entry
  on the chosen night linked to it.
- **Skip**: status `SKIPPED` (new enum value): kept for history, hidden from the week view except as a small
  "Skipped" line on the day; not on any shopping list going forward.
- Entry points: the Tonight card the next morning ("Did you have Pizza from Rosso's?" Yes / Didn't happen), the
  day sheet, and (desktop) the card menu and drag to another day.

## Decisions from the builder check (2026-12-18)

Answered by the user:

- **People ↔ sign-in: automatic on first sign-in.** A person stores the OIDC `sub` it is linked to. On sign-in, an
  unlinked `sub` claims the unlinked person whose name matches the token's given/display name (case-insensitive
  first name); if none matches, a person is created with the role from the claims. Parents can unlink, re-link and
  merge people from the People screen (this is also how the mock→Entra ID switch is handled: new subjects claim by
  name, and a parent fixes any miss). Existing `VoterSubject` votes are mapped to people in the migration where the
  subject is already linked; the rest keep their name.
- **Several planned meals per slot are allowed** (e.g. kids have pasta, adults curry). Each entry has its own
  `eater_ids`; everyone home not on another entry in that slot defaults onto the first. Phone tiles and the Tonight
  card show a stack ("Pasta · Ella, Sam / Curry · Mum, Dad"); board cells stack cards. A swap moves the **whole
  slot**; dragging moves one card.
- **Servings follow who's home**: computed on read from the entry's eaters minus absences, times each person's
  portion, unless a parent typed servings (stored `servings_override`, which wins). A planned freezer meal's
  deducted portions are re-adjusted when its eaters change (portions go back to the batch, or come out of it).
- **Moved meals: the bought list stays.** Each entry stores `shopping_week`, set to its own week when planned. When
  it moves to another week, `shopping_week` follows it **unless** its old week is *shopped* (sent to Coles, or a
  parent pressed "Done shopping"), in which case it stays on the old week's list and is not bought again.

My calls (builder may revisit):

- **Scope and order**: everything in this doc is in scope, built as phased vertical slices, each shippable:
  1 design system + shell (mise.css, theme, phone tabs, desktop sidebar, Ui components); 2 plan redesign
  (kinds, takeaway, leftovers, move/defer/skip, several per slot, shopping_week); 3 people + absences + who's
  eating + allergy warnings; 4 recipe step rules + start sheet; 5 cook sessions + SignalR (ADR-0004);
  6 BlazingStory catalogue. Each phase gets its own proto changes, migration and tests.
- **`MoveMealEntry` and `DeferMealEntry` are one RPC**: `:move` with an optional `reason` (didn't happen) and a
  `swap` flag; skip is `:skip`. One code path keeps shopping_week and leftovers rules in one place.
- **Cook sessions sit on top of the existing paths**: session Finish calls the same service code as `:cook`
  (kept for API compatibility); `/recipes/{id}/prep` becomes the start sheet (same route, new UI) and reuses
  `RoastCalculator`.
- **Stylesheet**: canonical copy is `docs/design/mise.css` (tokens for both themes live in it; the old `tokens.css`
  is deleted). It moves to `wwwroot/css/mise.css` in phase 1 with the review fixes in
  `docs/design/css-gaps-from-review.md` (the `.mise a` specificity bug, `.sr-only`, `.table`, `.menu`,
  `.person-toggle`, `.check-row`, `.actionbar`, minus/info icons, wider sidebar).
- Recipe steps already are rows (`RecipeStepEntity`); the timing-rule columns are added to that table.

## Shopping list: All items / By meal

A segmented switch above the list: **All items** (default: the combined, de-duplicated list, quantities summed across
meals, To buy then Already have) and **By meal** (a group per meal that buys something, in day order, headed
"Sat 19 · Dinner · Beef curry · Buying for 8", then that meal's items at its own share, with "also in Mon dinner" on an
item other meals use too). `ShoppingItem.shares` (additive) carries each meal's share; the item's amounts are their
sum. Ticks are per item, so a tick under one meal shows under every meal and in All items. Items still to check stay
in the check section in both views.

The choice is remembered in the `mise-shopping-view` cookie (a year, like `mise-theme`); `/shopping/{week}?view=meal|all`
picks it without JS (a GET form) and remembers it; under htmx each button GETs `/shopping/{week}/_items?view=` (which
sets the cookie), swaps the list only and pushes `?view=` to the URL.

## Product links

Each ingredient can be linked to the shop product we buy: the household's default, or one recipe's own (the lasagne's
passata is not the curry's diced tomatoes). An ingredient can have one product per store, with one the usual.

- **Linking:** paste the product's web address. The store, product code, name and pack size are read from the address
  itself; nothing is fetched. If the pack size isn't in it, the form asks.
- **Shopping list:** under an item, "Woolworths · Beef mince 500g × 2", linking to the product. Amounts are added across
  the meals, then rounded up to whole packs. Items group by product. By meal shows the product without the pack count.
- **Pages (parents):** `/products` (from the shopping list, its items without a product come first) and
  `/recipes/{id}/products`. Plain forms throughout.
- Coles links exist only while the Coles flag is on (ADR-0001 D6).
