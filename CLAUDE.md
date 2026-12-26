# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What Mise is

A .NET system for a family's kitchen:

1. **Recipes**: store and manage the family's recipes.
2. **Meal planning**: plan meals for the week from those recipes.
3. **Shopping**: turn the week's plan into items added to a Coles shopping cart.

## Commands

```bash
dotnet build Mise.slnx                       # everything; warnings are errors
buf lint                                     # proto style gate (STANDARD); buf breaking for compatibility
scripts/test.sh unit|integration|e2e|all     # THE way to run tests: streams to Meridian, prints the verdict
dotnet run --project src/Mise.AppHost        # local: Postgres + mock OIDC + server via Aspire
dotnet ef migrations add <Name> --project src/Mise.Server --output-dir Data/Migrations   # dotnet tool restore first
docker build -t mise:<sha> .                 # the one all-in-one runtime image
dotnet run --project ui/Mise.Stories   # component catalogue (BlazingStory, dev-only) on :5610
```

Plain `dotnet test --filter ...` is fine for diagnosing a failure, but it is never the verdict (see Test verdicts).
Integration and e2e tiers need Docker: they start Postgres 17, `ghcr.io/navikt/mock-oauth2-server`, and (e2e) a
Playwright browser server in `mcr.microsoft.com/playwright` on the host network — this machine lacks Chromium's
system libraries, so the browser never runs locally.

## Architecture

One ASP.NET Core host (`src/Mise.Server`) holds both halves; `src/Mise.AppHost` composes it locally.

- **API** — `proto/mise/**` is the IDL. `src/Mise.Contracts` generates types and service bases (Grpc.Tools);
  `google/api/{annotations,http}.proto` are vendored under `proto/google` for import only. Handlers live in
  `Recipes/*GrpcService.cs`. Responses wrap their resource (`GetRecipeResponse{recipe}`) to satisfy buf STANDARD,
  and `response_body` unwraps it on the REST side. Validation failures are INVALID_ARGUMENT carrying
  `google.rpc.BadRequest` field violations (registered in the transcoding TypeRegistry so they render as JSON).
- **Web** — `Web/Components` are static-SSR Razor components. They get data **only** through `MiseApiClient`,
  which calls the transcoded `/v1/...` routes over HTTP (loopback in production via `Api:BaseUrl`), forwarding the
  session's access token as a bearer. htmx fragments are minimal-API endpoints returning `RazorComponentResult`
  (`Web/WebEndpoints.cs`). The tab bar and sidebar are `hx-boost`ed: a tab swaps `#app` in place, and `js/pwa.js` loads it the
  ordinary way when Mise doesn't answer (so the worker can serve the saved copy); per-page set-up must run on `mise:page` as well as
  on load. Every other link inside `#app` swaps the same way (not cook mode, files, `data-panel` or `hx-get` links; a page without
  `#app` loads normally). The other tabs and `[data-ahead]` links are fetched ahead once a page is left alone for 2 s and shown at once for 30 s; any change made here
  (a post, a non-GET htmx request, a queued offline change) throws them away. An `async OnInitializedAsync` renders once *before* it completes: guard markup that
  needs loaded state.
  Outside Development, `ErrorPages.UseMiseErrorPages` renders failures and 404s as `Pages/Error.razor` in the shell
  (re-executed as GET, so failed form posts get it too) and leaves `/v1`, gRPC, hubs, health and htmx alone; a failed
  htmx request shows the `#error-toast` popover (`wwwroot/js/errors.js`).
- **Auth** — a policy scheme picks JWT bearer for `/v1` and gRPC (401, never a redirect) and cookie+OIDC
  (code + PKCE, `response_mode=query`) for pages. `RoleClaimsTransformation` maps the configured claim
  (`Auth:RoleClaimType`, `Auth:RoleMap`) to the `mise_role` claim; the fallback policy requires parent or child.
- **Data** — `MiseDbContext` with snake_case tables; migrations apply at boot. Tag search uses a mapped
  `array_to_string` because EF can't translate predicates over the `text[]` column.
