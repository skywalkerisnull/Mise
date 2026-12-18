# Phase 2: Plan redesign (kinds, takeaway, leftovers, move/skip) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the meal plan four kinds of meal (recipe, freezer, leftovers, takeaway from saved places), several planned meals per slot, moving and skipping meals that didn't happen without buying twice, and rebuild the plan UI: the phone Tonight card, day tiles, day, add and didn't-happen sheets, and the desktop planning board with its shelf and drag and drop.

**Architecture:** API first. `mise.plans.v1` gains additive fields (`kind = 14` … `note = 17`, output-only `19`–`25`; `18` is left free for phase 3's `eater_ids`), `MoveMealEntry` (`:move`, one RPC for drag, "Move to…" and "didn't happen"), `SkipMealEntry` (`:skip`), `SetShoppingListShopped`, and a new `TakeawayService`. The rules live in small pure classes (`MealKinds`, `LeftoversRules`, `ShoppingSources`, `ShoppingWeeks`, `MovePlanner`) that the gRPC handlers call, so they are unit-tested without a database. The web side stays static SSR + htmx: each new screen is a full page (works without JS) whose panel is also served as a fragment that `wwwroot/js/panel.js` opens in a `<dialog>` (sheet on phone, drawer on desktop, same markup). Every plan action is a form post that redirects to `/plan/{week}`, or, under htmx, returns the `PlanBody` fragment. `wwwroot/js/board.js` adds HTML5 drag and drop on top of forms that already work.

**Tech Stack:** .NET 11, gRPC + JSON transcoding, EF Core + PostgreSQL 17, Blazor static SSR + htmx 2, xUnit v3, `HtmlRenderer` + AngleSharp (component tests), Testcontainers, Playwright for .NET.

**Spec:** `docs/superpowers/specs/2026-12-18-fridge-door-redesign-design.md`. Its last section, "Decisions from the builder check", wins where it disagrees with earlier text. Design references: `src/Mise.Server/wwwroot/css/mise.css` (canonical since phase 1), `docs/design/SCREENS-SPEC.md`, `docs/design/screens/*.dc.html`. The ones for this phase are `m-plan`, `m-plan-morning`, `m-plan-child`, `m-plan-empty`, `m-day`, `m-add-cook`, `m-add-leftovers`, `m-add-takeaway`, `m-didnt-happen`, `m-didnt-happen-swap`, `m-takeaway`, `m-takeaway-edit`, `d-plan`, `d-add`, `d-didnt-happen` and `d-takeaway`. Phase 1's plan, `docs/superpowers/plans/2026-12-18-phase1-design-system-shell.md`, lists the Ui components and the restyle rules that are already in place.

## Global Constraints

- Static SSR + htmx only: never `@rendermode`, no SignalR circuit, no WebAssembly (ADR-0002). **Every action also works as a plain form post with JavaScript off**: drag and drop and sheets are enhancements over links and forms.
- Proto first: write and review the proto change before the handler. Every RPC has a `google.api.http` annotation, and every field and method has a description comment (ARCH-006). Changes are additive within `mise.plans.v1`. `buf lint` (STANDARD) and `buf breaking --against '.git#branch=main'` stay clean. Do not hand-write controllers for API routes.
- Field numbers: `MealEntry` uses `14`–`17` as the spec names them and `19`–`25` for new output-only fields. **Do not use or `reserve` 18** (phase 3 `eater_ids`).
- Persistence: EF Core native columns (no JSONB). Each migration comes from `dotnet ef migrations add <Name> --project src/Mise.Server --output-dir Data/Migrations` (run `dotnet tool restore` first) and is forward-only. Never edit an applied migration (ARCH-020–022). Back-fill data with `migrationBuilder.Sql` inside the new migration.
- Auth: deny by default. `MealPlanService` and `TakeawayService` are `[Authorize(Policy = MisePolicies.Member)]`. Every mutating RPC except `VoteForMealEntry` is `[Authorize(Policy = MisePolicies.Parent)]`, and every parent-only web endpoint has `.RequireAuthorization(MisePolicies.Parent)`. The UI hides parent controls from children, but the server decides (IDN-032/034).
- Warnings are errors: every task ends with `dotnet build Mise.slnx` reporting 0 warnings and 0 errors.
- Raw colours live only in the custom-property declarations in `wwwroot/css/mise.css` (ARCH-071; `StylesheetTests` guards this). No inline `style` attributes with colours, and no hex in `.razor`/`.js`.
- Copy: sentence case, Australian English, buttons say what happens, no emoji. Every meal kind shows colour, icon and word: Recipe (`IconName.Recipe`, `k-recipe`), Freezer (`Freezer`, `k-freezer`), Leftovers (`Leftovers`, `k-leftovers`), Takeaway (`Takeaway`, `k-takeaway`). The words in the UI are "Recipe", "Freezer", "Leftovers", "Takeaway", and the kind picker labels are "Cook", "Freezer", "Leftovers", "Takeaway".
- Desktop layout from `min-width: 64rem`, phone below it, one markup for both, toggled with the existing `.only-phone` / `.only-desktop` classes. Touch targets are at least 44 px on phone. Each page has exactly one visible `h1` in each layout (`LayoutSweepTests`).
- Commits go on branch `fridge-door` only. Never push, never deploy, never touch `main`. Commit messages end with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01FUr7UTBr8xeXHDPKhnrrPh
  ```
- **Test verdicts** (binding on every worker, verbatim from the user's standing instructions): "On any repo that streams its test runs into Meridian (Meridian itself, Forge), there is exactly one acceptable way to answer "did the tests pass": 1. Run the tier through the sanctioned wrapper so the results stream into Meridian. 2. Read the pass/fail back from Meridian — the ===== VERDICT (from Meridian) ===== block the wrapper prints (launch id, results: N total · N passed · N failed, RESULT:), or the launch itself via the API/MCP. 3. Report it by quoting the launch id and meridian.git.sut-sha. Reading a local file or console line to establish that verdict is prohibited. Not a .trx, not .ci-trx/raw/*.trx.notaverdict, not <Counters>, not run.json, not a coverage file, not an xUnit Passed!/Failed! line, not a dotnet exit code, not a task notification's exit code. If there is no verdict, the answer is "no verdict." This binds every worker you spawn. A worker that cannot run tiers reports "builds clean, tiers not run, no Meridian verdict" — never a bare N/N passed."
  Use `dotnet test --filter …` for red/green while working, but never report it as the result. Each task's last step runs the affected tiers through `scripts/test.sh <tier>` and records the VERDICT block (launch id and `meridian.git.sut-sha`) in the task's notes. If the block is missing or says `RESULT: NO VERDICT`, record "no verdict". Every phase 1 run ended that way because there is no `mise` Meridian project for the key.

## Calls made without the user (asleep; noted for review)

1. **Takeaway titles.** A takeaway entry's title snapshot is the place's name ("Rosso's Pizza"). The usual order lives on the place (`TakeawayPlace.note`, labelled "Usual order") and is **pre-filled by the UI** into the entry's note. The server does not default it, so the API stays explicit. The renders' "Pizza from Rosso's" headline is sample-data drift.
2. **Leftovers titles** follow the spec: "Leftovers: <source title>" is snapshotted at create, and the sub line reads "Leftovers from Sunday". The renders' "Rib eye rolls" would come from a note.
3. **Moved meals carry their leftovers.** When a leftovers source moves (drag, "Move to…", didn't happen or swap), its leftovers entries move by the same number of days into the same slot, so the fridge window always holds. Several planned meals per slot are allowed, so this never collides. The renders' "goes to Use soon until you plan them" would need an unscheduled-leftovers state, which is deferred. A move that would leave *any* moved leftovers entry outside 1–3 days after its source is refused with FAILED_PRECONDITION.
4. **Swap** (spec: "a swap moves the whole slot"). The target slot's PLANNED entries, minus the moved entry's own leftovers, go to the moved entry's old day and slot. If that day is already past (before today), they go to the **next night from today, other than the target, whose slot has no PLANNED meal**, searching 14 days ahead, as the render "the next night with no dinner planned" shows. If no such night exists, the move is refused. Only PLANNED entries can swap.
5. **A planned meal moved into a slot with an open vote closes the vote**: the slot's candidates are removed, as `:choose` does and the render ("Thursday's vote closes") shows. This applies to drag as well, and the drop hint says so.
6. **Moving a candidate** keeps its votes, except those from people who already voted for another option in the target slot. Their vote there stands (one vote per person per slot).
7. **"Yes, we did" / "Had it"**: `:cook` now accepts every PLANNED kind and means "we had it". Only a RECIPE meal with `extra_to_freeze > 0` makes a freezer batch. It used to refuse freezer meals; nothing depended on that refusal.
8. **Skip** applies to PLANNED entries only. A skipped freezer meal that wasn't cooked puts its portions back, as removal does. Skipping a meal that leftovers come from is refused, as deleting it is. There is no un-skip in this phase.
9. **"Done shopping"** is a parent button on the Shopping page, backed by `SetShoppingListShopped` (`via` DONE or COLES, so the Coles extension can mark a week later). It can be undone ("Not done yet"). The shopping list for a week is built from PLANNED RECIPE entries whose `shopping_week` is that week, plus the servings of PLANNED leftovers that come from them.
10. **The didn't-happen and Move-to flows are two-step without JS.** The first form GETs the same page with `?what=&to=` to show the consequences (swap card and alerts). The final button posts `/plan/entries/{id}/move` (or `/skip`, or `/leftovers`). With htmx, changing a radio re-renders the panel body in place.
11. **One overlay for phone and desktop**: a new `OverlayKind.Panel` renders a bottom sheet below 64rem and a right-hand drawer from 64rem, in the same markup. The panels are full pages without JS (the plan behind them, the dialog rendered `open`) and fragments under htmx (`/_`-prefixed routes, opened with `showModal()` by `panel.js`).
12. **Out of scope here and left visible**: "Who's eating", "3 of 4 home" and avatars (phase 3); "Start cooking" (phases 4–5). The day sheet links "Start prepping" to `/recipes/{id}/prep` when the recipe has a roast guide, else "Recipe". Also out: "Copy this week's dinners" on the empty week (no spec backing), the Coles sheet, and "Usual order" auto-fill on the server.
13. **Desktop board actions**: each card has a `Menu` ("Move to…", "Didn't happen", "Remove") as the no-JS path. Cells are links to the add panel for that day and slot. Shelf items have a "+" link to the add panel with the item pre-selected and a day and slot picker.
14. **Shelf contents**: *Use soon* lists stale freezer batches (`stale`), then planned recipe meals from the last 3 days that have no planned leftovers yet ("Bolognese leftovers · From Tuesday · until Friday"). *From the garden: <items>* lists up to 4 `MatchRecipes` results for the in-season garden items. *Our takeaway places* follows. The search box filters recipes (via `ListRecipes q`), places and batches by name. Children get no shelf.

## Review Focus

1. **Moving a meal its own leftovers come from** (drag Sunday's roast to Monday where its leftovers sit, swap Sunday with Monday, or "didn't happen" to Thursday): the leftovers follow by the same offset and are never left before or more than 3 days after their source. Pinned in Task 4 (`MovePlannerTests.Leftovers_follow_their_source_by_the_same_offset`, `…Swapping_with_your_own_leftovers_moves_them_along_not_back`).
2. **Moving a meal after its week was shopped**: it stays on the old week's list and does not appear on the new week's. Unshopped, it follows. Pinned in Task 4 (`MealPlanMoveApiTests.A_meal_moved_after_shopping_stays_on_the_bought_list`).
3. **A voter's option moved into a slot where they already voted**: they still have exactly one vote in that slot. Pinned in Task 4 (`MealPlanMoveApiTests.Moving_an_option_keeps_one_vote_per_person_per_slot`).
4. **Hostile or odd menu links** (`javascript:alert(1)`, `data:text/html,…`, `//evil.example`, `ftp://x`, 600 characters long): rejected with INVALID_ARGUMENT on `menu_url`, and never rendered as a link. Pinned in Task 1 (`TakeawayRulesTests.Menu_url_must_be_absolute_http_or_https`).
5. **Swapping from a night that has passed** with no free night in the next fortnight: a clear FAILED_PRECONDITION, nothing changed. With a free night, the swapped meals go there and that night's vote closes. Pinned in Task 4 (`MovePlannerTests.Swap_from_a_past_night_sends_the_other_meals_to_the_next_free_night`, `…refuses_when_no_night_is_free`).

---

## File structure

```
proto/mise/plans/v1/plans.proto            + MealKind, SKIPPED, ShoppedVia, MealEntry 14–17 & 19–25, LeftoversUse,
                                             Move/Skip/SetShoppingListShopped, Week.shopped_time, ShoppingList.shopped_*
proto/mise/plans/v1/takeaway.proto         TakeawayService + TakeawayPlace
src/Mise.Server/
  Data/PlanEntities.cs                     + MealEntryEntity fields, TakeawayPlaceEntity, ShoppedWeekEntity
  Data/MiseDbContext.cs                    + mappings, constraints
  Data/Migrations/*_MealKindsAndTakeaway.cs, *_ShoppingWeeksAndSkip.cs
  Plans/MealKinds.cs                       kind inference + per-kind validation (pure)
  Plans/LeftoversRules.cs                  fridge window, source checks (pure)
  Plans/ShoppingSources.cs                 which entries are bought for, and how many servings (pure)
  Plans/ShoppingWeeks.cs                   shopping_week after a move (pure)
  Plans/MovePlanner.cs                     relocations for :move incl. swap, leftovers, closed votes (pure)
  Plans/TakeawayRules.cs                   place validation incl. menu URL (pure)
  Plans/TakeawayGrpcService.cs
  Plans/MealPlanGrpcService.cs             kinds, leftovers, shopping_week, :move, :skip, :shopped, :cook widened
  Web/MiseApiClient.cs                     + takeaway, move, skip, shopped
  Web/MealText.cs                          kind word/icon/tone, tile detail lines, day labels (pure)
  Web/PlanModel.cs                         PlanModel/DayPlan/ShelfModel + PlanView.Build (pure) + PlanLoader (API calls)
  Web/WebEndpoints.cs                      plan, panel fragment, takeaway and shopping endpoints
  Web/Components/Ui/Overlay.razor          + OverlayKind.Panel, Subtitle
  Web/Components/Ui/InputStepper.razor     number input with −/+ (JS-enhanced)
  Web/Components/Plan/                     PlanBody, TonightCard, MorningPrompt, MealTile, VoteTile, DayPanel,
                                           AddMealPanel, DidntHappenPanel, MoveToPanel, PlanBoard, BoardCard, Shelf,
                                           NightPicker, KindPicker
  Web/Components/Pages/Plan.razor          /plan, /plan/{Week} (PlanBody)
  Web/Components/Pages/PlanDay.razor, PlanAdd.razor, PlanDidntHappen.razor, PlanMoveTo.razor
  Web/Components/Pages/Takeaway.razor, TakeawayEdit.razor
  Web/Components/Partials/DayCard.razor    deleted in Task 7
  Web/AppNav.cs                            + Takeaway places
  wwwroot/js/panel.js, wwwroot/js/board.js, wwwroot/css/mise.css (+ plan section)
tests/Mise.UnitTests/Plans/*Tests.cs, Web/MealTextTests.cs, Web/PlanModelTests.cs, Ui/PlanComponentTests.cs
tests/Mise.IntegrationTests/MealKindsApiTests.cs, TakeawayApiTests.cs, LeftoversApiTests.cs,
                           MealPlanMoveApiTests.cs, ShoppingWeekApiTests.cs
tests/Mise.EndToEndTests/PlanUi.cs (helpers), TakeawayJourneyTests.cs, AddMealJourneyTests.cs,
                         PlanJourneyTests.cs (rewritten), DidntHappenJourneyTests.cs, BoardJourneyTests.cs
```

Integration tests follow `MealPlanApiTests`: each test plans in its own far-future week (`FreshWeek()`) and checks dates relative to it. For "on or before today" (`order_count`), plan in 2020. E2E tests follow `PlanJourneyTests`: far-future weeks, unique titles, and any meal planned in the current week is removed in a `finally`.

---

### Task 1: Meal kinds and takeaway places (API)

**Files:**
- Modify: `proto/mise/plans/v1/plans.proto`; Create: `proto/mise/plans/v1/takeaway.proto`
- Modify: `src/Mise.Server/Data/PlanEntities.cs`, `Data/MiseDbContext.cs`; Create migration `MealKindsAndTakeaway`
- Create: `src/Mise.Server/Plans/MealKinds.cs`, `Plans/TakeawayRules.cs`, `Plans/TakeawayGrpcService.cs`
- Modify: `src/Mise.Server/Plans/MealPlanGrpcService.cs` (CreateMealEntry, ToContract, GetWeek includes), `Program.cs` (map `TakeawayGrpcService`)
- Test: `tests/Mise.UnitTests/Plans/MealKindsTests.cs`, `Plans/TakeawayRulesTests.cs`; `tests/Mise.IntegrationTests/MealKindsApiTests.cs`, `TakeawayApiTests.cs`

**Interfaces:**
- Produces (proto, `mise.plans.v1`):
  ```proto
  enum MealKind { MEAL_KIND_UNSPECIFIED = 0; MEAL_KIND_RECIPE = 1; MEAL_KIND_FREEZER = 2; MEAL_KIND_LEFTOVERS = 3; MEAL_KIND_TAKEAWAY = 4; }
  // MealEntry additions
  MealKind kind = 14;                 // unspecified on create = inferred from the one id set; always set on output
  string leftovers_of_entry_id = 15;  // LEFTOVERS (rules arrive in Task 2; until then LEFTOVERS create is INVALID_ARGUMENT "Leftovers aren't available yet")
  string takeaway_place_id = 16;      // TAKEAWAY
  string note = 17;                   // any kind, ≤ 200 chars
  string menu_url = 25;               // output only: the takeaway place's menu link
  // takeaway.proto
  service TakeawayService {
    rpc ListTakeawayPlaces  GET    /v1/takeaway-places                       -> ListTakeawayPlacesResponse { repeated TakeawayPlace places = 1; }
    rpc CreateTakeawayPlace POST   /v1/takeaway-places        body "place"   response_body "place"
    rpc UpdateTakeawayPlace PUT    /v1/takeaway-places/{place.id} body "place" response_body "place"
    rpc DeleteTakeawayPlace DELETE /v1/takeaway-places/{id}
  }
  message TakeawayPlace { string id = 1; string name = 2; string menu_url = 3; string note = 4;
                          int32 order_count = 5; string last_ordered = 6; google.protobuf.Timestamp create_time = 7; }
  ```
  Leave a comment `// 18 is reserved for eater_ids (phase 3); do not use it.` where 18 would go. Do not use the `reserved` keyword.
- Produces (C#):
  - `public static class MealKinds { public static (MealKind Kind, Dictionary<string,string> Errors) Resolve(MealEntry input); }`. Kind inference: exactly one of `recipe_id`, `freezer_batch_id`, `leftovers_of_entry_id`, `takeaway_place_id` must be set and must match `kind` when `kind` is given. Errors are keyed by proto field name: `"kind"` for none, several, or a mismatch ("Choose one meal: a recipe, a freezer meal, leftovers or a takeaway place."); `"extra_to_freeze"` when > 0 on any non-RECIPE kind ("Only a recipe you cook can have extra to freeze."); `"note"` when over 200 ("Keep the note under 200 characters.").
  - `public static class TakeawayRules { public const int NameMax = 80, NoteMax = 200, MenuUrlMax = 500; public static Dictionary<string,string> Validate(TakeawayPlace place); public static string NameKey(string name); }`. Name is required and at most 80 after trim. The menu URL is optional, otherwise an absolute `http`/`https` `Uri` with a host, at most 500 characters ("Give a web link starting https:// or http://."). `NameKey` is the name trimmed, lower-cased (invariant) with single spaces.
  - Entities: `MealEntryEntity` gains `short Kind`, `Guid? LeftoversOfEntryId`, `MealEntryEntity? LeftoversOf`, `Guid? TakeawayPlaceId`, `TakeawayPlaceEntity? TakeawayPlace`, `string Note = ""`. New `TakeawayPlaceEntity { Guid Id; string Name; string NameKey; string MenuUrl = ""; string Note = ""; DateTimeOffset CreatedAt; DateTimeOffset UpdatedAt; }`.
  - `MiseDbContext.TakeawayPlaces`. Table `takeaway_places` with a unique index on `name_key`. `meal_entries` gets `kind smallint not null` (back-filled `CASE WHEN freezer_batch_id IS NOT NULL THEN 2 ELSE 1 END`, then the default dropped), `leftovers_of_entry_id uuid null` (self FK, `ON DELETE SET NULL`), `takeaway_place_id uuid null` (FK, `ON DELETE SET NULL`), and `note varchar(200) not null default ''`. Check constraints: `ck_meal_entries_kind` (`kind BETWEEN 1 AND 4`); `ck_meal_entries_kind_link`, where only the column matching `kind` may be non-null (it may also be null: a deleted recipe or place keeps the title snapshot):
    `(kind = 1 AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 2 AND recipe_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 3 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 4 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL)`; and `ck_meal_entries_extra_kind` (`kind = 1 OR extra_to_freeze = 0`).
  - `order_count` / `last_ordered`: the count and latest date of PLANNED TAKEAWAY entries for the place with `date <= Weeks.Today(clock, configuration)`. List order is `order_count` descending, then name (ordinal, ignoring case).
  - Create a TAKEAWAY entry: the place must exist (else INVALID_ARGUMENT `takeaway_place_id` "That place doesn't exist."). Title = the place name. Servings = the request's or 4. Freezer and recipe creation is unchanged apart from setting `Kind`.

- [x] **Step 1: Write the proto changes** as above, with description comments. Update the `CreateMealEntry` and `MealEntry.recipe_id` comments to mention kinds. Run `buf lint` (clean) and `buf breaking --against '.git#branch=main'` (clean).

- [x] **Step 2: Write the failing unit tests**

```csharp
// MealKindsTests
[Theory]
[InlineData("recipe", MealKind.Recipe)] [InlineData("freezer", MealKind.Freezer)]
[InlineData("leftovers", MealKind.Leftovers)] [InlineData("takeaway", MealKind.Takeaway)]
public void Unspecified_kind_is_inferred_from_the_one_id_set(string which, MealKind expected); // Errors empty, Kind == expected
[Fact] public void No_id_or_two_ids_is_invalid();               // Errors.ContainsKey("kind") for {} and {recipe_id, takeaway_place_id}
[Fact] public void A_kind_that_does_not_match_its_id_is_invalid(); // kind=TAKEAWAY + recipe_id → "kind"
[Fact] public void Only_recipes_take_extra_to_freeze();          // takeaway + extra 2 → "extra_to_freeze"; recipe + extra 2 → ok
[Fact] public void Notes_are_capped_at_200();                    // 201 chars → "note"; 200 → ok
// TakeawayRulesTests
[Theory]
[InlineData("javascript:alert(1)")] [InlineData("data:text/html,hi")] [InlineData("//evil.example")]
[InlineData("ftp://x.example")] [InlineData("rossos.com.au/menu")]
public void Menu_url_must_be_absolute_http_or_https(string url); // Validate(...).ContainsKey("menu_url"); also a 501-char https URL fails; "https://rossos.example/menu" and "" pass
[Fact] public void Name_is_required_and_at_most_80(); // "" and 81 chars → "name"
[Fact] public void NameKey_ignores_case_and_spacing(); // NameKey("  Rosso's   PIZZA ") == "rosso's pizza"
```

- [x] **Step 3: Run them to see them fail**: `dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~MealKindsTests|FullyQualifiedName~TakeawayRulesTests"`. Expect FAIL (types missing).

- [x] **Step 4: Implement** `MealKinds`, `TakeawayRules`, the entities, the mappings and the migration (`dotnet ef migrations add MealKindsAndTakeaway …`; add the `kind` back-fill with `migrationBuilder.Sql` between adding the column and adding the constraints). Then `TakeawayGrpcService` (Member; Create/Update/Delete need Parent; duplicate `name_key` → INVALID_ARGUMENT `name` "You already have a place called {name}."; Delete of a missing id → NOT_FOUND "Takeaway place") and the CreateMealEntry/ToContract changes (`kind`, `takeaway_place_id`, `note`, `menu_url` from the included place; `RecipeTitle` falls back to the `Title` snapshot). Map the service in `Program.cs`.

- [x] **Step 5: Run the unit tests**: PASS.

- [x] **Step 6: Write the integration tests** (Testcontainers, as `MealPlanApiTests`)

```csharp
// MealKindsApiTests
[Fact] Each_kind_can_be_planned_and_reads_back_with_its_kind();
  // recipe → kind MEAL_KIND_RECIPE; freezer batch → MEAL_KIND_FREEZER; place → MEAL_KIND_TAKEAWAY, recipeTitle == place name,
  // note round-trips, menuUrl == place's
[Fact] A_mismatched_kind_and_id_is_rejected();         // kind TAKEAWAY + recipeId → 400 with field "kind"
[Fact] Existing_style_requests_without_kind_still_work(); // POST {date, slot, recipeId} → kind RECIPE
// TakeawayApiTests
[Fact] A_parent_manages_places_and_everyone_can_read_them(); // create, update, list, delete; child GET 200, child POST/PUT/DELETE 403
[Fact] Place_names_are_unique_ignoring_case();             // "Thai Orchid {tag}" then "thai orchid {tag}" → 400 field "name"
[Fact] Order_count_counts_planned_takeaway_nights_up_to_today();
  // place P: PLANNED on 2020-03-07 and 2020-03-14, CANDIDATE 2020-03-21, PLANNED in FreshWeek (future)
  // → orderCount 2, lastOrdered "2020-03-14"; list puts P before a place with 0
[Fact] Deleting_a_place_leaves_its_nights_on_the_plan();   // delete P → the week still has the entry: kind TAKEAWAY, recipeTitle == name, takeawayPlaceId ""
[Fact] A_javascript_menu_link_is_rejected();               // 400 field "menu_url"
```

- [x] **Step 7: Run them**: `dotnet test tests/Mise.IntegrationTests --filter "FullyQualifiedName~MealKindsApiTests|FullyQualifiedName~TakeawayApiTests|FullyQualifiedName~MealPlanApiTests"`. Expect PASS (the existing plan tests still pass).

- [x] **Step 8: Build, verdicts, commit**: `dotnet build Mise.slnx` clean, `buf lint` clean. Run `scripts/test.sh unit` and `scripts/test.sh integration` and record the VERDICT blocks or "no verdict". Then:
```bash
git add proto src/Mise.Server tests
git commit -m "Meal kinds and takeaway places: proto, storage and API" -m "<trailer lines>"
```

**Notes (Task 1, as built):**
- `buf breaking --against '.git#branch=main'` cannot clone this repo (it is SHA-256; buf's git client is SHA-1). It was run against a `git archive main buf.yaml proto` export instead: clean. Later tasks should do the same.
- Migration back-fill corrected: the plan's `CASE WHEN freezer_batch_id IS NOT NULL THEN 2 ELSE 1 END` would make a freezer meal whose batch was deleted (FK SET NULL) a recipe with no recipe. Recipe meals cascade-delete with their recipe, so a null `recipe_id` always means a freezer meal: the back-fill is `CASE WHEN freezer_batch_id IS NOT NULL OR recipe_id IS NULL THEN 2 ELSE 1 END`.
- The "choose one meal" error moved from field `recipe_id` to `kind` (`MealKinds.OneMeal`); nothing in the web layer keyed on the old field. A freezer meal with extra to freeze now gets "Only a recipe you cook can have extra to freeze." under `extra_to_freeze`.
- A TAKEAWAY entry's `recipe_title` is the place's current name while the place exists, then the snapshot, as for recipes and freezer batches. The shopping list now selects `kind = RECIPE` explicitly.
- `TakeawayRules.IsWebLink` is public so the UI can reuse it (Task 5) before rendering a menu link. A lost race on the unique `name_key` index maps to the same `name` error as the pre-check.
- Extra tests beyond the plan: kind matching its id is kept; notes over 200 on places; "https://" alone is rejected; takeaway to a missing place (`takeaway_place_id`); takeaway with extra to freeze over the API; rename to a different case of the same name is allowed; anonymous list is 401.
- `scripts/test.sh unit` (launch 4173347657302056451) and `scripts/test.sh integration` (launch 836454350691205798), `meridian.git.sut-sha` 184d53b1…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 2: Leftovers

**Files:**
- Modify: `proto/mise/plans/v1/plans.proto` (LeftoversUse, fields 22–23, doc comments), `Plans/MealPlanGrpcService.cs`, `Plans/ShoppingListBuilder.cs` (unchanged signature; see below)
- Create: `src/Mise.Server/Plans/LeftoversRules.cs`, `Plans/ShoppingSources.cs`
- Test: `tests/Mise.UnitTests/Plans/LeftoversRulesTests.cs`, `Plans/ShoppingSourcesTests.cs`; `tests/Mise.IntegrationTests/LeftoversApiTests.cs`

**Interfaces:**
- Consumes: Task 1's `MealKind`, `MealEntryEntity.LeftoversOfEntryId`.
- Produces (proto): `message LeftoversUse { string entry_id = 1; string date = 2; int32 servings = 3; }`, then on `MealEntry`: `repeated LeftoversUse leftovers = 22;` (output only: PLANNED leftovers made from this meal, by date) and `string leftovers_source_date = 23;` (output only: for LEFTOVERS, the source's date).
- Produces (C#):
  - `public static class LeftoversRules { public const int FridgeDays = 3; public const int DefaultServings = 4; public static string? CheckSource(MealKind sourceKind, MealEntryStatus sourceStatus, DateOnly sourceDate, DateOnly leftoversDate); public static string InUseMessage(DateOnly leftoversDate); }`. `CheckSource` returns null when allowed, else the message: not RECIPE → "Leftovers come from a recipe you cooked."; not PLANNED → "Pick that meal before planning its leftovers."; `leftoversDate <= sourceDate` → "Leftovers have to come after the meal."; more than 3 days later → "That's more than 3 days after the meal: too long in the fridge." `InUseMessage(d)` → `"{dddd}'s leftovers come from this meal: remove them first."` (en-AU day name).
  - `public sealed record ShoppingCandidate(Guid Id, MealKind Kind, MealEntryStatus Status, DateOnly ShoppingWeek, Guid? LeftoversOf, int Servings, int ExtraToFreeze);`
    `public static class ShoppingSources { public static IReadOnlyDictionary<Guid, int> ServingsToBuy(DateOnly weekStart, IEnumerable<ShoppingCandidate> entries); }`. The result maps each PLANNED RECIPE entry whose `ShoppingWeek == weekStart` to `Servings + ExtraToFreeze + Σ Servings of PLANNED LEFTOVERS entries whose LeftoversOf is it`. Candidates, skipped entries, freezer, takeaway and the leftovers entries themselves are never keys. In this task `ShoppingWeek` is `Weeks.StartOf(Date)`, computed in the handler; Task 3 makes it a column.
- Behaviour in `MealPlanGrpcService`:
  - Create LEFTOVERS: parse `leftovers_of_entry_id` (bad or missing → INVALID_ARGUMENT `leftovers_of_entry_id` "That meal doesn't exist."). `CheckSource` failure → INVALID_ARGUMENT on `leftovers_of_entry_id` with that message. Title = `"Leftovers: " + source title` (capped at 200). Servings default to 4. Remove Task 1's "not available yet" guard.
  - Delete: if any entry (PLANNED or CANDIDATE) has `LeftoversOfEntryId == id` → FAILED_PRECONDITION `InUseMessage(earliest such date)`.
  - Choose: a LEFTOVERS candidate re-checks `CheckSource` against its source (FAILED_PRECONDITION with the message if it fails).
  - GetShoppingList: load entries where `Status == Planned && Kind == Recipe && date in week` plus PLANNED LEFTOVERS with `LeftoversOfEntryId` in that set. Call `ShoppingSources.ServingsToBuy` and pass each entry's total as `PlannedServings` to the unchanged `ShoppingListBuilder.Build`.
  - ToContract: fill `leftovers` (load with a separate query per GetWeek: PLANNED leftovers whose source is in the week, any date) and `leftovers_source_date`.

- [x] **Step 1: Proto fields 22–23 + `LeftoversUse`**. Update the comments on `GetShoppingList` ("…plus servings for planned leftovers made from them") and `DeleteMealEntry` ("Refused while leftovers come from it"). Run `buf lint`.

- [x] **Step 2: Write the failing unit tests**

```csharp
// LeftoversRulesTests
[Theory] [InlineData(1, true)] [InlineData(3, true)] [InlineData(4, false)] [InlineData(0, false)] [InlineData(-1, false)]
public void The_fridge_window_is_one_to_three_days_after(int daysAfter, bool allowed);
[Fact] public void Only_a_planned_recipe_can_have_leftovers(); // FREEZER/TAKEAWAY/LEFTOVERS kind → message; CANDIDATE → "Pick that meal before planning its leftovers."
[Fact] public void InUse_names_the_day();                    // InUseMessage(2026-12-21) == "Monday's leftovers come from this meal: remove them first."
// ShoppingSourcesTests (week 2026-12-19)
[Fact] public void Planned_leftovers_add_their_servings_to_the_source(); // roast 6 + leftovers 4 → {roast: 10}
[Fact] public void Extra_to_freeze_is_bought_for();                      // bolognese 5 + extra 4 → 9
[Fact] public void Candidate_leftovers_add_nothing();                    // roast 6 + CANDIDATE leftovers 4 → 6
[Fact] public void Only_planned_recipes_in_the_shopping_week_are_bought(); // CANDIDATE recipe, SKIPPED (status 3) recipe, FREEZER, TAKEAWAY, other week → absent
[Fact] public void Leftovers_in_the_next_week_still_count_for_the_source(); // source in week, leftovers (ShoppingWeek next week) → added
```

- [x] **Step 3: Run to fail**, then **implement** `LeftoversRules` and `ShoppingSources`. Note that `MealEntryStatus.Skipped` doesn't exist until Task 3: build the test's skipped candidate with `(MealEntryStatus)3`.

- [x] **Step 4: Wire the handler** as described. Run the unit tests: PASS.

- [x] **Step 5: Integration tests**

```csharp
// LeftoversApiTests
[Fact] Leftovers_add_servings_to_the_source_on_the_shopping_list();
  // recipe "Roast {tag}" serves 6 with "600 g beef{tag}"; plan Sunday serves 6; shopping beef = 600 g
  // add leftovers Monday from it (servings 4) → shopping beef = 1000 g; Week: roast.leftovers[0] {date Monday, servings 4};
  // leftovers entry: kind LEFTOVERS, recipeTitle "Leftovers: Roast {tag}", leftoversSourceDate Sunday; not itself on the list
[Fact] Leftovers_outside_the_fridge_window_are_refused(); // same day and +4 days → 400 field "leftovers_of_entry_id"
[Fact] Leftovers_need_a_planned_recipe();                  // from a takeaway entry and from a candidate → 400
[Fact] A_meal_with_leftovers_cannot_be_removed();          // DELETE source → 400, message contains "Monday's leftovers come from this meal"; delete leftovers then source → 200
[Fact] Candidate_leftovers_add_nothing_until_chosen();     // candidate leftovers → list unchanged; :choose → servings added
```
Run them together with `MealPlanApiTests`: PASS.

- [x] **Step 6: Build, verdicts, commit**: clean build, `buf lint`; `scripts/test.sh unit` and `scripts/test.sh integration`; record the verdicts. `git commit -m "Leftovers: linked to a planned recipe, within 3 days, bought for with the source"` (+ trailer).

**Notes (Task 2, as built):**
- Create, delete and choose read the source (or the meal being removed) with `SELECT … FOR UPDATE` inside their transaction, so leftovers can't be added to a meal that is being removed at the same moment (the FK is `SET NULL`, which would otherwise orphan them silently).
- Choosing a LEFTOVERS candidate whose source is gone (its recipe was deleted, which cascades the source) is FAILED_PRECONDITION "The meal these leftovers came from isn't on the plan any more."
- The leftovers title uses the recipe's current title when the source still links one, else the source's snapshot. `LeftoversRules.Title` caps it at 200.
- `leftovers` (22) is filled on GetWeek and on every single-entry response for RECIPE entries; empty repeated fields render as `[]` in JSON.
- Extra tests beyond the plan: the CheckSource messages; skipped leftovers add nothing; default 4 servings with leftovers in the next week counted on the source's week only; a missing or malformed source id; leftovers before the source; a child can't plan leftovers (403).
- `buf lint` clean; `buf breaking` against a `git archive main` export clean.
- `scripts/test.sh unit` (launch 4545816629968754156) and `scripts/test.sh integration` (launch 2461191230300289551), `meridian.git.sut-sha` 14efe265…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 3: Skip, shopping week and "Done shopping" (API)

**Files:**
- Modify: `proto/mise/plans/v1/plans.proto`, `Data/PlanEntities.cs`, `Data/MiseDbContext.cs`, `Plans/MealPlanGrpcService.cs`, `Web/MiseApiClient.cs` (Skip, SetShoppingListShopped)
- Create: migration `ShoppingWeeksAndSkip`, `src/Mise.Server/Plans/ShoppingWeeks.cs`
- Test: `tests/Mise.UnitTests/Plans/ShoppingWeeksTests.cs`; `tests/Mise.IntegrationTests/ShoppingWeekApiTests.cs`; amend `MealPlanApiTests` only if an assertion depended on `:cook` refusing freezer meals (none found at planning time)

**Interfaces:**
- Produces (proto):
  ```proto
  MealEntryStatus: MEAL_ENTRY_STATUS_SKIPPED = 3;  // kept for history; not on any shopping list
  enum ShoppedVia { SHOPPED_VIA_UNSPECIFIED = 0; SHOPPED_VIA_DONE = 1; SHOPPED_VIA_COLES = 2; }
  MealEntry: string shopping_week = 19;  // output only, YYYY-MM-DD Saturday
             string moved_from = 20;     // output only, the date it was on before its last move ("" if never moved)
             string reason = 21;         // output only, why it moved or was skipped
             string frozen_on = 24;      // output only, FREEZER: the batch's frozen date
  Week: google.protobuf.Timestamp shopped_time = 3;          // set when the week's list is shopped
  ShoppingList: google.protobuf.Timestamp shopped_time = 3; ShoppedVia shopped_via = 4;
  rpc SkipMealEntry(SkipMealEntryRequest) returns (SkipMealEntryResponse) { post "/v1/meal-entries/{id}:skip" body "*" response_body "entry" }
    message SkipMealEntryRequest { string id = 1; string reason = 2; }  message SkipMealEntryResponse { MealEntry entry = 1; }
  rpc SetShoppingListShopped(SetShoppingListShoppedRequest) returns (SetShoppingListShoppedResponse) {
    post "/v1/weeks/{week_start}/shopping-list:shopped" body "*" }
    message SetShoppingListShoppedRequest { string week_start = 1; bool shopped = 2; ShoppedVia via = 3; }
    message SetShoppingListShoppedResponse {}
  ```
  Update the `CookMealEntry` comment to: "Marks a planned meal as had. For a recipe meal that means cooked: its extra_to_freeze portions, if any, become a new freezer batch."
- Produces (C#):
  - `MealEntryEntity`: `DateOnly ShoppingWeek`, `DateOnly? MovedFrom`, `string Reason = ""` (≤ 200). New `ShoppedWeekEntity { DateOnly WeekStart; short Via; string ShoppedBy = ""; DateTimeOffset ShoppedAt; }` → table `shopped_weeks` (PK `week_start`, `ck_shopped_weeks_via` `via BETWEEN 1 AND 2`).
  - Migration: add `shopping_week date` and back-fill `UPDATE meal_entries SET shopping_week = date - ((EXTRACT(DOW FROM date)::int + 1) % 7)` (Saturday start), then make it NOT NULL. Add `moved_from date null`, `reason varchar(200) not null default ''`, and an index on `shopping_week`. Replace `ck_meal_entries_status` with `status BETWEEN 1 AND 3` (drop and add in the same migration).
  - `public static class ShoppingWeeks { public static DateOnly AfterMove(DateOnly current, DateOnly newDate, bool currentIsShopped) => currentIsShopped ? current : Weeks.StartOf(newDate); }`
  - Create sets `ShoppingWeek = Weeks.StartOf(date)`. GetShoppingList now selects by `ShoppingWeek == start` (not by date range), keeping Task 2's leftovers join. GetWeek and GetShoppingList fill `shopped_time` (and `shopped_via`).
  - `SkipMealEntry` (Parent): PLANNED only, else FAILED_PRECONDITION "Only planned meals can be skipped.". Refused with `LeftoversRules.InUseMessage` while leftovers come from it. An uncooked FREEZER meal returns its portions (same SQL as Delete). Sets `Status = 3` and `Reason` (trimmed, ≤ 200, else INVALID_ARGUMENT `reason`).
  - `SetShoppingListShopped` (Parent): `shopped=true` upserts (`via` UNSPECIFIED → DONE), `false` deletes. Idempotent (`INSERT … ON CONFLICT (week_start) DO UPDATE`).
  - `CookMealEntry`: accepts any PLANNED kind. Only RECIPE with extra makes a batch.
  - `MiseApiClient`: `Task<MealEntry> SkipMealEntryAsync(string id, string reason, CancellationToken ct = default)`, `Task SetShoppingListShoppedAsync(string weekStart, bool shopped, CancellationToken ct = default)`.

- [x] **Step 1: Proto** as above. Run `buf lint` and `buf breaking`.
- [x] **Step 2: Failing unit test**
```csharp
[Fact] public void A_meal_follows_to_its_new_week_unless_its_old_week_was_shopped();
  // AfterMove(2026-12-19, 2026-12-29, false) == 2026-12-26; AfterMove(2026-12-19, 2026-12-29, true) == 2026-12-19;
  // AfterMove(2026-12-19, 2026-12-24, false) == 2026-12-19
```
- [x] **Step 3: Implement** the entities, mapping, migration (`dotnet ef migrations add ShoppingWeeksAndSkip …`), `ShoppingWeeks`, handlers and client methods. Run the unit tests: PASS.
- [x] **Step 4: Integration tests**
```csharp
// ShoppingWeekApiTests
[Fact] Entries_are_bought_for_in_their_own_week();            // shoppingWeek == FreshWeek Saturday for a Wednesday entry
[Fact] A_skipped_meal_leaves_the_shopping_list_and_stays_in_the_week();
  // plan recipe with "300 g rice{tag}"; :skip reason "Ate out" → list has no rice; week entry status MEAL_ENTRY_STATUS_SKIPPED, reason "Ate out"
[Fact] Skipping_a_freezer_meal_puts_its_portions_back();       // batch 5, plan 2 → 3, skip → 5
[Fact] A_meal_with_leftovers_cannot_be_skipped();              // 400, "leftovers come from this meal"
[Fact] Only_planned_meals_can_be_skipped();                    // candidate → 400
[Fact] Done_shopping_marks_and_unmarks_the_week();             // :shopped true → list.shoppedTime set, shoppedVia DONE, week.shoppedTime set; false → absent
[Fact] Children_cannot_skip_or_mark_shopping_done();           // child → 403 on :skip and :shopped
[Fact] Any_planned_meal_can_be_marked_had();                    // :cook on a takeaway entry → cooked true; no new freezer batch
```
Run with all of `MealPlanApiTests`, `LeftoversApiTests` and `MealKindsApiTests`: PASS.
- [x] **Step 5: Build, verdicts, commit**: `scripts/test.sh unit` and `scripts/test.sh integration`. `git commit -m "Skip meals, shopping weeks and a Done shopping marker"` (+ trailer).

**Notes (Task 3, as built):**
- The migration adds `shopping_week` nullable, back-fills it with the Saturday formula, then makes it NOT NULL (no column default left behind).
- `:skip` locks the row (`FOR UPDATE`) like delete, so leftovers can't be added to a meal while it is skipped. A reason over 200 characters is INVALID_ARGUMENT `reason`; an unknown id is NOT_FOUND. `:cook` on a skipped meal is FAILED_PRECONDITION "That meal was skipped."
- `:shopped` again on a shopped week keeps the first `shopped_at` and updates only `via` (`ON CONFLICT … DO UPDATE SET via`), so the Coles extension can mark a week a parent already finished; the proto comment says so. An unknown `via` value is INVALID_ARGUMENT.
- The JSON writes `shoppedVia` as `SHOPPED_VIA_UNSPECIFIED` when the week isn't shopped (enum defaults are emitted); `shoppedTime` is absent.
- Skipped entries still come back from GetWeek; the current `DayCard` shows them like planned meals until Task 7/8 render the "Skipped" line (nothing in the UI can skip yet).
- Extra tests beyond the plan: reason length, skip/cook after skip refused, `via` COLES, `frozenOn` on a freezer entry and "had" for a freezer meal.
- `buf lint` clean; `buf breaking` against a `git archive main` export clean; `dotnet build Mise.slnx` 0 warnings.
- `scripts/test.sh unit` (launch 3449326209351666847) and `scripts/test.sh integration` (launch 3437562370994613690), `meridian.git.sut-sha` 9aed298b…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 4: Moving meals (`:move`, swap, didn't happen)

**Files:**
- Modify: `proto/mise/plans/v1/plans.proto`, `Plans/MealPlanGrpcService.cs`, `Web/MiseApiClient.cs`
- Create: `src/Mise.Server/Plans/MovePlanner.cs`
- Test: `tests/Mise.UnitTests/Plans/MovePlannerTests.cs`; `tests/Mise.IntegrationTests/MealPlanMoveApiTests.cs`

**Interfaces:**
- Produces (proto):
  ```proto
  // Moves a meal (with its votes) to another day and slot. Parents only. Leftovers made from it move with it by the
  // same number of days. With swap, the target slot's planned meals go to this meal's old day and slot, or to the next
  // free night if that day has passed. A planned meal moved into a slot with open options closes that vote. Each moved
  // meal stays on its shopping list if that week was shopped, otherwise it moves to its new week's list. reason records
  // why ("Didn't happen"). Refused (FAILED_PRECONDITION) if any leftovers would end up outside 1–3 days after their meal.
  rpc MoveMealEntry(MoveMealEntryRequest) returns (MoveMealEntryResponse) {
    option (google.api.http) = { post: "/v1/meal-entries/{id}:move" body: "*" response_body: "entry" }; }
  message MoveMealEntryRequest { string id = 1; string date = 2; MealSlot slot = 3; string reason = 4; bool swap = 5; }
  message MoveMealEntryResponse { MealEntry entry = 1; }
  ```
- Produces (C#, `Mise.Server.Plans`):
  ```csharp
  public sealed record PlanItem(Guid Id, DateOnly Date, MealSlot Slot, MealKind Kind, MealEntryStatus Status, Guid? LeftoversOf);
  public sealed record Relocation(Guid Id, DateOnly Date, MealSlot Slot);
  public sealed record MovePlan(IReadOnlyList<Relocation> Moves, IReadOnlyList<Guid> ClosedCandidates);
  public sealed class MoveRefusedException(string message) : Exception(message);
  public static class MovePlanner
  {
      public const int FreeNightSearchDays = 14;
      /// <param name="items">Every non-skipped entry from (min(from, to) − 3 days) to (max(from, to) + 21 days).</param>
      public static MovePlan Plan(Guid entryId, DateOnly toDate, MealSlot toSlot, bool swap, IReadOnlyList<PlanItem> items, DateOnly today);
  }
  ```
  Rules, in order:
  1. The entry must be PLANNED or CANDIDATE ("Only planned meals and options can be moved."). A move to the same date and slot returns an empty plan. `swap` on a CANDIDATE is refused ("Only planned meals can swap.").
  2. *Followers* of a mover are its PLANNED or CANDIDATE LEFTOVERS entries (`LeftoversOf == mover.Id`). Each moves by the mover's day offset and keeps its own slot.
  3. Swap: the *others* are the PLANNED entries in (toDate, toSlot), excluding the entry and its followers. Their destination is the entry's old (date, slot) if that date ≥ `today`. Otherwise it is the first date d in [today, today + 13], d ≠ toDate, whose `entry.Slot` holds no PLANNED entry once the moves are applied. If there is none: "There's no free night in the next fortnight for {title of first other}." (pass titles in via an optional `IReadOnlyDictionary<Guid,string>? titles` parameter, defaulting to "that meal"). Others bring their followers too.
  4. Every relocated LEFTOVERS entry whose source is in `items` must satisfy `LeftoversRules.CheckSource` against the source's *new* date, else refused with "Leftovers have to stay 1 to 3 days after the meal they come from."
  5. `ClosedCandidates` = the CANDIDATE entries that are not moving, in any (date, slot) where a PLANNED mover lands.
- Handler `MoveMealEntry` (Parent): validates `date`/`slot` (INVALID_ARGUMENT as Create does), `reason` ≤ 200. Inside a transaction it loads `items`, calls `Plan`, and maps `MoveRefusedException` → FAILED_PRECONDITION. Then it applies the relocations, sets `ShoppingWeek = ShoppingWeeks.AfterMove(old, newDate, shopped(old))` on each mover (shopped = a `shopped_weeks` row exists), and sets `MovedFrom` and `Reason` on the main entry. It deletes `ClosedCandidates`, and for a moved CANDIDATE deletes its votes from voters who already have a vote on another candidate in the target slot. Freezer portions are untouched.
- `MiseApiClient.MoveMealEntryAsync(string id, string date, MealSlot slot, bool swap, string reason, CancellationToken ct = default) -> Task<MealEntry>`.

- [x] **Step 1: Proto** + `buf lint` and `buf breaking`.
- [x] **Step 2: Failing unit tests** (sample week from SCREENS-SPEC: today Mon 2026-12-21 unless stated; roast Sun 20 with leftovers Mon 21; bolognese Tue 22; soup (FREEZER) Wed 23; tacos and fritters CANDIDATEs Thu 24; Fri 25 empty; all dinner)
```csharp
[Fact] public void A_plain_move_relocates_only_the_entry();                 // bolognese → Fri 25: Moves == [(bolognese, Fri, Dinner)]
[Fact] public void Leftovers_follow_their_source_by_the_same_offset();      // roast → Thu 24: roast Thu, rolls Fri 25
[Fact] public void Swapping_with_your_own_leftovers_moves_them_along_not_back();
  // roast (Sun) → Mon with swap, today Sat 19: roast Mon, rolls Tue; rolls are not sent to Sunday
[Fact] public void Swap_returns_the_others_to_the_old_night_when_it_has_not_passed();
  // today Sat 19: bolognese Tue → Wed with swap: bolognese Wed, soup Tue
[Fact] public void Swap_from_a_past_night_sends_the_other_meals_to_the_next_free_night();
  // today Mon 21, roast Sun → Tue with swap: roast Tue 22, rolls Wed 23 (follower, +2), bolognese → Mon 21
  // (Sun has passed; Mon is free once the rolls move off it). Second case: add a PLANNED dinner on Mon 21
  // → bolognese → Thu 24 (Wed holds soup and rolls), and tacos + fritters land in ClosedCandidates.
[Fact] public void Swap_from_a_past_night_refuses_when_no_night_is_free();   // every dinner today..+13 planned → MoveRefusedException
[Fact] public void A_planned_meal_closes_the_vote_it_lands_on();             // bolognese → Thu: ClosedCandidates == [tacos, fritters]
[Fact] public void A_moved_option_closes_nothing();                          // tacos → Fri: ClosedCandidates empty
[Fact] public void Moving_leftovers_outside_the_window_is_refused();         // rolls → Fri 25 (5 days after Sun) → refused
[Fact] public void Skipped_or_unknown_entries_cannot_move();                 // status 3 → refused
```
- [x] **Step 3: Run to fail. Implement `MovePlanner`. Run: PASS.**
- [x] **Step 4: Handler and client.** Integration tests:
```csharp
// MealPlanMoveApiTests
[Fact] A_moved_meal_keeps_its_votes_and_records_where_it_was();     // candidate with 2 votes → other day: voterNames intact; movedFrom == old date
[Fact] Moving_an_option_keeps_one_vote_per_person_per_slot();       // parent votes A (Tue) and B (Wed); move A → Wed: parent votes on Wed == 1 (B)
[Fact] A_meal_moved_to_another_week_moves_to_that_weeks_list();     // not shopped: shoppingWeek → next Saturday; ingredient leaves week 1 list, joins week 2
[Fact] A_meal_moved_after_shopping_stays_on_the_bought_list();      // :shopped week 1, move to week 2 → shoppingWeek week 1; on week 1 list, not week 2
[Fact] Swap_moves_the_whole_slot();                                 // Tue: A and B planned; move C (Thu) → Tue swap → A and B on Thu, C on Tue
[Fact] Leftovers_move_with_their_meal();                            // source Sun + leftovers Mon; move source → Wed: leftovers Thu
[Fact] A_refused_move_changes_nothing();                            // leftovers → +5 days: 400; week unchanged
[Fact] Children_cannot_move_meals();                                // 403
[Fact] The_reason_is_recorded();                                    // reason "Didn't happen" → entry.reason
```
Run them with all of the plan integration tests: PASS.
- [x] **Step 5: Build, verdicts, commit**: `scripts/test.sh unit` and `scripts/test.sh integration`. `git commit -m "Move meals: one :move RPC for drag, swap and didn't happen"` (+ trailer).

**Notes (Task 4, as built):**
- Small correction: the handler loads `items` from (min(from, to, **today**) − 3) to (max(from, to, **today**) + 21), not just from/to, so a swap from a past night always sees the fortnight it searches. The `PlanItem` doc comment says so.
- The handler locks the moved entry (`FOR UPDATE`) like delete and skip. Skipped entries are not loaded, so a skipped meal is refused by the planner ("Only planned meals and options can be moved."); an unknown or malformed id is NOT_FOUND. A move to the same day and slot changes nothing (no `moved_from`, no reason) and returns the entry.
- `moved_from` and `reason` are set on the moved entry only; followers and swapped meals change date (and shopping week) but keep their own history.
- The next-free-night search counts the moved entry and its followers at their new places, but not the swapped meals' own leftovers (they move after the night is chosen). Swapped meals bring their leftovers along by their own offset (`MovePlannerTests.Swapped_meals_bring_their_leftovers_along`).
- Vote pruning on a moved option runs against the target slot's other options that are not themselves moving; the child's vote on the moved option comes along when they had none there (`Moving_an_option_keeps_one_vote_per_person_per_slot`).
- Extra tests beyond the plan: same-place no-op, leftovers keep their own slot, options can't swap, refusal message names the meal, swapped meals' leftovers follow, a planned meal moved onto a vote closes it (integration), bad date/slot/reason and unknown id.
- `buf lint` clean; `buf breaking` against a `git archive main` export clean; `dotnet build Mise.slnx` 0 warnings.
- `scripts/test.sh unit` (launch 4443549104182930231) and `scripts/test.sh integration` (launch 2986358391845167042), `meridian.git.sut-sha` a1d8475b…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 5: Takeaway places screens, the Panel overlay and panel.js

**Files:**
- Modify: `Web/Components/Ui/UiEnums.cs` (`OverlayKind.Panel`), `Ui/Overlay.razor` (`Panel` → dialog class `panel-dialog`, panel class `sheet panel`; new `[Parameter] string? Subtitle` rendered as `span.t-small.muted` under the h2), `wwwroot/css/mise.css` (panel: sheet below 64rem, drawer at 64rem and up; `dialog.panel-dialog[open]:not(:modal)` fixed at the bottom/right for the no-JS page form), `Web/Components/App.razor` (+ `js/panel.js`), `Web/AppNav.cs` (+ Takeaway places), `Web/MiseApiClient.cs`, `Web/WebEndpoints.cs`
- Create: `wwwroot/js/panel.js`, `Web/Components/Pages/Takeaway.razor` (`/takeaway`), `Pages/TakeawayEdit.razor` (`/takeaway/new`, `/takeaway/{Id}/edit`), `Web/Components/Plan/TakeawayPlaceForm.razor` (the panel body, shared by the page and the fragment)
- Test: `tests/Mise.UnitTests/Ui/UiOverlayComponentTests.cs` (+Panel), `AppNavTests.cs` (+Takeaway), `tests/Mise.EndToEndTests/TakeawayJourneyTests.cs`

**Interfaces:**
- Consumes: Task 1's `TakeawayService` routes.
- Produces:
  - `MiseApiClient`: `ListTakeawayPlacesAsync(CancellationToken) -> Task<IReadOnlyList<TakeawayPlace>>`, `CreateTakeawayPlaceAsync(TakeawayPlace, ct) -> Task<TakeawayPlace>`, `UpdateTakeawayPlaceAsync(TakeawayPlace, ct)`, `DeleteTakeawayPlaceAsync(string id, ct)` (NOT_FOUND swallowed, as the freezer does).
  - `panel.js` contract, which later tasks rely on:
    - A link with `data-panel` and `hx-get="<fragment url>" hx-target="#panel-host" hx-swap="innerHTML"` loads a fragment whose root is the `Overlay` `<dialog class="panel-dialog">` (not open). On `htmx:afterSwap` into `#panel-host`, panel.js calls `dialog.showModal()`.
    - On `htmx:afterSwap` into any other target marked `data-closes-panel` (e.g. `#plan`, `#places`), it closes and empties `#panel-host`.
    - `#panel-host` is an empty `<div id="panel-host"></div>` on any page that opens panels.
    - It also wires `InputStepper` (Task 6): clicks on `[data-step]` buttons inside `.stepper` change the sibling `input[type=number]` within its min/max.
  - Routes: `GET /takeaway` (everyone). `GET /takeaway/new` and `/takeaway/{id}/edit` (Parent; the list with the panel rendered `Open`). `GET /takeaway/_edit?id=` (Parent; fragment). `POST /takeaway/save` (Parent; hidden `id` empty = create; fields `name`, `menuUrl`, `note`; on error re-renders with field errors: the page with `?error=` for a plain post, and for htmx the form fragment with `HX-Retarget: #panel-host`). `POST /takeaway/{id}/delete` (Parent). Success → redirect `/takeaway`, or under htmx the `#places` list fragment (`data-closes-panel`).
  - `AppNav`: `Takeaway = new("Takeaway places", "/takeaway", IconName.Takeaway, ["/takeaway"])`, placed after Freezer in the sidebar (both roles) and in More (both roles). The More tab's `Covers` gains `/takeaway`.
- Markup (`m-takeaway`, `m-takeaway-edit`, `d-takeaway`): page `h1` "Takeaway places", intro "Pick one of these when you add a takeaway night to the plan." A `ul#places.list` of rows `li.row.takeaway-place`: `Magnet Kind=Takeaway Icon=Takeaway`; title (for parents a link to edit); sub `MealText.Ordered(count)` ("Ordered 6 times", "Ordered twice", "Ordered once", "Not ordered yet"), with ", no menu link" when there is none; "Usual order: …" as `t-small muted` when set. Trailing `IconButton Icon=Link Label="Open {name} menu"` with `href=menu_url target=_blank rel="noopener noreferrer"`, only when there is a link. Then the kind chip "Takeaway" + "This colour and bag mark takeaway nights on the plan.", and a parent `Button Lg Block` "Add place". Panel title "Add place" / "Edit place"; fields `#t-name` "Name", `#t-menu` "Menu link" (type url, hint "Must start with https://"), `#t-note` "Usual order" (textarea, hint "Shows on the plan when you choose this place."); "Save place" (primary, Lg, Block). In edit mode, a delete form with `Button Variant=Secondary` "Delete {name}" and the note "Nights already planned keep the name."

- [x] **Step 1: Failing tests**
```csharp
// UiOverlayComponentTests
[Fact] public async Task Panel_renders_a_sheet_that_becomes_a_drawer_with_a_subtitle();
  // dialog.panel-dialog#x, .sheet.panel inside, h2#x-title, span.t-small.muted == Subtitle, form[method=dialog] close button
// AppNavTests
[Fact] public void Takeaway_places_are_in_the_sidebar_and_more_for_everyone();
// TakeawayJourneyTests (e2e)
[Fact] A_parent_adds_edits_and_deletes_a_place_in_the_sheet();      // JS on, 390×844: Add place opens dialog[open].panel-dialog; save → row in #places with "Not ordered yet"; edit menu link → Open menu link has the href; delete → gone
[Fact] Places_can_be_managed_without_javascript();                  // JS off: /takeaway/new page, fill, Save place → /takeaway lists it; edit and delete by plain posts
[Fact] A_bad_menu_link_is_explained();                              // "javascript:alert(1)" → error text "Give a web link starting https:// or http://." and the name kept in the field
[Fact] Children_see_places_but_no_controls();                       // child-…: no "Add place", no edit links; GET /takeaway/new → denied page
```
- [x] **Step 2: Run to fail; implement** the Panel overlay, CSS, panel.js, client methods, endpoints, pages, form and nav.
- [x] **Step 3: Run** the unit filter and `dotnet test tests/Mise.EndToEndTests --filter "FullyQualifiedName~TakeawayJourneyTests|FullyQualifiedName~ShellJourneyTests"`: PASS. Then add `"/takeaway"` and `"/takeaway/new"` to `LayoutSweepTests.Pages` and run the sweep for them: PASS.
- [x] **Step 4: Build, verdicts, commit**: `scripts/test.sh unit` and `scripts/test.sh e2e`. `git commit -m "Takeaway places screens, the Panel overlay and panel.js"` (+ trailer).

**Notes (Task 5, as built):**
- `MealText` is created here with only `Ordered` (and `MealTextTests.Ordered_counts`), because the places list needs it; Task 6 adds the rest.
- `#places` is a `div.places[data-closes-panel]` wrapping `ul.list` (not `ul#places.list`), so the empty state ("No takeaway places yet") swaps in too after the last delete. The list is `Plan/TakeawayPlaceList.razor`; the page body shared by `/takeaway` and the edit pages is `Plan/TakeawayPlaces.razor` (two files beyond the plan).
- The page form of the panel (`/takeaway/new`, `/takeaway/{id}/edit`) renders it `Open` *inside* `#panel-host`, so a refused htmx save (`HX-Retarget: #panel-host`, plus `HX-Reswap: innerHTML`) replaces it rather than leaving two dialogs. With JS on, `panel.js` turns that open page panel into a modal one on load. Closing a panel loaded into `#panel-host` removes it.
- A refused plain post redirects back to the page with the typed values and errors in the query (`name`, `menuUrl`, `note`, `nameError`, `menuUrlError`, `noteError`, `error`); a missing place redirects to `/takeaway?error=`.
- Menu links render only when `TakeawayRules.IsWebLink` passes, whatever is stored (unit-tested with `javascript:alert(1)`).
- Delete uses `ButtonVariant.DangerSecondary` (the render's red outline, `css-gaps-from-review.md`) rather than plain Secondary.
- Desktop keeps the one markup: at 64rem the list becomes a grid of cards and "Add place" sits under it. The render's dashed "Add a place" card and toolbar button are not reproduced.
- `A_bad_menu_link_is_explained` is a Theory (JS on and off); it flips `#t-menu` to `type=text` so the browser's own url check does not stop the post. The child test checks the hidden controls and the denied page; the endpoints carry `RequireAuthorization(MisePolicies.Parent)` (a raw child POST is also stopped by antiforgery, so e2e cannot isolate the policy).
- The More page gives Takeaway places the takeaway magnet and the line "Places we order from".
- `panel.js` already carries the stepper handler from the contract (Task 6 only needs the markup).
- Added component tests beyond the plan: `tests/Mise.UnitTests/Ui/TakeawayComponentTests.cs` (list, safe menu links, child view, empty state, new and edit forms).
- `dotnet build Mise.slnx`: 0 warnings, 0 errors; no proto change, so `buf lint` was not affected. `scripts/test.sh unit` (launch 2557678654793146331) and `scripts/test.sh e2e` (launch 1013839687628260509), `meridian.git.sut-sha` 2d1c246e…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 6: The add-meal panel (Cook / Freezer / Leftovers / Takeaway)

**Files:**
- Create: `Web/Components/Ui/InputStepper.razor`, `Web/Components/Plan/KindPicker.razor`, `Plan/AddMealPanel.razor`, `Web/Components/Pages/PlanAdd.razor` (`/plan/{Week}/add`), `Web/MealText.cs`
- Modify: `Web/WebEndpoints.cs` (`GET /plan/{week}/_add`; `POST /plan/{week}/entries` extended), `Web/PlanView.cs` (choices for the panel), `wwwroot/css/mise.css` (selectable rows via radio inputs, kind picker as links)
- Test: `tests/Mise.UnitTests/Web/MealTextTests.cs`, `Ui/UiControlComponentTests.cs` (+InputStepper), `tests/Mise.EndToEndTests/PlanUi.cs`, `AddMealJourneyTests.cs`

**Interfaces:**
- Consumes: the Task 1–3 API, `panel.js` (Task 5), `ListTakeawayPlacesAsync`.
- Produces:
  - `public static class MealText` (pure; en-AU):
    `KindTone Tone(MealKind k)`, `IconName Icon(MealKind k)`, `string Word(MealKind k)` ("Recipe"/"Freezer"/"Leftovers"/"Takeaway"), `string Ordered(int n)`, `string DayName(DateOnly d)` ("Monday"), `string DayAndDate(DateOnly d)` ("Friday 25"), `string LongDate(DateOnly d)` ("Friday 25 December"), and
    `string Detail(MealEntry e)`: RECIPE → `"Recipe · serves {s}"` + (Σ`leftovers` > 0 ? `" + {n} for {DayName(first leftovers date)}"` : "") + (extra > 0 ? `", {x} extra to freeze"` : ""); LEFTOVERS → `"Leftovers from {DayName(leftovers_source_date)}"` (just "Leftovers" when the date is empty); FREEZER → `"Freezer · frozen {d MMMM}"` from `frozen_on` (just "Freezer" when empty); TAKEAWAY → `"Takeaway"` + (note != "" ? `" · " + note` : "").
    `string PlanButton(MealKind kind, string? choiceTitle, DateOnly? date)`: `"Plan {choiceTitle} for {DayName}"` when both are known, else `"Plan it"`.
  - `InputStepper` parameters: `Id`, `Name`, `Label`, `Value`, `Min = 0`, `Max = 100`, `Hint?`, `DecreaseLabel`, `IncreaseLabel`. Markup: `div.field` > label row (`span.field__label`, `span.field__hint`) + `div.stepper` > `button.btn-icon[type=button][data-step=-1][aria-label]`, `input.stepper__value[type=number][name][min][max]`, `button…[data-step=1]`. Without JS the buttons do nothing and the input stays editable.
  - Route `GET /plan/{week}/add?date=&slot=&kind=recipe|freezer|leftovers|takeaway&q=&pick=` (Parent): the plan (Task 7's `PlanBody` once it exists; in this task the current `Plan` content) plus the Panel `Open`. `GET /plan/{week}/_add?…` returns the Panel only (`Open=false`). `date` missing → the panel shows a "Which day?" `NightPicker` (7 radios for the week) and a slot `Segmented` (Breakfast/Lunch/Dinner, default Dinner). `pick` pre-selects an item (`r:{id}`, `f:{id}`, `l:{entryId}`, `t:{placeId}`), as the shelf "+" uses (Task 9).
  - `POST /plan/{week}/entries` form fields: `date`, `slot`, `kind`, `pick` (one of the prefixed ids above), `servings`, `extraToFreeze`, `note`, `mode=plan|vote`. The legacy `meal` field (`r:`/`f:`) is still accepted, because `Cook.razor`'s "Plan for tonight" posts it. It maps to `MealEntry { Kind, RecipeId | FreezerBatchId | LeftoversOfEntryId | TakeawayPlaceId, Note, … }`. Without htmx it redirects to `/plan/{week}`; under htmx it keeps the current `DayActionAsync` behaviour until Task 7 replaces it.
- Panel markup (`m-add-cook`, `m-add-leftovers`, `m-add-takeaway`, `d-add`): title `"{Day} {slot}"` ("Friday dinner"), subtitle `LongDate`. `KindPicker` is `nav.kind-picker[aria-label="What kind of meal"]` with four links (`aria-current="true"` on the chosen one), each with `Magnet` + label. Each link's `href` is the page URL with `kind=`, plus `hx-get` to `_add` with `hx-target="closest .panel-body" hx-select=".panel-body" hx-swap="outerHTML"`. The body is one `<form method="post" action="/plan/{week}/entries" hx-post=… hx-target="#plan" data-closes-panel>`; until Task 7 there is no `#plan`, so leave out `hx-post` in this task and set it in Task 7. Choices are `label.row` rows holding `input[type=radio][name=pick]` (`.row--selected` through `:has(:checked)` in CSS) with `Magnet Sm` + title + sub:
  - Cook: search `input[name=q]` (`hx-get` `_add` with `hx-trigger="input changed delay:300ms"`, `hx-select=".add-choices"`; without JS a "Search" submit button with `formmethod=get` `formaction=/plan/{week}/add`). Recipe rows: sub "Serves {n}". Then `InputStepper` "Servings" (`servings`, empty = the recipe's own; hint "Leave as is for the recipe's servings"; the value starts empty) and "Extra to freeze" (`extraToFreeze`, hint "Cook more and freeze it").
  - Freezer: batches oldest first, sub `"{n} portions left · {Frozen}"`, plus a "4 months old" `Chip Warn` when stale; `InputStepper` "Portions" (`servings`, empty = up to 4).
  - Leftovers: `h2` "Leftovers from", PLANNED RECIPE entries from the 3 days before `date` (this week and the previous week's last 3 days), sub `"{DayAndDate} · {n} days earlier, within the fridge window"`. Then `h3.section-title` "Can't use these" with disabled rows for recipe meals 4–6 days earlier (sub "… past the fridge window") and LEFTOVERS entries ("… already leftovers"). `InputStepper` "Servings" (default 4). Then `Alert Info` `"{source day} will cook {n} more so there's enough."` (rendered for the pre-selected source; static text without JS). With no `date`, "Choose a day first."
  - Takeaway: `h2` "Our places" with rows (sub `Ordered`), each radio carrying `data-note` with the usual order. A parent link "New place" to `/takeaway/new`. `TextField` "Note (optional)" `#t-note name=note`, pre-filled with the picked place's usual order (`pick` given) or empty. When no places exist: `EmptyState` "No takeaway places yet" + "Add a place" link.
  - Submit row: primary `Button Lg Block name=mode value=plan` with `MealText.PlanButton`, and secondary `Button Lg Block name=mode value=vote` "Add as an option to vote on".

- [x] **Step 1: Failing unit tests**
```csharp
// MealTextTests
[Fact] Recipe_detail_counts_leftovers_and_extra(); // serves 6 + leftovers[{2026-12-21,4}] → "Recipe · serves 6 + 4 for Monday"; serves 5 extra 4 → "Recipe · serves 5, 4 extra to freeze"
[Fact] Leftovers_freezer_and_takeaway_details();   // "Leftovers from Sunday"; "Freezer · frozen 3 October"; "Takeaway · Two large, one garlic bread"; "Takeaway"
[Theory] [InlineData(0,"Not ordered yet")] [InlineData(1,"Ordered once")] [InlineData(2,"Ordered twice")] [InlineData(6,"Ordered 6 times")] Ordered_counts(int n, string text);
[Fact] Every_kind_has_a_word_icon_and_tone();
// UiControlComponentTests
[Fact] InputStepper_is_a_labelled_number_input_with_step_buttons(); // input[type=number][name=servings][min=1][max=100]; two button[type=button][data-step] with aria-labels; label[for=id]
```
- [x] **Step 2: Implement** `MealText`, `InputStepper`, `KindPicker`, `AddMealPanel`, `PlanAdd`, the endpoints and the CSS. Add the step-button handler to `panel.js` as the Task 5 contract describes.
- [x] **Step 3: E2E helpers and journeys** (`PlanUi` is static, with `fixture.BaseUrl` passed in):
```csharp
public static class PlanUi
{
    public static string Today();                                         // Brisbane date, yyyy-MM-dd (move TodayInBrisbane here)
    public static Task PlanAsync(IPage page, string baseUrl, string date, string kind, string title, int slot = 3, string? servings = null, string mode = "plan");
      // goto /plan/{week}/add?date&slot&kind (&q=title for recipes), check the row whose text has title, fill servings, click the primary or secondary submit
}
// AddMealJourneyTests (390×844)
[Fact] A_parent_plans_takeaway_from_a_saved_place_in_the_sheet();       // JS on: create place with usual order; open /plan/{week}/add?date=Fri&kind=takeaway; pick → note prefilled; Plan → week shows the entry (until Task 7: the day card lists the title, "Takeaway")
[Fact] Takeaway_can_be_planned_without_javascript();                    // JS off: same via kind links and a plain post
[Fact] Leftovers_raise_the_source_servings_on_the_shopping_list();     // recipe "600 g beef{tag}" serves 6 → plan Sunday; add leftovers Monday (servings 4) → /shopping/{week}: beef 1000 g
[Fact] The_kids_vote_between_two_takeaway_places();                    // parent adds two places as options (mode=vote) for Friday; child-… votes for one; parent sees "1 vote" on it
[Fact] Switching_kind_keeps_the_day_and_slot();                         // JS on: Cook → Takeaway via the picker: the panel still says "Friday dinner", dialog stays open
```
- [x] **Step 4: Run** the unit filter and `dotnet test tests/Mise.EndToEndTests --filter "FullyQualifiedName~AddMealJourneyTests|FullyQualifiedName~PlanJourneyTests|FullyQualifiedName~KitchenJourneyTests"`: PASS (the old plan page still works). Add `"/plan/{week}/add?date={today}&slot=3"` to `LayoutSweepTests.Pages` (substituting `{week}` and `{today}` as it already does `{id}`): PASS.
- [x] **Step 5: Build, verdicts, commit**: `scripts/test.sh unit` and `scripts/test.sh e2e`. `git commit -m "Add-meal panel: cook, freezer, leftovers and takeaway"` (+ trailer).

**Notes (Task 6, as built):**
- The pure part lives in `PlanView.cs` as `AddMealChoices` (kind from `kind=`/`pick`, `Apply(pick, entry)`, rows for each kind, the leftovers fridge window and "Can't use these") and `AddMealModel` (title, URLs, `LoadAsync`), unit-tested in `Web/AddMealChoicesTests.cs`; the panel markup in `Ui/AddMealPanelTests.cs`. Both are beyond the plan's test list.
- The plan page body moved to `Plan/WeekPlan.razor` so `/plan` and `/plan/{week}/add` share it (Task 7 replaces it with `PlanBody`). `/plan` now has `#panel-host`.
- Choice rows are `label.row` around an `sr-only` radio (`:has(input:checked)` draws the selected outline). The recipe search is its own `form#add-search` (GET), joined by `form="add-search"`, so no antiforgery token lands in a URL; its htmx target is `#meal-choices` (an id starting `#add…` trips the raw-colour check). Leftovers rows default to the latest usable source. `panel.js` also updates the "Plan …" button, the takeaway note, the servings placeholder (the recipe's own) and the leftovers line when a row is chosen.
- The panel form posts `kind`; that is how `/plan/{week}/entries` tells a panel post from the legacy `meal` post. A refused panel post (nothing chosen: "Choose what to plan first.", or an API refusal) redirects back to the panel with the typed values and `error`. Under htmx the old `DayActionAsync` path is unchanged.
- `DayCard` (until Task 7) uses `MealText` for the kind magnet and shows `MealText.Detail` for non-recipe kinds, so a takeaway night reads "Takeaway · Two large, one garlic bread".
- Fixed a Task 5 bug: opening a page-rendered panel (`/takeaway/new` with JS on) closed it to reopen it as modal, and the queued `close` event then removed it. `panel.js` now marks the reopen.
- `Leftovers_raise_the_source_servings_on_the_shopping_list` expects "1 kg", not "1000 g": the quantity formatter converts. Added `Nothing_chosen_is_explained_without_javascript`.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors; no proto change. `scripts/test.sh unit` (launch 4368376060296020549) and `scripts/test.sh e2e` (launch 4601803433277627760), `meridian.git.sut-sha` a56bf2df…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 7: Phone plan view: Tonight, tiles, votes, the morning prompt and the day sheet

**Files:**
- Create: `Web/PlanModel.cs`, `Web/Components/Plan/PlanBody.razor`, `TonightCard.razor`, `MorningPrompt.razor`, `MealTile.razor`, `VoteTile.razor`, `DayPanel.razor`, `Web/Components/Pages/PlanDay.razor` (`/plan/{Week}/day/{Date}`)
- Modify: `Pages/Plan.razor` (PlanBody + `#panel-host`), `Pages/PlanAdd.razor` (PlanBody behind the panel; form gets `hx-post`, `hx-target="#plan"`), `Web/WebEndpoints.cs` (`DayActionAsync` → `PlanActionAsync`; `GET /plan/{week}/_day/{date}`; `POST /plan/entries/{id}/had`), `wwwroot/css/mise.css`
- Delete: `Web/Components/Partials/DayCard.razor` (and its `DayModel` uses in `PlanView.cs`)
- Modify tests: `tests/Mise.EndToEndTests/PlanJourneyTests.cs` (rewritten onto the new markup), `ShellJourneyTests.cs:92-117`, `KitchenJourneyTests.cs:44-56`, `LayoutSweepTests.cs:79-110` (plan and remove through `PlanUi`)
- Test: `tests/Mise.UnitTests/Web/PlanModelTests.cs`, `Ui/PlanComponentTests.cs`

**Interfaces:**
- Consumes: `MealText`, `PlanUi.PlanAsync`, and the API from Tasks 1–4.
- Produces:
  ```csharp
  public sealed record DayPlan(DateOnly Date, IReadOnlyList<MealEntry> Entries)   // non-skipped and skipped, ordered slot, status, create time
  {
      IReadOnlyList<MealEntry> Planned(MealSlot slot);   IReadOnlyList<MealEntry> Options(MealSlot slot);
      IReadOnlyList<MealEntry> Skipped(MealSlot slot);   string Id => "d-" + yyyy-MM-dd;
  }
  public sealed record PlanModel(string WeekStart, DateOnly Today, bool IsParent, IReadOnlyList<DayPlan> Days,
      DayPlan? Tonight, MealEntry? AskAbout, IReadOnlyList<FreezerBatch> UseSoonFreezer, DateTimeOffset? ShoppedTime, string? Error)
  {
      bool ContainsToday;  IReadOnlyList<DayPlan> RestOfWeek;   // days after today when ContainsToday, else all 7
      string WeekTitle;    // "19 – 25 December" / "26 December – 1 January"
      string? WeekLabel;   // "This week" | "Next week" | "Last week" | null
      bool IsEmpty;        // no non-skipped entries in the week
  }
  public static class PlanView
  {
      public static PlanModel Build(Week week, Week? previousWeek, DateOnly today, bool isParent, IReadOnlyList<FreezerBatch> freezer, string? error);
      // AskAbout: parents only; the first PLANNED dinner on today−1 (from previousWeek when today is Saturday) with cooked == false
      // UseSoonFreezer: batches with stale == true
  }
  public static class PlanLoader { public static Task<PlanModel> LoadAsync(MiseApiClient api, string weekText, DateOnly today, bool isParent, string? error, CancellationToken ct); }
  ```
  - `PlanActionAsync(HttpContext http, MiseApiClient api, string? dateText, Func<Task> action, CancellationToken ct)` replaces `DayActionAsync` for every plan action: create, delete, choose, cook, vote, and later move, skip and leftovers. A plain post redirects to `/plan/{week}{?error}`. Under htmx it returns `RazorComponentResult<PlanBody>(new { Model })` with the error carried in the model.
  - `POST /plan/entries/{id}/had` (Parent): calls `:cook`, for the morning prompt's "Yes, we did". The existing `/cook` route stays for the day sheet's "Cooked" button.
- Markup, phone (`m-plan`, `m-plan-morning`, `m-plan-child`, `m-plan-empty`, `m-day`). `PlanBody` = `div#plan[data-closes-panel]`:
  1. `MorningPrompt` (when `AskAbout` is set): `section.card.card--plain`, `Magnet Lg` by kind, label "Last night · {DayAndDate}", h2 "Did you have {title}?". When it has planned leftovers: "{DayName}'s {leftovers title} are made from it." Then a form posting `/plan/entries/{id}/had` with `Button Primary` "Yes, we did", and `Button Secondary` "Didn't happen" linking to `/plan/entries/{id}/didnt-happen` (built in Task 8; until then the link 404s, so render it only once Task 8 lands. **Task 7 renders only "Yes, we did".**)
  2. `TonightCard` (when `ContainsToday`): `section.tonight` with label "Tonight · {DayAndDate}". No planned dinner: h1 "Nothing planned for tonight" and, for parents, `Button` "Add dinner" (`data-panel` link to the add panel). Otherwise h1 = the first planned dinner's title, with further planned dinners as `p.t-h3` lines (stack). Then `Chip Kind` (word) + note or detail as `t-small muted`, and up to two actions: TAKEAWAY with `menu_url` → `Button Primary` "Open menu" (external, `rel="noopener noreferrer"`); RECIPE → "Start prepping" (`/recipes/{id}/prep`) when `PlanLoader` found a roast guide on the recipe (one `GetRecipeAsync` for tonight's first recipe only), else "Recipe" (`/recipes/{id}`). For parents, `Button Secondary` "Change" opens the day panel for today. A dinner vote tonight shows its `VoteTile` instead when there is no planned dinner.
  3. Week header: `h2.t-h2` "Rest of the week" when `ContainsToday`, else `h1.t-h1` = `WeekTitle` with `WeekLabel` beneath, so there is exactly one h1. Previous/next `IconButton` links `/plan/{±7}`, and a "This week" `Button Sm Ghost` when not on this week.
  4. `IsEmpty` and not this week: `EmptyState` (`section.empty.card`) "Nothing planned yet" / "Start with Saturday." / parent `Button Lg Block` "Plan Saturday" (add panel for Saturday dinner). Otherwise `div.list.week-tiles` with one element per `RestOfWeek` day:
     - A day with planned dinner(s): `a.tile.k-{kind}[href=/plan/{week}/day/{date}][data-panel][hx-get=_day…]` holding `DayBlock` + `span.tile__body` (one `span.tile__title` per planned dinner, `span.tile__sub` = `MealText.Detail(first)`, then `span.t-small.muted` lines "Breakfast: {title}" / "Lunch: {title}" when planned, and "Skipped: {title}" for skipped entries) + `Icon` of the kind (`tile__icon`).
     - A day with dinner options: `VoteTile`, i.e. `div.tile.tile--vote[role=group]` with `DayBlock State=Vote`. Title "Vote for dinner" (a child who has voted: "Your vote: {title}"), sub "{n} votes so far" ("No votes yet" / "1 vote so far"). For parents, a `Button Sm Ghost` "Pick" (`aria-label="Pick {DayName}'s dinner"`) linking to the day panel. Then `div.vote-options` with one form per option posting `/plan/entries/{id}/vote` (hx-target `#plan`) whose submit is `button.vote-btn[aria-pressed]` (`vote-btn--mine` when `voted_by_me`) showing the title and `<small>` voter names, with "(your vote)" appended to the caller's own name. For a child, the hint "Tap the other one to change your vote, or tap yours again to take it back." A day with both planned dinners and options shows both.
     - An empty day: `a.tile` (parents: the add panel link, with a `btn-icon--primary btn-icon--sm` plus, `aria-hidden`) with `DayBlock State=Empty`, title "Nothing yet", sub "Tap to add dinner" (children: plain `div.tile`, sub "Nothing planned").
  5. `UseSoonFreezer` non-empty and `IsEmpty`: `Alert Warn` "Use soon: {name} in the freezer is {Age} ({n} portions)."
  - `DayPanel` (Panel, title `DayAndDate`, subtitle "{Month} · {n} meals planned"): `section.list` per slot (`h2.section-title` Breakfast/Lunch/Dinner). Each planned entry is a `div.card.card--plain.entry.planned` with `Magnet Lg`, `h3.t-h3` title (a recipe links to `/recipes/{id}`), `Chip Kind` word, `div.meta` (detail, "Roast guide: …" when there is one, note), and "Had it" `Chip Success` when cooked. Parent actions: for RECIPE not cooked, a form `/plan/entries/{id}/cook` with "Cooked" (or "Cooked & froze" when there is extra); a form `/plan/entries/{id}/delete` with `Button Ghost` "Remove". Options are `div.row.entry.candidate` with a vote form and, for parents, "Pick" (`/choose`) and "Remove". Skipped entries are `p.t-small.muted` "Skipped: {title}{ · reason}". Each slot ends with a parent `Button Ghost Block` "Add {slot}" (add panel link with that date and slot). When a planned recipe has leftovers: `Alert Info` "{DayName}'s leftovers come from this meal: {title} for {n}." All forms use `hx-target="#plan"`.
  - The `.entry.planned` / `.entry.candidate` hook classes survive on the day panel, and `.tile` / `.tonight` are the new hooks.

- [x] **Step 1: Failing unit tests**
```csharp
// PlanModelTests (sample week; today Sat 2026-12-19 unless stated)
[Fact] Tonight_is_todays_planned_dinner_and_the_rest_are_later_days();     // Tonight.Planned(Dinner)[0].RecipeTitle == "Rosso's Pizza"; RestOfWeek dates == 20..25
[Fact] Other_weeks_show_all_seven_days_with_a_title();                     // week 26 Dec: ContainsToday false, WeekTitle "26 December – 1 January", WeekLabel "Next week"
[Fact] The_morning_after_asks_parents_about_last_nights_dinner();         // today Mon 21: AskAbout == Sunday roast; isParent false → null; cooked → null; today Sat → found in previousWeek
[Fact] Skipped_meals_are_kept_but_not_planned();                          // Planned(Dinner) excludes status 3; Skipped(Dinner) has it; IsEmpty when only skipped
// PlanComponentTests (UiRenderer)
[Fact] Tonight_card_for_takeaway_offers_the_menu();       // .tonight h1 "Rosso's Pizza", .chip.k-takeaway "Takeaway", a[href=menu][rel~=noopener] "Open menu"
[Fact] Tonight_card_without_dinner_offers_to_add_one();   // h1 "Nothing planned for tonight", "Add dinner" for parents only
[Fact] Tile_shows_kind_colour_icon_word_and_detail();      // a.tile.k-recipe .tile__sub "Recipe · serves 6 + 4 for Monday"
[Fact] Vote_tile_marks_my_vote_and_names_voters();         // .vote-btn--mine[aria-pressed=true] contains "Mum (your vote)"; parent sees Pick; child sees "Your vote: …"
[Fact] Several_planned_dinners_stack_on_one_tile();        // two .tile__title in one tile
[Fact] Plan_has_exactly_one_h1();                          // this week with Tonight; other week
```
- [x] **Step 2: Run to fail; implement** `PlanModel` and `PlanView.Build`, `PlanLoader`, the components, pages, `PlanActionAsync`, the `_day` fragment, `/had` and the CSS. Delete `DayCard`.
- [x] **Step 3: Migrate the e2e tests.** Add `PlanUi.RemoveAsync(IPage page, string baseUrl, string date, string title)` (goto `/plan/{week}/day/{date}`, click "Remove" in the `.entry` containing the title, then expect it gone) and `PlanUi.Tile(IPage page, string date)` (`.tile` whose `DayBlock` is that date: give tiles `data-date`). Rewrite `PlanJourneyTests` at 390×844, keeping its five behaviours: combined shopping list, kids vote then a parent picks, planning without JS, the double batch to the freezer and back, and freezer stock without JS. Add:
```csharp
[Fact] Tonight_shows_todays_dinner_and_the_morning_after_asks_about_it();
  // plan recipe for PlanUi.Today() dinner (finally: remove): .tonight h1 has the title; (no clock control, so the morning prompt is covered by unit tests)
[Fact] The_day_sheet_opens_over_the_plan_and_actions_update_the_week(); // JS on: tap tile → dialog[open] with the day; Remove → dialog closes, tile shows "Nothing yet"
[Fact] The_day_page_works_without_javascript();                         // JS off: /plan/{week}/day/{date}; Cooked → redirect; "Had it" shown
```
Update `ShellJourneyTests`, `KitchenJourneyTests` and `LayoutSweepTests.SweepRecipe` to plan through `PlanUi.PlanAsync` and remove through `PlanUi.RemoveAsync`; assertions on `.entry.planned` on `/plan` become `.tonight` or `PlanUi.Tile`. Add `"/plan/{week}/day/{today}"` to the sweep pages.
- [x] **Step 4: Run** the unit filter and `dotnet test tests/Mise.EndToEndTests`: all PASS (diagnostic).
- [x] **Step 5: Build, verdicts, commit**: `scripts/test.sh unit` and `scripts/test.sh e2e`. `git commit -m "Phone plan: Tonight card, day tiles, votes, morning prompt and day sheet"` (+ trailer).

**Notes (Task 7, as built):**
- `PlanModel`, `DayPlan`, `DayPanelModel`, `PlanLinks` (add/day links, voter names, "n votes so far") and `PlanLoader` live in `Web/PlanModel.cs`; `PlanView.Build` is in `PlanView.cs`. Beyond the interface: `PlanModel.MyName` (marks "(your vote)"; the votes carry the name, so the signed-in name is matched) and `TonightHasRoastGuide` are init properties set by `PlanLoader`, which takes an optional `myName`.
- `AskAbout` is only computed when the viewed week holds today (the prompt sits above Tonight). It renders "Yes, we did" only, as planned; Task 8 adds "Didn't happen".
- Tonight with only dinner options (no planned dinner): the card keeps the page's h1 as "Vote for tonight's dinner" and holds the vote buttons (and "Pick" for parents), rather than swapping in a bare `VoteTile`, so the page still has exactly one h1. Copy is mine.
- An empty week that isn't this week shows only the empty state (no tiles), as `m-plan-empty`; the e2e tests that empty a far-future week expect "Nothing planned yet".
- A day with no dinner but a breakfast, lunch or skipped meal shows "Nothing yet" with those lines, and links (parents) to the day sheet rather than the add sheet.
- New shared pieces: `Plan/PlanForm.razor` (every plan action form: antiforgery, hidden `date`, `hx-post`, `hx-target="#plan"`, `hx-swap="outerHTML"`), `Plan/VoteOptions.razor` (the vote buttons, used by the vote tile and Tonight), and `Plan/PlanPage.razor` (loads and renders `PlanBody` for `/plan`, `/plan/{week}/add` and `/plan/{week}/day/{date}`). `WeekPlan.razor` (Task 6's stand-in) is deleted with `DayCard`.
- Every htmx plan action answers with `PlanBody` and `HX-Replace-Url: /plan/{week}`, so after an action from a panel page the address is the week. A refused add from the open panel under htmx re-renders the panel with the reason (`HX-Retarget: #panel-host`), as the takeaway form does, instead of closing it.
- The day sheet's option rows use "Vote" / "Your vote" buttons (`aria-pressed`, labelled "Vote for …" / "Take back your vote for …"); the week list uses the big `vote-btn`s.
- Plain posts now redirect to `/plan/{week}` without a `#d-…` anchor (tiles carry `data-date`, not ids).
- Added component tests beyond the plan: the recipe Tonight actions, breakfast/lunch/skipped lines, the empty week with "Use soon", the morning prompt, and the day sheet (actions, options, skipped, "Had it"). `PlanSamples.cs` holds the sample week.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors; no proto change. `scripts/test.sh unit` (launch 1288735931528374676) and `scripts/test.sh e2e` (launch 1302776762997015781), `meridian.git.sut-sha` 8b29c176…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 8: Didn't happen, Move to…, Skip and Done shopping (UI)

**Files:**
- Create: `Web/Components/Plan/NightPicker.razor`, `Plan/DidntHappenPanel.razor`, `Plan/MoveToPanel.razor`, `Web/Components/Pages/PlanDidntHappen.razor` (`/plan/entries/{Id}/didnt-happen`), `Pages/PlanMoveTo.razor` (`/plan/entries/{Id}/move-to`)
- Modify: `Web/WebEndpoints.cs` (fragments `_didnt-happen`, `_move-to`; posts `/move`, `/skip`, `/leftovers`; `/shopping/{week}/shopped`), `Plan/MorningPrompt.razor` (+ "Didn't happen"), `Plan/DayPanel.razor` (+ "Move" and "Didn't happen" for planned entries), `Pages/Shopping.razor` / `Partials/ShoppingListView.razor` (Done shopping), `wwwroot/css/mise.css`. The panels find the entry in its week (`?week=`), so no GetMealEntry RPC is added.
- Create: `Web/MoveText.cs` (pure consequence lines)
- Test: `tests/Mise.UnitTests/Web/MoveTextTests.cs`, `tests/Mise.EndToEndTests/DidntHappenJourneyTests.cs`

**Interfaces:**
- Consumes: `MoveMealEntryAsync`, `SkipMealEntryAsync`, `SetShoppingListShoppedAsync`, `CookMealEntryAsync`, `CreateMealEntryAsync`, `PlanActionAsync`, `PlanModel`.
- Produces:
  - `NightPicker` parameters: `Name`, `IReadOnlyList<NightOption> Nights`, `DateOnly? Selected`, `HxGet?`. `public sealed record NightOption(DateOnly Date, string State)` with State `"Tonight" | "Swap" | "Vote" | "Free"`. It renders `fieldset.night-picker` > `legend.field__label` "Which night?" + `label` tiles holding `input[type=radio][name][value=yyyy-MM-dd]`, `span.t-small.muted` day, `b` date and `span` state (`aria-label="{ddd d}, {state}"`).
  - `public static class MoveText` (pure):
    - `IReadOnlyList<NightOption> Nights(DayPlan[] days, DateOnly from, DateOnly today, MealSlot slot)`: from max(today, from + 1) for 7 nights. The state is "Tonight" for today, else "Swap" when the night has a planned meal in the slot, "Vote" when it has only options, "Free" otherwise.
    - `string Title(MealEntry e)` → `"{DayName}'s {short} didn't happen"`, where short is the title's last word lower-cased for recipes ("roast"), the place name for takeaway, and the title otherwise.
    - `string MoveButton(MealEntry e, DateOnly to, MealEntry? swapWith)` → `"Move {short} to {DayAndDate}"` or `"Swap {short} and {short of other}"`.
    - `IReadOnlyList<(AlertTone Tone, string Text)> Consequences(MealEntry e, DateOnly to, MealEntry? swapWith, IReadOnlyList<MealEntry> leftovers, bool weekShopped, DateOnly today)`. Lines, in order: for each planned leftovers `(Info, "{DayName}'s {title} depend on this meal. They'll move to {DayAndDate} too.")`; when `to − e.date > 3` days `(Warn, "That's {n} days later. It was bought for {DayName}: check the use-by dates, or freeze it today.")`; when weekShopped `(Info, "Already on this week's shopping. It won't be bought again.")`, else when `to` is in another week `(Info, "It moves to that week's shopping list.")`; when `to` has options `(Info, "{DayName}'s vote closes.")`.
  - Routes (all Parent):
    - `GET /plan/entries/{id}/didnt-happen?what=move|leftovers|skip&to=&week=` (page) and `/plan/entries/_didnt-happen?id=…` (fragment).
    - `POST /plan/entries/{id}/move` (form `date`, `slot`, `swap` bool, `reason`, `week`) → `MoveMealEntryAsync`.
    - `POST /plan/entries/{id}/skip` (`reason`, `week`).
    - `POST /plan/entries/{id}/leftovers` (`date`, `servings`, `week`) → `CookMealEntryAsync` if not cooked (an already-cooked refusal is ignored), then `CreateMealEntryAsync(new MealEntry { Kind = Leftovers, LeftoversOfEntryId = id, Date = date, Slot = Dinner, Servings = servings })`.
    - `GET /plan/entries/{id}/move-to?week=&date=&slot=` (page) and its `_move-to` fragment.
    - `POST /shopping/{week}/shopped` (`shopped` bool) → redirect `/shopping/{week}`, or under htmx the `ShoppingListView` fragment.
    All plan posts go through `PlanActionAsync` (`week` is the `date` it uses).
- Markup (`m-didnt-happen`, `m-didnt-happen-swap`, `d-didnt-happen`): Panel title `MoveText.Title`, subtitle "{title} · {DayAndDate} {slot}". One GET form (`hx-get` the fragment on `change`, `hx-select=".panel-body"`) holds the `what` radiogroup as `label.row` rows: "Move to another night" / "We'll still have it this week"; "Turn into leftovers" / "It was cooked but not eaten" (RECIPE only); "Skip it" / "Kept in history as skipped". For move and leftovers the `NightPicker` follows, plus a no-JS `Button Secondary` "Show what changes" (the GET submit). When `to` is a Swap night: `section.card.card--outline` h2 "Swap with {title}?", two lines "**{short}** moves to {DayAndDate}" and "**{other}** moves to {DayAndDate of old night, or "the next night with no dinner" when it has passed}". The consequence alerts follow. Then the POST form (hidden `date`, `slot`, `reason="Didn't happen"`, `swap` = (state == "Swap"), `week`) with a primary `Button Lg Block` (`MoveButton`, "Plan leftovers for {DayAndDate}" or "Skip {title}") and a `Button Ghost Lg Block` "Cancel" (`form method=dialog`, or a link to `/plan/{week}` on the page form).
  - `MoveToPanel` (desktop "Move to…" fallback, also linked as "Move" from the day panel): title "Move {title}", a day `NightPicker` covering the whole week of `week` (state from that week), a slot `Segmented` (`slot`), and a "Swap with what's there" `Switch` (`swap`). Submit "Move it". No reason.
  - Shopping (parents): when not shopped, `Button Secondary Block` "Done shopping" in a form posting `shopped=true`, with hint "Meals moved to another week after this stay on this list." When shopped, `Alert Success` "Shopped {dddd d MMMM}." with a `Button Ghost Sm` "Not done yet" (`shopped=false`).

- [x] **Step 1: Failing unit tests**
```csharp
// MoveTextTests (sample week, today Mon 21)
[Fact] Nights_start_after_the_meal_or_today_and_say_what_is_there(); // roast Sun 20 → Mon "Tonight", Tue "Swap", Wed "Swap", Thu "Vote", Fri "Free", Sat 26 "Free", Sun 27 "Free"
[Fact] Titles_and_buttons_use_the_short_name();                       // "Sunday's roast didn't happen"; "Move roast to Thursday 24"; "Swap roast and bolognese"
[Fact] Consequences_cover_leftovers_freshness_shopping_and_votes();   // Thu: leftovers info "Monday's Leftovers: … depend on this meal. They'll move to Friday 25 too.", Warn "That's 4 days later…", "Already on this week's shopping…" when shopped, "Thursday's vote closes."
```
- [x] **Step 2: Implement** `NightPicker`, `MoveText`, the panels, pages, endpoints, the Shopping changes and the entry points (morning prompt "Didn't happen", day panel "Move" and "Didn't happen"). Run the unit tests: PASS.
- [x] **Step 3: E2E** (390×844, far-future weeks; "today" is real, so pick dates in the future week. The nights then start at entry date + 1.)
```csharp
// DidntHappenJourneyTests
[Fact] Moving_a_meal_that_did_not_happen_with_htmx();               // Sun roast + Mon leftovers; day sheet → Didn't happen → Move, Thu → alerts show; Move roast to Thursday → tiles: Thu roast, Fri leftovers
[Fact] Moving_works_without_javascript();                           // JS off: same via Show what changes + submit
[Fact] Swapping_two_dinners();                                       // Tue bolognese, Wed soup (freezer); Tue → Didn't happen → Wed (Swap) → card "Swap with …?" → Swap → Tue soup, Wed bolognese
[Fact] Turning_a_meal_into_leftovers();                              // Sun recipe → Turn into leftovers, Mon → Mon tile "Leftovers from Sunday"; Sunday shows "Had it"
[Fact] Skipping_a_meal_keeps_it_as_a_skipped_line();                 // JS off: Skip → day tile/line "Skipped: …"; the ingredient leaves /shopping/{week}
[Fact] Done_shopping_keeps_moved_meals_on_the_bought_list();         // Done shopping (htmx) → alert; move a meal to next week via Move to… (JS off) → still on this week's list, not next week's; Not done yet → button back
[Fact] Children_cannot_open_didnt_happen();                          // child GET /plan/entries/{id}/didnt-happen → denied page; no Move/Didn't happen in the day sheet
```
- [x] **Step 4: Run** `dotnet test tests/Mise.EndToEndTests --filter "FullyQualifiedName~DidntHappenJourneyTests|FullyQualifiedName~PlanJourneyTests"`: PASS. Add `"/plan/entries/{entry}/didnt-happen"` to the sweep (SweepRecipe exposes its entry id): PASS.
- [x] **Step 5: Build, verdicts, commit**: `scripts/test.sh unit` and `scripts/test.sh e2e`. `git commit -m "Didn't happen: move, swap, turn into leftovers, skip; Done shopping"` (+ trailer).

**Notes (Task 8, as built):**
- `MoveText.Consequences` takes `(e, to, leftovers, weekShopped, closesVote)`: the planned signature had no way to know whether `to` holds a vote, and `swapWith`/`today` were unused. Only recipe meals are bought, so only they get the freshness warning and the shopping lines (a freezer meal or takeaway has neither). `MoveText.Nights` gains an optional `movingId` so the meal's own leftovers don't make their night a "Swap" (they move along with it), and `MoveText.Week` gives the whole-week nights for "Move to…".
- The panels' models are `DidntHappenModel` and `MoveToModel` in `Web/MovePanels.cs` (pure `Build`, plus `LoadAsync`). An entry is looked for in `?week=` and then the week before (Saturday's morning prompt asks about Friday). A meal that is gone (or not planned) redirects to the plan with "That meal is no longer planned…".
- Task 6 already had a `NightPicker` (day + slot for the add panel). It is renamed `DaySlotPicker`; the new `NightPicker` is the one this task specifies. Both sit in `fieldset.night-picker` around a `div.night-grid` (four nights across on a phone, seven from 30rem). Its radios are `required` only in "Move to…", since the didn't-happen GET form can also choose "Skip it".
- "Show what changes" is inside `<noscript>`: with htmx a change already re-renders the panel body.
- The swap card names both meals in full (as the render does) and says the other meal goes to "the next night with no dinner" when the old night has passed. The render's "Choose another night for the bolognese" link is not built.
- "Turn into leftovers" offers only nights up to 3 days after the meal (fridge rule); past that it says it's too late. Leftovers servings are left to the server's default (4). "Skip it" on a meal its leftovers come from shows why it can't ("remove them first") instead of a button.
- "Move to…": the day sheet's "Move" opens it for the meal's week; "Earlier week" / "Later week" browse (`?on=`). The swap choice is a `check-label` checkbox, not the `Switch` component (that is a submit button for its own form). Changing the slot doesn't refresh the night states (they describe the meal's slot until reloaded).
- The day sheet shows "Move" for every planned meal and "Didn't happen" for those not yet had; the morning prompt adds "Didn't happen" beside "Yes, we did".
- Done shopping lives inside `ShoppingListView` (`#shopping-list`) so the htmx post swaps it in place. Children see the "Shopped …" line but no buttons. `Weeks.LocalDate` turns the shopped time into the household's date.
- Added component tests beyond the plan (`Ui/DidntHappenPanelTests.cs`: move/vote consequences, swap card, leftovers/skip, Move to…, Done shopping) and entry-point assertions in `PlanComponentTests`. The e2e skip test plans a second meal in its week, because a week holding only skipped meals shows the empty state rather than tiles.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors; no proto change. `scripts/test.sh unit` (launch 4516077559650649401) and `scripts/test.sh e2e` (launch 1138567065824766203), `meridian.git.sut-sha` c3f876e1…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 9: Desktop planning board, shelf and drag and drop

**Files:**
- Create: `Web/Components/Plan/PlanBoard.razor`, `Plan/BoardCard.razor`, `Plan/Shelf.razor`, `Web/ShelfModel.cs`, `wwwroot/js/board.js`
- Modify: `Plan/PlanBody.razor` (phone part wrapped in `.only-phone`, board + shelf in `.only-desktop`), `Web/PlanModel.cs` (`PlanLoader` loads the shelf for parents), `Web/WebEndpoints.cs` (`GET /plan/{week}/_shelf?q=`), `Pages/Plan.razor` (`q` query for the no-JS shelf search), `Web/Components/App.razor` (+ `js/board.js`), `wwwroot/css/mise.css` (board cells stacking, drag states, shelf)
- Test: `tests/Mise.UnitTests/Web/ShelfModelTests.cs`, `Ui/PlanComponentTests.cs` (+board), `tests/Mise.EndToEndTests/BoardJourneyTests.cs`, `LayoutSweepTests.cs`

**Interfaces:**
- Consumes: everything above. `MatchRecipesAsync`, `ListPantryItemsAsync`, `ListRecipesAsync(q)`, `ListTakeawayPlacesAsync`, `ListFreezerBatchesAsync`.
- Produces:
  ```csharp
  public sealed record ShelfItem(string Pick, KindTone Kind, IconName Icon, string Title, string Sub);  // Pick = "r:…", "f:…", "l:…", "t:…"
  public sealed record ShelfModel(string? Query, IReadOnlyList<ShelfItem> UseSoon, string? GardenHeading,
      IReadOnlyList<ShelfItem> Garden, IReadOnlyList<ShelfItem> Places, IReadOnlyList<ShelfItem> SearchResults);
  public static class Shelf
  {
      public static ShelfModel Build(string? query, DateOnly today, IReadOnlyList<FreezerBatch> freezer, IReadOnlyList<MealEntry> recentEntries,
          IReadOnlyList<PantryItem> garden, IReadOnlyList<RecipeMatch> matches, IReadOnlyList<TakeawayPlace> places, IReadOnlyList<Recipe> searchRecipes);
  }
  ```
  - UseSoon: stale batches ("{n} portions · {Age}"), then PLANNED RECIPE entries dated today−3 … today−1 with no planned `leftovers` (title "{title} leftovers", sub "From {DayName} · until {DayName(date + 3)}").
  - Garden: heading "From the garden: {names, lower case, joined with ', '}", up to 4 matches (sub "Have everything" / "Missing 1 ingredient" / "Missing {n} ingredients").
  - Places: sub `Ordered`.
  - SearchResults (when `query` is non-empty): recipes, places and batches whose name contains the query (ignoring case), up to 12. The sections are hidden while searching.
  - Board markup (`d-plan`): toolbar `h1.t-h1` `WeekTitle`, previous / "This week" (`aria-current="date"` when current) / next, and `Button Secondary` "Shopping list" + `span.count`. Then `div.board[role=grid][aria-label="Meals for {WeekTitle}"]`: `board__day` headers ("Sat, today" + `board__day--today`), `board__rowlabel` Breakfast/Lunch/Dinner, and 21 `div.board__cell` elements with `data-date`, `data-slot` and `data-drop-label="Drop to plan {DayName} {slot}"` (plus " The vote closes." when the cell has options). Empty cells (`board__cell--empty`) hold a parent link "Add {slot}" (`Button Sm Ghost`, `data-panel` add link). Tonight's dinner cell gets `board__cell--tonight`. A cell stacks `BoardCard`s and then its options (`vote-btn` forms as on the phone).
  - `BoardCard`: `div.board__card[draggable=true][data-entry-id]` (draggable for parents only) with `Magnet Sm`, `span.board__title`, `span.board__sub` (`MealText.Detail`), "Had it" `Chip Success` when cooked, at most one action (Open menu for takeaway, Recipe or Start prepping for recipe), and a parent `Menu Label="Actions for {title}"` with items "Move to…" (link to the move-to page, `data-panel`), "Didn't happen" (link, `data-panel`) and "Remove" (a form posting `/plan/entries/{id}/delete`).
  - Shelf (`aside.d-aside`, parents only): `h2` "Add to the week"; a search `form[method=get][action=/plan/{week}]` with `input[name=q]` (`hx-get=/plan/{week}/_shelf hx-trigger="input changed delay:300ms" hx-target="#shelf-results"`); hint "Drag onto a day, or press + to choose the day."; the sections; `Button Secondary Block` "Browse all recipes" (`/recipes`). Each item is a `div.row[draggable=true][data-pick]` with `Magnet Sm`, body, and an `IconButton Plus` link `aria-label="Add {title} to a day"` → `/plan/{week}/add?kind={kind}&pick={pick}` (no date, so the panel shows its day and slot picker, as Task 6 provides).
  - `board.js` (vanilla, about 100 lines, no dependencies beyond htmx): on `dragstart` from `[data-entry-id]` or `[data-pick]`, store the payload in `dataTransfer` (`text/plain`, JSON). On `dragover` of `.board__cell`, `preventDefault` and add `board__cell--drop`, showing `data-drop-label` in an `aria-live` region. On `drop`, fill the hidden `form#board-drop` (rendered by `PlanBoard` with `<AntiforgeryToken />` and inputs `date`, `slot`, `week`, `kind`, `pick`, `mode=plan`) and call `htmx.ajax('POST', url, { source: form, target: '#plan', swap: 'outerHTML' })`. The URL is `/plan/entries/{id}/move` for a card (swap=false) or `/plan/{week}/entries` for a shelf item. Dropping onto the card's own cell does nothing. Keyboard and no-JS users use the Menu and "+" links. Re-bind after `htmx:afterSwap` (or delegate from `document`).

- [x] **Step 1: Failing unit tests**
```csharp
// ShelfModelTests (today Mon 21)
[Fact] Use_soon_lists_stale_freezer_batches_and_recent_meals_that_could_be_leftovers(); // korma stale → "3 portions · 4 months old"; Sun roast without leftovers → "Rolled rib eye roast leftovers", "From Sunday · until Wednesday"; a roast with planned leftovers → absent; Thu (future) → absent
[Fact] Garden_heading_names_the_in_season_items();                                     // "From the garden: zucchini, basil"; subs "Have everything" / "Missing 1 ingredient"
[Fact] Searching_filters_recipes_places_and_batches();                                 // q "pi" → Rosso's Pizza place + "Pie" recipe; sections empty
// PlanComponentTests
[Fact] Board_has_a_cell_per_day_and_slot_with_drop_labels();  // 21 .board__cell[data-date][data-slot]; today header .board__day--today "Sat, today"
[Fact] Board_cards_have_menus_for_parents_only();             // details.menu-wrap with "Move to…", "Didn't happen", "Remove"; child: none, no draggable
```
- [x] **Step 2: Implement** `Shelf`, the components, the `_shelf` fragment, `board.js`, the CSS and the `.only-phone` / `.only-desktop` split. Run the unit tests: PASS.
- [x] **Step 3: E2E** (1280×800)
```csharp
// BoardJourneyTests
[Fact] The_board_shows_the_week_as_days_by_meals();                 // 7 .board__day, 21 cells; a planned recipe card in its cell with "Recipe · serves 4"
[Fact] Dragging_a_card_moves_the_meal();                            // JS on: card Sun dinner → Wed dinner via Locator.DragToAsync → card in Wed cell, Sun cell empty
[Fact] Dragging_a_shelf_place_plans_takeaway();                     // place → Fri dinner → card "Takeaway" in Fri cell
[Fact] Move_to_works_without_javascript();                          // JS off: card Menu → Move to… → pick Wed, Dinner → Move it → card in Wed
[Fact] Shelf_plus_plans_without_javascript();                       // JS off: + on a place → add page with day picker → Fri, Dinner → Plan it → card in Fri
[Fact] Searching_the_shelf();                                       // type the place's unique name → only it in #shelf-results
```
Extend `LayoutSweepTests` at 1280 to cover `/plan` with the board (every page keeps one visible h1; no horizontal scroll at 1280). Then run the whole e2e project once (diagnostic): `dotnet test tests/Mise.EndToEndTests`. Fix any test that assumed the phone layout at 1280: such tests sign in at 390×844.
- [x] **Step 4: Run everything and build**: `dotnet build Mise.slnx` clean; `buf lint` and `buf breaking --against '.git#branch=main'` clean; `dotnet test` each test project (diagnostic only).
- [x] **Step 5: Verdicts**: run `scripts/test.sh all`. Record each tier's VERDICT block (launch id, `meridian.git.sut-sha`, `results:`, `RESULT:`), or "no verdict". Never substitute a local reading.
- [x] **Step 6: Commit**: `git commit -m "Desktop planning board: shelf, drag and drop, Move to and add drawers"` (+ trailer).

**Notes (Task 9, as built):**
- The shelf component is `Plan/PlanShelf.razor` (not `Shelf.razor`): a component named `Shelf` in `Components.Plan` would shadow the pure `Web.Shelf` class inside the plan components. Its lists are `Plan/ShelfResults.razor`, which is also the `GET /plan/{week}/_shelf?q=` fragment (parent only) swapped into `#shelf-results`.
- `ShelfItem` gains an optional `Note` (a place's usual order, carried as `data-note` so a dropped place gets it, as the add panel pre-fills it) and `KindName`. `PlanModel` gains `Shelf` (parents) and `ToBuy` (the viewed week's unticked count for "Shopping list"; a failure hides it). `PlanLoader.LoadAsync` takes the shelf query; `PlanLoader.LoadShelfAsync` reads places, the weeks holding the last three days, the pantry and `MatchRecipes` for the in-season garden names (or `ListRecipes(q)` when searching).
- Use soon's leftovers items link "+" to the add panel on today's dinner (leftovers need a day to list their sources, and today is always inside the fridge window of a meal from the last three days). The other "+" links have no day, so the panel shows its day and slot picker.
- The board is `role=grid` with `role=row` wrappers (`display: contents`), `columnheader` day links and `rowheader` slot labels. Each day header links to that day's sheet (pick, breakfast and lunch, had it) — the board has no other way there. Empty cells show "+ Add" with the slot as sr-only text ("Add dinner" to assistive tech; the columns are too narrow at 1280 for the word); cells that already hold something get a small "+" ("Add to Friday dinner") for a second meal in the slot. Skipped meals show as a "Skipped: …" line in their cell.
- Card actions: "Open menu" (takeaway with a web menu link), else "Recipe", or "Start prepping" for tonight's first recipe when it has a roast guide (the only roast-guide lookup the plan makes). Board buttons drop their icons to fit the columns. "Didn't happen" is left out of the menu once the meal is had.
- `board.js` posts `#board-drop` with `htmx.ajax` (values copied from the form, antiforgery token included). A dropped shelf item sends `kind`, so a refusal (e.g. not enough portions) opens the add panel with the reason, as the panel's own form does. Drop hints show through `board__cell--drop::after { content: attr(data-drop-label) }` and `#board-live`.
- At 1280 the shelf is 250 px (300 px from 90rem) and the board gap 6 px, so no column scrolls sideways; long titles wrap (`hyphens: auto`). `LayoutSweepTests.The_planning_board_fits_1280_without_scrolling_sideways` covers `/plan` and the add page over it.
- `buf breaking` was run against a `git archive main buf.yaml proto` export (this repo is SHA-256): clean, as was `buf lint`. No proto change in this task. Diagnostic `dotnet test` runs of the three projects were green, which is not a verdict.
- `scripts/test.sh all` at `meridian.git.sut-sha` c9f8d003…: unit (launch 2632239070503961027, 320 declared), integration (launch 2572369397370627004, 77 declared) and e2e (launch 4195838836991536984, 113 declared) each printed `results: none` and `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task or for phase 2.

---

## Self-review notes

- **Spec coverage (phase 2 slice):**
  - MealKind and fields 14–17, inference, the per-kind check constraint (Task 1).
  - TakeawayService CRUD, unique names, http/https menu link, order_count and last_ordered, SET NULL on delete (Tasks 1 and 5).
  - Leftovers: the planned-recipe source, 1–3 days, default servings 4, the title snapshot, servings added to the source in its shopping week, removal refused, candidates add nothing (Task 2).
  - SKIPPED and `:skip` (Task 3).
  - `shopping_week` with "the bought list stays", plus "Done shopping" and the COLES marker (Tasks 3, 4 and 8).
  - `:move` with reason and swap, as one RPC for drag, Move to and didn't happen (Tasks 4, 8 and 9).
  - Several planned meals per slot, with stacks on tiles, Tonight and the board (Tasks 7 and 9).
  - Phone Tonight card, magnet tiles, vote tile, empty day, the next-morning prompt and the day sheet (Task 7).
  - The add sheet with Cook/Freezer/Leftovers/Takeaway and its two submit buttons (Task 6).
  - The desktop board, shelf, board.js with the click fallback, and the add and didn't-happen drawers through the shared Panel (Tasks 5, 8 and 9).
  - Takeaway screens (Task 5).
  - The spec's e2e list: takeaway from a saved place through the sheet (Task 6), leftovers raising shopping servings (Task 6), a vote between two places (Task 6). The theme item was done in phase 1.
- **Deferred to later phases by design:** eater_ids, who's home and absences, allergy warnings (phase 3); Start cooking and step rules (phases 4–5); the BlazingStory catalogue (phase 6). Also deferred: "Copy this week's dinners" and unscheduled leftovers in Use soon (see Calls 3 and 12).
- **Names used across tasks:** `MealKinds.Resolve`, `TakeawayRules`, `LeftoversRules.{CheckSource, InUseMessage, FridgeDays, DefaultServings}`, `ShoppingCandidate`, `ShoppingSources.ServingsToBuy`, `ShoppingWeeks.AfterMove`, `PlanItem`, `Relocation`, `MovePlan`, `MovePlanner.Plan`, `MoveRefusedException`, `MealText`, `MoveText`, `NightOption`, `DayPlan`, `PlanModel`, `PlanView.Build`, `PlanLoader.LoadAsync`, `PlanActionAsync`, `ShelfItem`, `ShelfModel`, `Shelf.Build`, `OverlayKind.Panel`, `InputStepper`, `PlanUi.{Today, PlanAsync, RemoveAsync, Tile}`. Client methods: `ListTakeawayPlacesAsync`, `CreateTakeawayPlaceAsync`, `UpdateTakeawayPlaceAsync`, `DeleteTakeawayPlaceAsync`, `SkipMealEntryAsync`, `SetShoppingListShoppedAsync`, `MoveMealEntryAsync`.
- **Routes:** `/takeaway`, `/takeaway/new`, `/takeaway/{id}/edit`, `/takeaway/_edit`, `/takeaway/save`, `/takeaway/{id}/delete`; `/plan/{week}/add` + `_add`; `/plan/{week}/entries`; `/plan/{week}/day/{date}` + `_day/{date}`; `/plan/entries/{id}/{delete|choose|cook|had|vote|move|skip|leftovers}`; `/plan/entries/{id}/didnt-happen` + `_didnt-happen`; `/plan/entries/{id}/move-to` + `_move-to`; `/plan/{week}/_shelf`; `/shopping/{week}/shopped`.