- **Plans** — `MealPlanGrpcService` (`proto/mise/plans/v1`). Weeks run **Saturday–Friday** (`Plans/Weeks.cs`); any
  date in a week addresses it. Entries are PLANNED or CANDIDATE: parents add candidates, anyone votes (one vote per
  person per day+slot, re-voting withdraws), a parent's `:choose` plans one and drops the rest. The shopping list is
  built on read by the pure `ShoppingListBuilder` from PLANNED entries only; only pantry ticks are stored.
  The shopping page shows each dish once (`Web/ShoppingDish`: day badges, total serves, leftovers folded in), with each day's eaters and serves and
  one freezer extra for the dish (`FreezeTarget` picks the meal a step is stored on) in its expander; the API still lists every meal.
  `:planAcross` (`PlanMealAcrossDays`) plans one recipe or freezer batch on several days in one transaction: cooked once
  (first day RECIPE, the rest LEFTOVERS of it, bought once) or each time, defaulting to the recipe's `batchable`; the
  pure rules are in `MealBatches`. Leftovers may be 1–6 days after their meal; past 3 they're flagged to freeze some.
  Slots are breakfast, lunch, snacks, dinner, supper (`MealSlots`; snacks and supper show only when used). A pick-and-mix meal is a
  main entry plus **dishes**: entries with `with_entry_id` and a `course`. A dish takes its meal's day, slot, eaters and servings, is on the
  shopping list, and is moved, skipped, cooked and removed with it; it never takes anyone from the meal. Kind NOTE is something simple with
  no recipe. Several ticks in the add sheet make one meal (main first) unless "These are separate meals" is ticked.
  The plan page shows a rolling week (2 days back, 4 ahead; the default), today's week or two weeks (`PlanRange`, a cookie per device; e2e sign-ins start on today's week), never more than 2 past days
  (`?earlier=1` shows the rest of this week). A rolling range crosses weeks, so a day's links carry its own week (`PlanModel.WeekOf`) and htmx answers go through `PlanBehindAsync`.
  A meal's `serve_time` (HH:mm, `:serveTime`, anyone may set it; a dish reports and sets its meal's) is what the start sheet eats at by default and what the Cook tab works back from ("Start by 2:01 pm · Out of the fridge").
  **Saved meals** (`SavedMealService`, `/v1/saved-meals`, page `/meals`) keep such a combination by name; `:planSaved` plans it whole, and it's the
  `s:` pick in the add sheet.
- **Freezer** — `FreezerGrpcService` (`freezer.proto`): batches of pre-made meals, optionally linked to a recipe.
  An entry is a recipe *or* a freezer batch. Planning a freezer meal **deducts** portions at once (a candidate only
  when chosen) and removing it puts them back; a freezer meal reaches the shopping list only through its batch's
  `finish_recipe_id` (the recipe that finishes it, "Cook spaghetti"; cleared if that recipe is deleted), bought for its
  `servings_needed`; cooking the meal cooks that recipe (`MealCooking.RecipeToCook`, `StartCookingModel.CookRecipeId`, mirrored in
  `offline-cook.js`), and "Still needs: …" (`Plan/StillNeeds`) shows wherever the batch or meal does. A recipe meal's
  `extra_to_freeze` is bought for, and `:cook` turns it into a new batch. Over 3 months old is flagged stale.
  `portions` is always the total left; `portions_per_container` (0 = not recorded) only says how they're packed
  (`PlanView.Containers`). `part` says what was frozen when it isn't the whole meal ("Just the ragu, no pasta") and shows
  wherever the batch or its planned meal (`MealEntry.frozen_part`) does. The recipe picker is `Ui/SearchSelect`: a
  `<details>` of radios that `wwwroot/js/search-select.js` adds a search box to.
- **Pantry** — `PantryGrpcService` (`mise.pantry.v1`): a have-it list (pantry/fridge/freezer/garden, no counts); garden
  items count only while `in_season`. The freezer location is single frozen ingredients (peas, puff pastry), not Freezer batches; sections show pantry, fridge, freezer, garden. Any member may edit it. `IngredientMatch` (whole words, plurals folded) drives
  `RecipeService.MatchRecipes` ("what can we make") and pre-ticks the shopping list; a stored tick or untick for
  the week overrides it (`shopping_checks.checked`).
- **Product links** — `ProductLinkService` (`mise.products.v1`, `/v1/product-links`): the shop product an ingredient is bought
  as, the household's default or one recipe's own, one per store with one marked usual. The first linked is everyone's; a recipe's
  own is ticked by default only when there's already one. `IngredientNames` (amounts, preparation and spellings dropped) lets butter's link do for "melted butter"; brown, unsalted or dried stay different.
  `GetProductCoverage` (`ProductCoverage`, pure) lists the recipes' ingredients without a product for `/products`, with links they may be another name for ("Buy it for sugar too"): suggested, never assumed, and "Not the same" (`products_not_same`, plain names) stops it. `ProductAddress` reads store, stockcode,
  name and pack size from the pasted address alone (nothing is fetched). `ShoppingListBuilder` groups by product, so a recipe's
  own product is a separate line (key `ingredient#product`), and `ProductPacks` rounds up to packs. Pages: `/products`,
  `/recipes/{id}/products`.
- **Coles flag** — `Coles:Enabled` (`ColesOptions`, off by default, ADR-0001 D6) gates the Coles integration:
  `SHOPPED_VIA_COLES` and the shopping list's `coles_trolley` (parents only): `ColesTrolleyLink` (pure) writes the `coles.com.au/ext-cart` address that fills the
  trolley in the family's own browser ("Send to Coles", `SendToColes.razor`), one line per product still to buy, never an unanswered "Check you have these" item. Coles **adds** to the trolley, so `:sendToColes` remembers packs sent per week (`coles_sends`) and gives only the difference; never show the address without recording it. Plain product links to Coles are not behind it. New Coles code must check it.
  "Find on Coles" (`/products/search`, D9): `SearchProducts` asks the partner search named by `Coles:SearchPartner` (empty = none; `Coles/ProductSearch`, token in memory only) and
  `ProductRanking` orders it; one tap links one. Everything found is kept and the same words answered from it for 30 days (`ProductCache`; `shop_products` by store and stockcode). Photos load in the browser from `productimages.coles.com.au` (tests route it). The page searches by htmx on load, never when only fetched ahead. Tests swap `IProductSearch`: never call the real one. For the rest (D8), `/products/find`
  remembers the ingredient in an hour's cookie (`FindingProduct`) and opens Coles' own search (Mise never asks Coles itself); `/products/shared` (the manifest's `share_target`, and the "Save to Mise"
  bookmark) fills in the link form from the address sent back. It's a GET: it must never save.
  `Coles:PartnerHost` (default `mise`) is the name that link gives as where the visit came from; any works. On in `deploy/docker-compose.yml`.
- **People** — `PeopleService` (`mise.household.v1`, `people.proto`): who eats here, with portion, age (stored as `birth_year`, so it keeps up; never ask for a birthday), allergies, dislikes and a
  descriptive role (permissions still come from the sign-in's claims). A sign-in is claimed onto the oldest unlinked person
  with its first name at sign-in (else a person is created); parents unlink, link and merge. Absences mark someone out for a
  date and slot (a child only themselves). An entry's empty `eater_ids` means everyone home who isn't named on another
  planned meal in that slot; servings are worked out on read from their portions unless `servings_override` is set, and
  freezer portions follow. `FoodWarnings` flags allergies (one-word foods also match word endings) and dislikes on the
  recipe page, the add sheet and the plan (`WarningText`, `FoodAlerts`); warnings never block anything.
- **Roasting** — `CookingGrpcService` (`mise.cooking.v1`): editable roast profiles (bench, optional first stage,
  minutes/kg and probe °C per doneness, rest) seeded from sourced MLA / Australian Pork / FSIC figures in the
  `PantryAndRoasting` migration. A recipe links one via `roast_profile_id`. `/recipes/{id}/prep` is the start sheet
  (who's eating, servings, weight, doneness, serve time), opened by "Start cooking" on the recipe and the plan, lists everything needed at the amounts being cooked, by dish (`CookNeeds`, mirrored in `offline-cook.js`);
  `GetCookPlan` (`CookPlanner`) times each step from its rule and `RoastCalculator`, worked back from the serve time
  (or forward from now); `start=1` is "Ready to start", a POST that starts a cook session. A planned roast keeps its weight and doneness
  (`MealEntry.weight_grams`/`doneness`, `:roast`, the day sheet's "Meat weight"; a dish's is its own): the start sheet defaults to them and
  starting saves the weight used back, and the Cook tab, start-by reminders and `CookPlanner.Together` (a weighed roast dish) plan from them. `wwwroot/js/roast-timer.js`
  only adds countdowns and chimes (shared with cook mode through `cook-sound.js`); bench time is capped at 2 hours (FSANZ).
- **Cook sessions** — `CookSessionGrpcService` (`cook_sessions.proto`, `/v1/cook-sessions`): several members cook one
  recipe together, claiming steps, ticking ingredients and running shared timers. A session stores its **inputs**, not a
  plan (recipe, optional meal entry, servings + extra to freeze, weight, doneness, serve/start time) plus per-person state
  in native tables; every read re-plans through `CookPlanner`.
  Cooking a meal with dishes cooks its other recipes too (`cook_session_dishes`, fixed at the start): `CookPlanner.Together` merges their steps in
  clock order, all ready at the serve time, numbered as one; a dish needing its own weight is left out unless its planned dish keeps one, and `only_this_recipe` cooks one alone. Opened from a recipe (no meal), the start sheet's "Cook with…" adds a saved meal's other recipes or any side as `extra_dishes` (`AdHocDish`: picks, a roast's own weight), stored as session dishes like a meal's; nothing is planned or bought, and the offline sheet doesn't offer it. Each mutation is one transaction that first bumps
  `cook_sessions.version` (the row lock that serialises concurrent cooks), then `CookSessionNotifier` sends
  `changed(id, version)` to the hub. `/hubs/cook` (`CookHub`, ADR-0004) is **notify-only**: one client method, `Watch`,
  never a state change and never a circuit. Cook mode (`/cook/sessions/{id}`, `/steps`, `/ingredients`, `/finish`,
  `/timeline`; `CookLayout`) is one `#cook-live` region; every action is a form post (`Web/CookEndpoints.cs`) that htmx
  swaps in, and `wwwroot/js/cook-live.js` re-fetches it when a newer version arrives and counts timers down from
  server end times. The last step's "Finish" ends an ordinary cook in one press (`CookSessionModel.ReadyToFinish`, mirrored in `offline-cook.js`'s `canFinish`); with extra to
  freeze, or a step or timer still going, it opens `/finish`. Either way the finisher lands on `/cook?finished=`. Finish goes through `Plans/MealCooking`, the same code as `:cook`: marking cooked and freezing the
  extra are parent-only. The Cook tab is `/cook` (tonight, cooking now, join); "What can we make?" is
  `/what-can-we-make`.
- **Step timing rules** — `Recipe.method` (`RecipeStep` + `StepTiming`) stored as `recipe_steps.timing_*`: none /
  fixed / per kg / roast guide stage (bench, oven, rest). `steps` stays a read/write text mirror for old clients.
  A step may name an `appliance` (oven, air fryer) and `celsius` (0 = as it is). `CookPlanner.Heat` follows each appliance through a
  meal's steps (one shared oven) into `CookPlan.heat` (on early enough to heat, up/down, off) and `clashes`; a roast's own steps already
  say on and down, so those aren't repeated, and a roast alone gets no "off". Mirrored in `cook-calc.js`.
- **Reading a line** — `IngredientParser` keeps the line as written; `IngredientPreparation` puts what the cook does in the note ("chopped almonds" is almonds, chopped) and leaves forms it's bought in (ground, shredded, roasted, canned).
- **Pick from these** — an ingredient line may sit in a `pick_group` (`picked_by_default` or offered); in the ingredients box a
  `Pick from Vegetables:` line starts a group and `?` marks one offered. `Pick one from Chicken:` (`pick_one`) is one thing or another: exactly one is used, the usual unless another is picked (picks that don't mention the group still buy it; boxes marked `data-pick-one` untick each other). `IngredientChoices` spots "thighs or breast" lines and the editor offers "Make this a choice", never by itself. `IngredientPicking` is the one rule (mirrored in `cook-calc.js`):
  `MealEntry.picks` (`:picks`, the day sheet) drive the shopping list; the start sheet ticks them (`pick`/`picks_posted`); a cook session
  stores what was picked for it and each dish at the start (`picks text[]`, null = the recipe's defaults). Cooking the whole meal, the start sheet
  shows each dish's groups too (`dpick` = `{dish entry id}:{name}`, `dpicks_posted`), sent as `dish_picks` (GetCookPlan's POST form, StartCookSession);
  starting saves a changed dish's picks back to it (`SetMealEntryPicks`; offline, queued). `:planAcross` copies its `picks` to each recipe day.
- **Stories** — `ui/Mise.Stories` is the dev-only BlazingStory catalogue (ADR-0005): never in the `Dockerfile`, Aspire or the runtime image. One file per Ui component at `Stories/Ui/<Component>.stories.razor`, key screens under `Stories/Screens` (names start "Phone" or "Desktop"), each file holding exactly one `<Stories>` block. The `ThemePair` layout renders every story twice, light and dark side by side; screens use `ThemeStack` (stacked). The real `mise.css` and Rubik font are embedded from `src/Mise.Server/wwwroot` and served at `/mise-assets/…`. Data comes from the unit tests' `PlanSamples`/`CookSamples` (linked files) plus `StorySamples` (SCREENS-SPEC values), and `FixedClock` stops time at 5:30 pm Saturday 19 December 2026 Brisbane. A new `Web/Components/Ui` component fails `StoriesCatalogueTests` until it has a stories file.
- **Offline & install** — ADR-0006, ADR-0007. `wwwroot/sw.js` (network first, always) keeps this and next week's `/plan` and `/shopping`
  pages and every address `/offline/data` lists (`OfflineEndpoints`; stamped, so only what changed is fetched). Offline, `/cook`, the
  start sheet, cook mode and `/plan/{week}/add` are `offline-cook.html` + `js/offline-cook.js`, whose sums are `js/cook-calc.js`: a copy of
  `CookPlanner`, `RoastCalculator`, `StepIngredients`, `QuantityFormatter` and `CookPlanText`. **Change both together**
  (`CookCalculatorTests` compares them). A new form that should wait offline goes in `CHANGES` in `js/pwa.js`; queued posts carry
  `X-Mise-Change`, which `SentChangeMiddleware` does once.
  `js/pwa.js` shows the offline bar, queues changes made offline and sends them later, and reloads a page left open over
  a deploy (updates are forced: never make them wait for a tap). Every response carries `X-Mise: {AppVersion.Id}`: one without it (the proxy's 403 away from home) counts as offline.
  `/sw.js` is an endpoint that writes the build's id into the file; link scripts and styles through `Versions.Url("js/…")` (`AssetVersions`: kept by content hash, so a page
  draws without asking about them; pages themselves stay network first). The worker uses navigation preload, so waking it costs nothing. A new script in `App.razor` must be added to `FILES` in `sw.js` (a test checks).
- **Notifications** — Web Push (`NotificationGrpcService`, `notifications.proto`, page `/notifications` from More). Each person manages only their own
  devices (`push_subscriptions`; an endpoint must be https on a public host, sends go through `SafeHttp`, 404/410 removes it) and preferences
  (`notification_preferences`: per kind, plus the thaw lead, 0–7 days at a time of day). **Kinds are `NotificationKinds.All`**: add one there, with
  its default, and it is its own toggle everywhere. `NotificationWorker` runs `NotificationScheduler` every 30 s (start-by 15 min ahead and at the
  time, worked back like the Cook tab, a freezer meal from its finishing recipe; thaw for planned freezer meals; cook-session and kitchen timers done; `NotificationRules.CookAlerts` heat
  changes) and sends plan activity (suggest, vote, choose) posted to `NotificationQueue` after commit, never to whoever did it. Every send is claimed
  first in `notifications_sent` (person, kind, subject, due), so it goes once across restarts and instances. Start-by and thaw go to a meal's
  cooks (`cook_person_ids`, `:cooks`, the day sheet's `CooksForm`), else everyone with it on. VAPID keys are made on first use and kept in
  `vapid_keys` unless `Push:VapidPublicKey`/`Push:VapidPrivateKey` are set; `Push:Subject` names the sender. Tests swap `IPushTransport` for a recorder:
  never send to a real push service from a test.
- **MCP** — ADR-0008. `/mcp` (`Mcp/*Tools.cs`, streamable HTTP, stateless) is Mise for AI assistants: each tool calls `MiseApiClient` with the caller's
  own bearer token (`AccessTokenHandler`), so roles and validation stay the API's; never give a tool the database. Its 401 carries RFC 9728 metadata
  (`/.well-known/oauth-protected-resource/mcp`, deliberately public). Every RPC has a tool: name it in the tool's `[Rpc(...)]` and give its read-only or destructive hint (`McpTests` fails otherwise).
- **Import** — `RecipeImporter` reads schema.org Recipe JSON-LD. Outbound fetches go through `SafeHttp`, which
  refuses private/loopback addresses at connect time (including redirects): Mise is internet-facing.

## Governing standard

New .NET projects follow the Forge standard **"Default architecture for new .NET projects"** (`platform-default-architecture`, rule ids `ARCH-nnn`). Read it with `forge_find` / `forge_get` at kickoff and read the ADR behind any rule before applying it. The ADR wins if it disagrees with the summary. The defaults most likely to shape Mise:

- **Contracts**: proto-first, gRPC with JSON transcoding at the HTTP edge, generated boundary DTOs (ADR-1001).
- **Persistence**: PostgreSQL + EF Core, migrations in code applied at boot, forward-only (ADR-1003).
- **Messaging**: Wolverine with a transactional outbox. PostgreSQL transport is fine for a single-host install (ADR-1004).
- **Runtime**: self-hostable, containers, Aspire for local orchestration, OpenTelemetry (ADR-1005, ADR-1007).
- **UI**: **deviates from ARCH-070**, see below. Design tokens and design-reference-first still apply. Any LLM features go through LiteLLM/Ollama, never a vendor SDK (ADR-1009).
- **Testing**: unit / integration (Testcontainers, real infrastructure, no mocked EF Core or Wolverine) / end-to-end. Every fix ships with a test that fails before it (ADR-1008).

Several rules were written for multi-tenant or multi-role services (tenant RLS, role-split topologies). Where one doesn't fit a family app, **deviate explicitly**: record an ADR in this repo naming the rule id, the reason and what would make us revisit it, and link it from the PR. Silence is not a deviation.

## Toolchain

- **.NET 11** (STS): plan the move to .NET 12 when it ships.
- **xUnit v3** for all three tiers. Integration tests use Testcontainers PostgreSQL. End-to-end tests use **Playwright for .NET** in a real browser against the Aspire-composed app, and cover both the htmx path and the plain form-post fallback.
- Build order: **recipes** is the first vertical slice (proto → handler → Postgres → UI). The meal plan and shopping list build on it.

## Test verdicts

Per ARCH-063, whether tests passed is answered by Meridian, the system of record, not by a local TRX, console line or exit code. `scripts/test.sh` streams the tier via the ReportPortal logger (`scripts/lib/meridian-reporting.sh`) and prints `===== VERDICT (from Meridian) =====`; quote its launch id and `meridian.git.sut-sha`. Credentials come from `~/.config/mise/meridian.env` (falls back to Forge's). A run with no VERDICT block, or `RESULT: NO VERDICT`, is unverified — never substitute the TRX in `.ci-trx/raw/`.

## API-first: gRPC + PostgreSQL

These are the platform defaults, adopted as-is with no deviation. The API comes first, and every client is a consumer of it:

- **The contract is the `.proto`**. Design and review a feature's proto before writing its handler or UI. Boundary types, routes and clients are generated; only handlers are hand-written, behind the generated service bases (ARCH-001–005). Write field and method descriptions in the proto (ARCH-006).
- **Proto is the IDL; clients speak HTTP/JSON.** The proto defines the services and messages. Every RPC carries a `google.api.http` annotation, and the API serves those routes through gRPC-JSON transcoding (ARCH-003). The web front end and the Coles extension both call these REST/JSON routes, never gRPC. Do not hand-write controllers alongside the transcoded routes. A shape transcoding can't express gets a documented carve-out (ARCH-010).
- **Contract evolution** is additive within a versioned package. `buf lint` and `buf breaking` gate CI (ARCH-007, ARCH-008).
- **Storage** is PostgreSQL with EF Core native tables: no JSONB-as-schema. Migrations are in code, applied at boot, forward-only, and never edited once applied (ARCH-020–022).

## Web UI: static SSR + htmx

Decided in `docs/adr/0002-static-ssr-with-htmx.md`. Razor components render with Blazor **static SSR** only: never add `@rendermode`, a SignalR circuit or WebAssembly. Partial updates are htmx attributes hitting endpoints that return component fragments (`RazorComponentResult`). Every action must also work as a plain form post without JavaScript. No MudBlazor: it needs interactivity. The only interactive render mode in the repo is the component catalogue's host in `ui/Mise.Stories` (ADR-0005), never anything under `src/`.

## Coles trolley integration

Decided in `docs/adr/0001-coles-trolley-integration.md`. Mise produces the shopping list as stockcodes and quantities, and a link (D7) that fills the trolley when a parent opens it. A browser extension is the fallback, not built: in the family's logged-in coles.com.au tab it would apply the list through the undocumented `PATCH /api/bff/trolley/store/{storeId}` endpoint. The quantity **sets** the line total, so read the trolley first and re-read it to confirm. Mise never stores Coles credentials. Product links are the fallback.

## Household, identity and hosting

- **Single household** (`docs/adr/0003-single-household.md`): no tenant column, no row-level security and no tenant claim. This deviates from ARCH-023 and IDN-033. Authorisation still applies.
- **Sign-in**: OIDC with Entra ID, following the `platform-identity-oidc` standard (IDN-nnn) with no deviation. Authorization Code + PKCE, using the platform ASP.NET Core OIDC/JWT libraries only. No local passwords.
- **Coles extension auth**: the extension signs in through the same Entra ID app with PKCE (`chrome.identity.launchWebAuthFlow`) and sends the token in the `Authorization` header (IDN-022). No API keys or personal tokens.
- **Roles**: two app-owned roles, `parent` and `child`, mapped from claims by configuration, never hard-coded group ids (IDN-030). Parents manage recipes and the meal plan, and push the list to Coles. Children can view and make suggestions. Deny by default; every mutating RPC re-checks the role server-side, whatever the UI shows (IDN-032, IDN-034).
- **Deployment**: `deploy/docker-compose.yml` runs on .217 (`~/mise`) as `mise` (:5600) + `mise-auth` (:5601, the mock OIDC provider) on the external `shared` network, using the shared pg17 container (`Host=postgres`, database and role `mise`). `deploy/traefik/mise.yml` is installed on .29 at `~/traefik/config/dynamic/mise.yml` for `mise.skywalker.net.au` and `mise-auth.skywalker.net.au`. Its `mise-compress` compresses Mise's text responses (never event streams); Traefik compresses nothing by itself. Production signs in with Entra ID by certificate (`docs/entra-id.md`): the `MISE_AUTH_*` lines in `~/mise/.env` and `~/mise/certs/mise.pfx` on .217 (owned by uid 1654; expires 22 December 2028); without those lines it falls back to the mock. `mise` is open to the internet; `mise-auth` keeps `home-ipallowlist`, and `mise` must get it back before any return to the mock, which signs anyone in. The mock OIDC login gives anyone the `parent` role, except usernames starting `child-`/`kid-`, which get `child`, and `norole-`, which get none.
- **Hosting**: a home server/NAS with Docker Compose. One all-in-one container plus PostgreSQL, with Wolverine on the PostgreSQL transport (ARCH-031, ARCH-040, ARCH-082). Aspire for local development (ARCH-045).
- **Remote access**: a self-hosted reverse proxy (Caddy or Traefik) with Let's Encrypt on our own domain, port-forwarded from the router. Mise is **internet-facing**, so deny-by-default auth (IDN-032) is the real perimeter. Never add an anonymous endpoint without deliberately marking it public. Readiness and health endpoints must not leak internals.

## Open decisions

- Coles terms of service: not yet checked. Check them before shipping the extension (ADR-0001).
