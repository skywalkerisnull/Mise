# Phase 4: Recipe step timing rules and the start sheet Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each method step can carry a timer rule (none, fixed, per kg, roast guide). Parents set rules in the recipe editor, and they show as pills on the recipe. "Start cooking" (`/recipes/{id}/prep`) opens a start sheet. It takes who's eating → servings → scaled quantities, plus weight, doneness, and a serve time or "start now". From those it works the timeline back from the serve time and shows it live. Pressing Start opens a timeline page with clock times and countdowns.

**Architecture:** API first. `mise.recipes.v1.Recipe` gains `repeated RecipeStep method = 14` (text + `StepTiming`), stored as new columns on the existing `recipe_steps` table. The `steps` strings stay as a read/write mirror so old clients keep working. `mise.cooking.v1.CookingService` gains one read-only RPC, `GetCookPlan` (`GET /v1/recipes/{recipe_id}/cook-plan`). It wraps a pure `CookPlanner`, which scales ingredients, times every step from its rule and `RoastCalculator`, and places the steps on a clock. Phase 5's cook-session Start will call the same `CookPlanner`. The web stays static SSR + htmx. The start sheet is an `OverlayKind.Panel` (a sheet on phone, a wide drawer on desktop) rendered open on `/recipes/{id}/prep` for no-JS, or loaded into `#panel-host` from the recipe page. The sheet is a GET form, so a reload keeps it. An htmx `change` trigger refreshes only its preview. The step editor is part of the recipe `EditForm`. Its add, move and delete buttons are submit buttons, and htmx re-posts the same form and swaps in only `#steps-editor`.

**Tech Stack:** .NET 11, gRPC + JSON transcoding, EF Core + PostgreSQL 17, Blazor static SSR + htmx 2, xUnit v3, `HtmlRenderer` + AngleSharp (component tests), Testcontainers, Playwright for .NET.

**Spec:** `docs/superpowers/specs/2026-12-18-fridge-door-redesign-design.md`: "Live cooking" (the step timing rules bullet and the Start cooking screen) and, overriding it where they differ, "Decisions from the builder check" (`/recipes/{id}/prep` becomes the start sheet and reuses `RoastCalculator`; steps already are rows in `RecipeStepEntity`, so the rule columns go on that table). Design references: `src/Mise.Server/wwwroot/css/mise.css` (canonical since phase 1; `docs/design/mise.css` moved there), `docs/design/SCREENS-SPEC.md` ("Start cooking", "Step timing rules", the bolognese and roast sample data), and the renders `m-recipe`, `m-recipe-roast`, `d-recipe`, `m-recipe-edit`, `d-recipe-edit`, `m-start-cooking`, `m-start-roast`, `d-start-cooking`, `m-roast-timeline`, `flow-roast`. Phases 2–3's plans (`docs/superpowers/plans/2026-12-18-phase{2,3}-*.md`) list the helpers this phase builds on: `Overlay`/`OverlayKind.Panel`, `panel.js` (`#panel-host`, `data-panel`, `.stepper [data-step]`), `InputStepper`, `PersonCheck`, `RecipeEatersQuery`, `HomeText.Serves`, `PeopleText.Portion`, `Time.Format`, `IsHtmx`, `UiRenderer`, `E2eFixture.SignInAsync(javaScript:)`.

## Global Constraints

- Static SSR + htmx only: never `@rendermode`, no SignalR circuit, no WebAssembly (ADR-0002). **Every action also works as a plain form post or GET with JavaScript off.** htmx swaps are enhancements. SignalR (`/hubs/cook`) is phase 5: none of it here.
- Proto first: write and review the proto change before the handler. Every RPC has a `google.api.http` annotation, and every field and method has a description comment (ARCH-006). Changes are additive. `buf lint` (STANDARD) and `buf breaking` stay clean. This repo is SHA-256, so run `buf breaking` against a `git archive main buf.yaml proto` export, as phases 2–3 did. No hand-written API controllers.
- Field numbers: `Recipe.method = 14`; leave `15`+ free. `CookPlan` uses `1`–`11` and `CookStep` uses `1`–`6`. **Leave `CookPlan` 12+ and `CookStep` 7+ free for phase 5** (session id, claims, ticks, timer state), and say so in a proto comment on each message.
- Persistence: EF Core native columns (no JSONB). The migration comes from `dotnet ef migrations add StepTimingRules --project src/Mise.Server --output-dir Data/Migrations` (`dotnet tool restore` first). It is forward-only and never edited once applied (ARCH-020–022). Existing rows default to NONE.
- Auth: deny by default. `GetCookPlan` is Member (any member may cook, per the spec), and `CookingGrpcService` is already `[Authorize(Policy = MisePolicies.Member)]`. Editing rules goes through `CreateRecipe`/`UpdateRecipe`, which stay Parent. The recipe edit page stays `[Authorize(Policy = MisePolicies.Parent)]`. The start sheet and timeline are Member pages.
- Warnings are errors: every task ends with `dotnet build Mise.slnx` at 0 warnings, 0 errors.
- Raw colours appear only in `wwwroot/css/mise.css` custom-property declarations (`StylesheetTests`). No inline `style`; add classes instead.
- Copy: sentence case, Australian English, buttons say what happens, no emoji. Copy is exact as in the renders: "Start cooking", "Who's eating", "Servings", "Weight", "From the label on the meat", "Doneness", "When", "Eat at a set time", "Start now", "Serve at", "Your timeline", "Change the weight and every time updates.", "Add timer", "Step 6 timer", "Set timer", "Add a step", "Timer rule", "None", "Fixed", "Per kg", "Roast guide", "Out of the fridge", "Out to rest", "Carve and serve", "Probe 54 °C in the centre for medium rare". Temperatures on the new screens are written `220 °C` (with a space, as the renders show). Doneness names follow the renders: "Rare", "Medium rare", "Medium", "Medium well", "Well done" (change `RoastCalculator.DonenessName`, and update `KitchenJourneyTests`' "Medium-rare").
- Desktop starts at `min-width: 64rem` and phone is below it, with one markup (`.only-phone` / `.only-desktop`). Touch targets ≥ 44 px. One visible `h1` per page per layout (`LayoutSweepTests`).
- Times are shown in the household zone (`Mise:TimeZone`, default `Australia/Brisbane`), formatted `h:mm tt` en-AU, lower-cased ("6:30 pm"), the way `RecipePrep.razor` does it today.
- Commits on branch `fridge-door` only. Never push, never deploy, never touch `main`. Commit messages end with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01FUr7UTBr8xeXHDPKhnrrPh
  ```
- **Test verdicts** (binding on every worker, verbatim from the user's standing instructions): "On any repo that streams its test runs into Meridian (Meridian itself, Forge), there is exactly one acceptable way to answer "did the tests pass": 1. Run the tier through the sanctioned wrapper so the results stream into Meridian. 2. Read the pass/fail back from Meridian — the ===== VERDICT (from Meridian) ===== block the wrapper prints (launch id, results: N total · N passed · N failed, RESULT:), or the launch itself via the API/MCP. 3. Report it by quoting the launch id and meridian.git.sut-sha. Reading a local file or console line to establish that verdict is prohibited. Not a .trx, not .ci-trx/raw/*.trx.notaverdict, not <Counters>, not run.json, not a coverage file, not an xUnit Passed!/Failed! line, not a dotnet exit code, not a task notification's exit code. If there is no verdict, the answer is "no verdict." This binds every worker you spawn. A worker that cannot run tiers reports "builds clean, tiers not run, no Meridian verdict" — never a bare N/N passed."
  Use `dotnet test --filter …` for red/green while working, never as the result. Each task's last step runs the affected tiers through `scripts/test.sh <tier>` and records the VERDICT block (launch id, `meridian.git.sut-sha`) under "Notes (Task N, as built)" at the end of the task, along with anything built differently from the plan. A missing block or `RESULT: NO VERDICT` gets recorded as "no verdict". Every phase 1–3 run ended that way, because there is no `mise` Meridian project for the key.

## Calls made without the user (asleep; noted for review)

1. **`method` is the new field; `steps` stays as a mirror.** On output, both are always filled, and `steps[i] == method[i].text`. On input, a non-empty `method` wins and `steps` is ignored. With `method` empty, each `steps` string becomes a step. On update, a step keeps the stored rule of the step at the same position with the same text, so an old steps-only client doesn't wipe the timers. `ListRecipes` still omits both.
2. **ROAST_GUIDE has a stage**: `BENCH`, `OVEN` (the initial stage plus the per-kg roast) or `REST`. Unspecified on input means OVEN. The spec names only `ROAST_GUIDE`, but `m-recipe-roast` shows "Roast guide · bench 60 min", "Roast guide" and "Roast guide · rest 20 min" on three different steps, which needs a stage.
3. **How the timeline is worked back** (`CookPlanner`):
   - Every step gets a length from its rule: FIXED is its minutes. PER_KG is `round(minutes_per_kg × kg + plus_minutes)`. ROAST_GUIDE takes its stage's length from `RoastCalculator`. NONE is 0.
   - ROAST_GUIDE steps are **pinned** to the roast plan's clock times.
   - The other steps are placed by walking back from the serve time, last step first. Each one ends where the following step starts, and the cursor never moves later than a pinned step's start. So a 50-minute "roast the potatoes beside the beef" step between the OVEN and REST steps ends when the beef comes out.
   - Untimed steps before the first timed step take the plan's start time.
   - The plan starts at the earliest step or roast start. If the recipe's `prep_minutes + cook_minutes` is longer than that lead time, the plan starts at `serve − (prep + cook)` instead. That is how the bolognese sample reaches "Start 5:10 pm · eat 6:30 pm".
   - A recipe that links a roast guide gets a roast plan whether or not any step says ROAST_GUIDE. That keeps today's roast recipes working.
4. **"Start now"** sends `start_time` (pinned in the address as `started=`, as today, so a reload keeps the same timeline), and the planner works forward: `serve = start + lead`. A serve time already past today means tomorrow.
5. **Weight** is asked for (and required by the API) only when the recipe links a roast guide or has a PER_KG or ROAST_GUIDE step. Range 100–15000 g, as `PlanRoast`. The web accepts "2,6" and "2.6 kg".
6. **Phase 4 makes no session.** "Start cooking" on the sheet opens the timeline page (`/recipes/{id}/prep?…&start=1`): clock times, a next-step countdown, chimes and wake lock (`roast-timer.js`, generalised). There are no claims, no Live chip and no `cook-nav`: those belong to phase 5's cook mode. **Who's cooking** and **extra to freeze** (both on the sheet render) are left to phase 5, because they only mean something to a session's claims and Finish. The sheet omits them.
7. **The recipe editor's steps are rows**, not the old textarea. Each row has a text input and a `<details class="rule-picker">` whose summary is the `.rule` pill ("Add timer", "8 min") and whose body is the timer sheet: rule radios (`.segmented--radios`), minutes and per-kg fields shown by CSS `:has()`, and the stage select. The same markup serves phone and desktop. On phone the open body is styled as a bottom sheet; on desktop it drops down under the pill. Without JS, the details element opens and closes natively, and "Set timer" just closes it (with `type="button"` and `panel.js` closing the details; without JS the summary closes it). The desktop render's per-row `<select>` of presets is not copied: one control for both layouts keeps a single form.
8. **Reorder is Move up / Move down buttons**, not drag. They are submit buttons, like add and delete, and htmx makes them swap in place. Drag-to-reorder needs a script the plain-form path can't share. It is left out (YAGNI).
9. **Who's eating on the sheet** uses `PersonCheck` checkboxes (`eater=`, plus a hidden `eaters_posted=1` so "nobody ticked" is not read as "everyone"), as the add-meal sheet does. Servings default to `RecipeEatersQuery.Serves`; a typed number wins; "Reset to {n}" is a link without `servings`. With no people yet, it falls back to the recipe's servings.
10. **Plan entry points say "Start cooking"** (the renders `m-day` and `d-plan`) for every planned recipe meal, not only roasts. They link to `/recipes/{id}/prep` with no meal-entry prefill: starting from a meal entry is phase 5's `CookSessionService.Start(meal entry)`.
11. **Desktop sheet**: the renders show a centred two-column dialog. This is built as the existing Panel (drawer on desktop) with a `.panel--wide` modifier (min(56rem, 100vw)) that lays out form | timeline in two columns. It is the same component as the phone sheet.

## Review Focus

1. **A roast guide deleted (FK SET NULL) or unlinked while steps still say ROAST_GUIDE.** The recipe still opens, the pill reads "Roast guide (none chosen)", the start sheet treats those steps as untimed, and re-saving the recipe asks for a guide or a different timer. Pinned in Task 1 (`RecipeStepRulesApiTests.Deleting_the_roast_guide_leaves_its_steps_untimed`, `RecipeValidatorTests.A_roast_guide_step_needs_a_roast_guide`) and Task 2 (`CookPlannerTests.Roast_guide_steps_without_a_guide_are_untimed`).
2. **A weight typed loosely or out of range** ("2,6", "2.6 kg", "0", "40"): loose forms are read as 2.6 kg. Out of range gives the field error "Weigh it between 0.1 and 15 kg." with no timeline and no crash. Pinned in Task 5 (`StartCookingQueryTests.Weight_accepts_a_comma_and_a_unit`, `…An_out_of_range_weight_is_a_field_error`).
3. **A serve time already gone, or too soon for the recipe** (6:30 pm asked at 9 pm; a roast needing 2 h asked at 5:45 for 6:30): a past time means tomorrow ("eat 6:30 pm tomorrow"). A start before now shows "Too late to eat at 6:30 pm: it needs 2 h 37 min." plus a "Start now instead" link. Pinned in Task 5 (`StartCookingQueryTests.A_serve_time_already_gone_is_tomorrow`, `CookPlanTextTests.A_start_before_now_warns`).
4. **A timer chosen with no minutes** (Fixed with the minutes left blank or 0, or Per kg with no minutes per kg): saving is refused with "Step 3: give the timer 1 to 1440 minutes." and every row, rule and other field is kept. Pinned in Task 1 (`RecipeValidatorTests.Fixed_timers_need_1_to_1440_minutes`) and Task 3 (`StepEditorJourneyTests.A_timer_without_minutes_is_refused_and_the_rows_are_kept`).
5. **Moving or deleting steps keeps each step's own timer.** Rules travel with their row, not their position. Deleting the only step leaves one blank row. A blank row is dropped on save, never stored as an empty step. Pinned in Task 3 (`RecipeFormTests.Moving_a_step_moves_its_timer`, `…Deleting_the_last_step_leaves_a_blank_row`, `…Blank_rows_are_not_saved`).

---

## File structure

```
proto/mise/recipes/v1/recipes.proto       StepTimingKind, RoastStage, StepTiming, RecipeStep; Recipe.method = 14
proto/mise/cooking/v1/cooking.proto       GetCookPlan, GetCookPlanRequest/Response, CookPlan, CookStep (imports recipes.proto)
src/Mise.Server/
  Data/RecipeEntities.cs                  RecipeStepEntity: TimingKind, TimingMinutes, MinutesPerKg, PlusMinutes, RoastStage
  Data/MiseDbContext.cs, Data/Migrations/*_StepTimingRules.cs
  Recipes/RecipeMapping.cs                method ↔ rows; steps mirror; rule carry-over
  Recipes/RecipeValidator.cs              method rules
  Cooking/CookPlanner.cs                  scale + time + place on the clock (pure)
  Cooking/RoastCalculator.cs              DonenessName copy
  Cooking/CookingGrpcService.cs           GetCookPlan
  Web/MiseApiClient.cs                    GetCookPlanAsync
  Web/RecipeForm.cs                       Steps rows, Command, From/ToRecipe
  Web/StepTimingText.cs                   pill and aria copy (pure)
  Web/CookPlanText.cs                     summary, clock, rows, late warning (pure)
  Web/StartCookingModel.cs                StartCookingQuery + model + LoadAsync
  Web/WebEndpoints.cs                     /recipes/{id}/_prep, /recipes/{id}/_prep-preview
  Web/Components/Recipes/StepsEditor.razor, RulePicker.razor, MethodList.razor
  Web/Components/Cooking/StartCookingPanel.razor, StartCookingPreview.razor, CookTimeline.razor, CookTimelineView.razor
  Web/Components/Pages/RecipeEdit.razor, RecipeView.razor, RecipePrep.razor
  Web/Components/Partials/StartPrepping.razor   deleted
  Web/Components/Ui/Icons.cs              ChevronUp, ChevronDown
  Web/Components/Plan/TonightCard.razor, DayPanel.razor, BoardCard.razor   "Start cooking"
  wwwroot/css/mise.css                    .rule-picker, .steps-editor, .panel--wide, .cook-timeline, .rule--muted
  wwwroot/js/roast-timer.js               [data-cook-timeline]
  wwwroot/js/panel.js                     [data-close-details]
tests/Mise.UnitTests/   RecipeValidatorTests (+), Cooking/CookPlannerTests, Web/RecipeFormTests, Web/StepTimingTextTests,
                        Web/CookPlanTextTests, Web/StartCookingQueryTests, Ui/RecipeComponentTests, Ui/CookingComponentTests
tests/Mise.IntegrationTests/  RecipeStepRulesApiTests, CookPlanApiTests
tests/Mise.EndToEndTests/     StepEditorJourneyTests, StartCookingJourneyTests, KitchenJourneyTests (updated), LayoutSweepTests (+)
```

---

### Task 1: Step timing rules: proto, storage and the recipe API

**Files:**
- Modify: `proto/mise/recipes/v1/recipes.proto`, `src/Mise.Server/Data/RecipeEntities.cs`, `Data/MiseDbContext.cs`, `Recipes/RecipeMapping.cs`, `Recipes/RecipeValidator.cs`, `Recipes/RecipeGrpcService.cs` (pass the stored steps to `Apply` for carry-over)
- Create: migration `StepTimingRules`
- Test: `tests/Mise.UnitTests/RecipeValidatorTests.cs` (+), `tests/Mise.IntegrationTests/RecipeStepRulesApiTests.cs`

**Interfaces:**
- Produces (proto, `mise.recipes.v1`):
  ```proto
  enum StepTimingKind { STEP_TIMING_KIND_UNSPECIFIED = 0; STEP_TIMING_KIND_NONE = 1; STEP_TIMING_KIND_FIXED = 2;
                        STEP_TIMING_KIND_PER_KG = 3; STEP_TIMING_KIND_ROAST_GUIDE = 4; }   // unspecified on input = none; output never unspecified
  enum RoastStage { ROAST_STAGE_UNSPECIFIED = 0; ROAST_STAGE_BENCH = 1; ROAST_STAGE_OVEN = 2; ROAST_STAGE_REST = 3; } // unspecified on input = oven
  message StepTiming { StepTimingKind kind = 1; int32 minutes = 2;      // FIXED: 1–1440
                       double minutes_per_kg = 3; int32 plus_minutes = 4; // PER_KG: (0, 600], 0–1440
                       RoastStage roast_stage = 5; }                      // ROAST_GUIDE; needs recipe.roast_profile_id
  message RecipeStep { string text = 1; StepTiming timing = 2; }
  // Recipe:
  repeated RecipeStep method = 14;   // see Call 1; describe the steps mirror in both fields' comments
  ```
  Fields that don't belong to the kind are zeroed on output.
- Produces (C#): `RecipeStepEntity { short TimingKind = 1; int TimingMinutes; decimal MinutesPerKg; int PlusMinutes; short RoastStage; }`. Columns `timing_kind smallint not null default 1`, `timing_minutes int not null default 0`, `minutes_per_kg numeric(6,2) not null default 0`, `plus_minutes int not null default 0`, `roast_stage smallint not null default 0`. Check `ck_recipe_steps_timing`: `timing_kind BETWEEN 1 AND 4 AND (timing_kind <> 2 OR timing_minutes BETWEEN 1 AND 1440) AND (timing_kind <> 3 OR (minutes_per_kg > 0 AND minutes_per_kg <= 600 AND plus_minutes BETWEEN 0 AND 1440)) AND (timing_kind <> 4 OR roast_stage BETWEEN 1 AND 3)`.
- `RecipeMapping.Apply(this RecipeEntity e, Recipe r, IReadOnlyList<RecipeStepEntity>? previous = null)`. With `method` set it is used; otherwise `steps` plus carry-over (Call 1). `ToContract` fills `method` and `steps`. Blank step text is dropped (as today).
- `RecipeValidator` adds the key `method`, one message for the first failing step (1-based n, counted after blanks are dropped): "Keep the method under 200 steps of 4000 characters." (moves from `steps`, applied to whichever field is used), "Step {n}: give the timer 1 to 1440 minutes.", "Step {n}: give the minutes per kg, up to 600.", "Step {n}: keep the extra minutes to 1440 or less.", "Step {n} uses the roast guide: choose a roast guide for the recipe, or change the step's timer."

- [x] **Step 1: Proto.** Write the additions above with full comments; `buf lint`; `buf breaking` against `git archive main`.

- [x] **Step 2: Write the failing unit tests**

```csharp
// RecipeValidatorTests (method built with a helper Step(text, kind, minutes: , perKg: , plus: , stage: ))
[Fact] public void Fixed_timers_need_1_to_1440_minutes();        // FIXED 0 → method "Step 1: give the timer 1 to 1440 minutes."; 1441 → same; 45 → ok
[Fact] public void Per_kg_timers_need_minutes_per_kg();          // PER_KG 0 → "Step 1: give the minutes per kg, up to 600."; 601 → same; 22 + plus 20 → ok; plus 1441 → "Step 1: keep the extra minutes to 1440 or less."
[Fact] public void A_roast_guide_step_needs_a_roast_guide();     // ROAST_GUIDE, roast_profile_id "" → "Step 2 uses the roast guide: choose a roast guide for the recipe, or change the step's timer." (step 2 in a 2-step method); with an id → ok
[Fact] public void Step_numbers_skip_blank_steps();              // ["", "Simmer" FIXED 0] → message names "Step 1"
```

- [x] **Step 3: Run to fail** (`dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~RecipeValidator"`), implement, PASS.

- [x] **Step 4: Entity, model config, migration `StepTimingRules`, mapping.** `UpdateRecipe` already loads the steps before `RemoveRange`; capture them first and pass them as `previous`.

- [x] **Step 5: Integration tests**

```csharp
// RecipeStepRulesApiTests (parent client; seeded profile "Beef: rolled rib eye / scotch fillet roast" from ListRoastProfiles)
[Fact] Rules_round_trip_and_mirror_into_steps();   // POST method [{text "Soften", timing {kind FIXED, minutes 8}}, {text "Roast", timing {kind PER_KG, minutesPerKg 22, plusMinutes 20}}, {text "Rest", timing {kind ROAST_GUIDE, roastStage REST}}] + roastProfileId
                                                   // → GET: method[0].timing.minutes 8; method[1].timing.minutesPerKg 22, plusMinutes 20, minutes 0; method[2].timing.roastStage "ROAST_STAGE_REST"; steps == ["Soften","Roast","Rest"]
[Fact] Unspecified_means_none_and_oven();          // timing omitted → kind "STEP_TIMING_KIND_NONE"; ROAST_GUIDE without a stage → "ROAST_STAGE_OVEN"
[Fact] A_steps_only_update_keeps_unchanged_steps_timers(); // create with rules; PUT with steps ["Soften","Roast changed","Rest"] and no method → step 1 FIXED 8 kept, step 2 NONE, step 3 kept
[Fact] Bad_rules_are_400_on_method();              // FIXED minutes 0 → 400 field "method"
[Fact] Children_cannot_change_rules();             // child PUT → 403
[Fact] Deleting_the_roast_guide_leaves_its_steps_untimed(); // parent creates a profile + recipe with a ROAST_GUIDE step; DELETE the profile → GET recipe 200, roastProfileId "", step kind still ROAST_GUIDE
```
Run with the rest of the integration project: PASS (existing `RecipeApiTests` must stay green, since they use `steps`).

- [x] **Step 6: Build, verdicts, commit.** Clean build, `buf lint`, `buf breaking`; `scripts/test.sh unit`, `scripts/test.sh integration`; record verdicts. `git commit -m "Step timing rules on recipe steps: none, fixed, per kg and roast guide"` (+ trailer).

**Notes (Task 1, as built)**
- Code commit `e80de0e`. `dotnet build Mise.slnx` 0 warnings, 0 errors; `buf lint` clean; `buf breaking` clean against a `git archive main buf.yaml proto` export.
- Verdicts (`scripts/test.sh`, run on the committed tree): unit launch `282871104621094481`, integration launch `4388039561540618836`, both `meridian.git.sut-sha: e80de0edae4e86a48cd31aa75a117cf22791ec83002ff403df8d25ea8a40a118`, both `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green (validator tests red then green; the new integration tests red with the old mapping, green with the new).
- The "Keep the method under 200 steps…" error moved from key `steps` to `method`, so `RecipeEdit.razor`'s Method field now reads `ErrorFor("method")` (its textarea stays until Task 3).
- Extra validator guards beyond the plan, so nothing reaches the check constraint as a 500: per-kg minutes are checked after rounding to 2 dp (0.004 is refused, as stored it would be 0); an unknown `kind` or `roast_stage` number gets "Step {n}: choose none, fixed, per kg or roast guide for the timer." / "Step {n}: choose bench, oven or rest for the roast guide timer."
- Added `RecipeValidatorTests.Too_long_a_method_is_refused_whichever_field_carries_it`. `Unspecified_means_none_and_oven` also checks that a steps-only create yields NONE steps with blanks dropped.
- `TimingKind` defaults to 1 in both the entity initialiser and the column default; the other columns default to 0.

---

### Task 2: The cook plan: `CookPlanner` and `GetCookPlan`

**Files:**
- Modify: `proto/mise/cooking/v1/cooking.proto`, `Cooking/CookingGrpcService.cs`, `Cooking/RoastCalculator.cs` (`DonenessName`), `Web/MiseApiClient.cs`, `tests/Mise.EndToEndTests/KitchenJourneyTests.cs` ("Medium rare")
- Create: `Cooking/CookPlanner.cs`
- Test: `tests/Mise.UnitTests/Cooking/CookPlannerTests.cs`, `tests/Mise.IntegrationTests/CookPlanApiTests.cs`

**Interfaces:**
- Consumes: `StepTiming`, `RecipeStep`, `Recipe.method` (Task 1); `RoastCalculator.Plan(profile, grams, doneness, serve)`.
- Produces (proto, `mise.cooking.v1`, `import "mise/recipes/v1/recipes.proto"`):
  ```proto
  rpc GetCookPlan(GetCookPlanRequest) returns (GetCookPlanResponse) {
    option (google.api.http) = { get: "/v1/recipes/{recipe_id}/cook-plan" response_body: "plan" };
  }
  message GetCookPlanRequest { string recipe_id = 1; int32 servings = 2;   // 0 = the recipe's; 1–100
    int32 weight_grams = 3;            // 100–15000; required when the recipe needs a weight (Call 5)
    Doneness doneness = 4;             // unspecified = the guide's first timing
    google.protobuf.Timestamp serve_time = 5; google.protobuf.Timestamp start_time = 6; } // at most one; neither = start now
  message GetCookPlanResponse { CookPlan plan = 1; }
  message CookPlan { string recipe_id = 1; int32 servings = 2; double scale = 3;
    repeated mise.recipes.v1.Ingredient ingredients = 4;   // scaled by `scale`; quantity-less lines unchanged
    repeated CookStep steps = 5; RoastPlan roast = 6;      // roast: set when the recipe links a guide
    google.protobuf.Timestamp start_time = 7; google.protobuf.Timestamp serve_time = 8; int32 total_minutes = 9;
    int32 weight_grams = 10; Doneness doneness = 11; }     // 12+ left for phase 5
  message CookStep { int32 number = 1; string text = 2; mise.recipes.v1.StepTiming timing = 3;
    int32 minutes = 4;                 // worked-out timer length; 0 = no timer
    google.protobuf.Timestamp start_time = 5;
    string timing_note = 6; }          // "22 min per kg × 2.6 kg + 20 min"; "" for fixed/none; 7+ left for phase 5
  ```
- Produces (C#):
  ```csharp
  public sealed record CookPlanInput(Recipe Recipe, RoastProfile? Profile, int Servings, int WeightGrams, Doneness Doneness,
      DateTimeOffset? ServeTime, DateTimeOffset? StartTime, DateTimeOffset Now);
  public static class CookPlanner
  {
      public static bool NeedsWeight(Recipe recipe);                        // roast_profile_id set, or any PER_KG / ROAST_GUIDE step
      public static Dictionary<string, string> Validate(CookPlanInput input); // keys servings, weight_grams, doneness, serve_time
      public static CookPlan Plan(CookPlanInput input);                     // assumes Validate passed
  }
  ```
  Validation messages: `servings` "Servings must be between 1 and 100."; `weight_grams` "Weigh it between 0.1 and 15 kg." (missing when needed, or out of range); `doneness` reuses `CookingGrpcService`'s "This guide covers …" text; `serve_time` "Give a serve time or a start time, not both." The handler maps these to INVALID_ARGUMENT field violations as `PlanRoast` does. A missing recipe is NOT_FOUND. Rounding is `MidpointRounding.AwayFromZero`, as `RoastCalculator`. ROAST_GUIDE stage lengths: BENCH = `profile.BenchMinutes`, OVEN = `plan.OvenMinutes`, REST = `profile.RestMinutes`. The pinned start of each stage is the BENCH step's, the INITIAL step's (or ROAST's when there is no initial stage), and the REST step's. A ROAST_GUIDE step with no profile is untimed. The algorithm is Call 3.
- `MiseApiClient.GetCookPlanAsync(string recipeId, int servings, int weightGrams, Doneness doneness, DateTimeOffset? serveTime, DateTimeOffset? startTime, CancellationToken ct = default) -> Task<CookPlan>` (query string as `PlanRoastAsync` builds it; timestamps as RFC 3339 UTC).

- [x] **Step 1: Proto.** Add the RPC and messages with full comments, including the phase 5 notes; `buf lint`; `buf breaking`.

- [x] **Step 2: Write the failing unit tests.** Fixtures: **bolognese**, the SCREENS-SPEC sample (serves 4, prep 20 + cook 60, 9 steps, FIXED 8/8/45/10 on steps 3/4/6/7, ingredients "500 g beef mince", "400 g spaghetti", "parmesan, to serve"). **Rib eye**: profile oven 180, bench 60, initial 20 "220°C to brown", rest 20, medium rare 22 min/kg probe 54; recipe 7 steps as `m-recipe-roast`: 1 ROAST_GUIDE BENCH, 2–3 none, 4 ROAST_GUIDE OVEN, 5 FIXED 50, 6 ROAST_GUIDE REST, 7 none; prep and cook 0. Times are in +10:00.

```csharp
[Fact] public void Bolognese_works_back_from_6_30_and_starts_at_prep_plus_cook();
    // serve 18:30 → step 7 18:20, 6 17:35, 5 17:35, 4 17:27, 3 17:19; steps 1–2 at plan start 17:10; StartTime 17:10; TotalMinutes 80
[Fact] public void Without_prep_and_cook_times_the_plan_starts_at_the_first_step(); // prep=cook=0 → StartTime 17:19
[Fact] public void Ingredients_scale_by_servings();       // servings 5 → Scale 1.25; mince 625, spaghetti 500; parmesan has no quantity
[Fact] public void Rib_eye_sample_matches_the_render();   // 2.6 kg, medium rare, serve 18:30 → roast oven 77 min; step 1 15:53 (60), step 4 16:53 (77), step 6 18:10 (20), step 5 17:20 (50, beside the beef), step 7 18:30; StartTime 15:53
[Fact] public void Per_kg_steps_use_the_weight();         // PER_KG 22 + 20 at 2.6 kg → Minutes 77, TimingNote "22 min per kg × 2.6 kg + 20 min"; plus 0 → note "22 min per kg × 2.6 kg"
[Fact] public void Start_now_works_forward();             // StartTime 15:00, no serve → ServeTime = 15:00 + lead (bolognese: 16:20)
[Fact] public void A_guide_without_roast_guide_steps_still_gets_a_roast_plan(); // today's recipes: no rules + profile → Roast set, steps all untimed at plan start
[Fact] public void Roast_guide_steps_without_a_guide_are_untimed();
[Fact] public void Weight_is_required_only_when_needed(); // bolognese 0 g → valid; rib eye 0 g → weight_grams; 16000 → weight_grams
[Fact] public void Serve_and_start_time_together_are_refused();
```

- [x] **Step 3: Run to fail** (`--filter "FullyQualifiedName~CookPlanner"`), implement `CookPlanner`, PASS. Change `DonenessName` to "Medium rare" and "Medium well", and fix `RoastCalculatorTests` if it asserts them.

- [x] **Step 4: Handler and client.** `GetCookPlan` loads the recipe with steps and ingredients (`AsSplitQuery`) plus the profile with timings, and maps them to contracts using the existing mapping. `Now` comes from the injected `TimeProvider`.

- [x] **Step 5: Integration tests**

```csharp
// CookPlanApiTests
[Fact] A_child_gets_a_cook_plan();                  // parent creates bolognese (method with FIXED 8/8/45/10); child GET /v1/recipes/{id}/cook-plan?servings=5&serveTime=2026-12-20T08:30:00Z → 200, scale 1.25, steps[6].startTime "2026-12-20T08:20:00Z"
[Fact] A_roast_recipe_needs_a_weight();             // seeded rib eye profile linked, no weightGrams → 400 field "weight_grams"; weightGrams=3000&doneness=DONENESS_RARE → roast.ovenMinutes 90
[Fact] Start_now_starts_about_now();                // no times → startTime within 2 minutes of the test's UtcNow
[Fact] An_unknown_recipe_is_404();
```
PASS.

- [x] **Step 6: Build, verdicts, commit.** `buf lint`, `buf breaking`; `scripts/test.sh unit`, `scripts/test.sh integration`. `git commit -m "Cook plans: scaled ingredients and step times worked back from the serve time"` (+ trailer).

**Notes (Task 2, as built)**
- Code commit `3d042a9`. `dotnet build Mise.slnx` 0 warnings, 0 errors; `buf lint` clean; `buf breaking` clean against a `git archive main buf.yaml proto` export.
- Verdicts (`scripts/test.sh`, run on the committed tree): unit launch `1282754091870118156`, integration launch `2114096974249634740`, both `meridian.git.sut-sha: 3d042a959a81b0a8e6aa42abddaa38981ff937408c97e40a95e456f34a47febc`, both `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green: the `CookPlanner` unit tests were red (no `CookPlanInput`) then green. The integration tests were written after the handler, so they were only seen green.
- **Correction to the plan:** `NeedsWeight` is "links a roast guide, or has a PER_KG step". A ROAST_GUIDE step counts only through the guide. Without a guide those steps are untimed (Review Focus 1), so asking for a weight there would be pointless.
- A BENCH stage step on a guide with no bench time lasts 0 minutes and is pinned to the oven going in. A ROAST_GUIDE OVEN step also gets a `timing_note` ("22 min per kg × 2.6 kg + 20 min", the plus being the guide's first stage). The proto comment says so.
- The "This guide covers …" doneness text moved into `CookPlanner.DonenessError`, which `PlanRoast` now calls too.
- A serve time already past is not moved to tomorrow here. The API takes the times as given; Task 5's `StartCookingQuery` does the "past means tomorrow" step (Call 4).
- Tests beyond the plan: `Servings_default_to_the_recipes`, `With_neither_time_it_starts_now`, `Servings_out_of_range_are_refused`, `A_doneness_the_guide_lacks_is_refused`, `Doneness_names_follow_the_renders`; `CookPlanApiTests.Serve_and_start_time_together_are_400`, `…Signed_out_is_401`. `RoastCalculatorTests` never asserted the hyphenated names; `KitchenJourneyTests` now expects "Medium rare" (e2e tier not run in this task).

---

### Task 3: The recipe editor's steps and their timers

**Files:**
- Modify: `Web/RecipeForm.cs`, `Web/Components/Pages/RecipeEdit.razor` (replace the Method textarea), `Web/Components/Ui/Icons.cs` (+ `ChevronUp` `<path d="M6 15l6-6 6 6"/>`, `ChevronDown` `<path d="M6 9l6 6 6-6"/>`), `wwwroot/css/mise.css`, `wwwroot/js/panel.js`
- Create: `Web/StepTimingText.cs`, `Web/Components/Recipes/StepsEditor.razor`, `Web/Components/Recipes/RulePicker.razor`
- Test: `tests/Mise.UnitTests/Web/RecipeFormTests.cs`, `Web/StepTimingTextTests.cs`, `Ui/RecipeComponentTests.cs`; `tests/Mise.EndToEndTests/StepEditorJourneyTests.cs`

**Interfaces:**
- Consumes: `Recipe.method`, `StepTiming` (Task 1).
- Produces (C#):
  ```csharp
  public sealed class StepRow { public string Text { get; set; } = ""; public StepTimingKind Rule { get; set; } = StepTimingKind.None;
      public int? Minutes { get; set; } public double? MinutesPerKg { get; set; } public int? PlusMinutes { get; set; }
      public RoastStage Stage { get; set; } = RoastStage.Oven; }
  // RecipeForm: StepsText removed; + List<StepRow> Steps (From() always ends with one blank row); + string? Command
  public bool ApplyCommand();            // "add" | "up:{i}" | "down:{i}" | "delete:{i}" (0-based); true when it was a command; clears Command
  // From(Recipe) uses method, else steps as NONE rows; ToRecipe emits method (blank-text rows dropped, unused fields zeroed)
  public static class StepTimingText
  {
      public static string? Pill(StepTiming timing, RoastProfile? profile, bool hasGuide); // null for none; "8 min"; "1 h 5 min"; "22 min per kg + 20 min"; "22 min per kg";
                                                                                         // "Roast guide"; "Roast guide · bench 60 min"; "Roast guide · rest 20 min"; no guide → "Roast guide (none chosen)"
      public static string AriaLabel(int number, StepTiming timing, RoastProfile? profile, bool hasGuide); // "Step 6 timer: 45 min"; "Step 1 timer: none"
  }
  ```
- Markup contract (later tasks and e2e rely on it): `<section id="steps-editor" class="steps-editor">` contains an `<ol>`. Each row is `li.steps-editor__row` with `.method__num` and a text input named by Blazor binding (`Form.Steps[i].Text`, id `step-{n}`, label "Step {n}"). Each row also has a `RulePicker`: `details.rule-picker > summary` holds `span.rule` with the pill or "Add timer", and has `aria-label` from `AriaLabel`. Its body is an `h3` "Step {n} timer", the step text in muted small type, a `.segmented.segmented--radios` radio group "Timer rule" (None, Fixed, Per kg, Roast guide), a Minutes `InputStepper` (hint "A {m} min timer starts when the cook reaches this step."), Minutes per kg + Extra minutes inputs, a Roast guide stage select (Bench / In the oven / Resting), and `button[type=button][data-close-details]` "Set timer". The row also has buttons "Move step {n} up", "Move step {n} down" and "Delete step {n}" (`IconButton`, `name="Form.Command"`, value per `ApplyCommand`). Below the list are the text `Timer rules: None; Fixed (a set number of minutes); Per kg (minutes per kg plus extra, from the weight entered at Start cooking); Roast guide (the recipe's roast guide works out every stage).` and "Add a step" (`name="Form.Command" value="add"`). Each command button carries `hx-post="" hx-include="closest form" hx-select="#steps-editor" hx-target="#steps-editor" hx-swap="outerHTML"`.
- `RecipeEdit.razor` switches the `EditForm` to `OnSubmit`. When `Form.ApplyCommand()` returns true, it re-renders without saving or validating. Otherwise it runs `editContext.Validate()` and then the existing save path. A server `method` error renders as an `Alert` at the top of `#steps-editor`. The section header is "Steps" with the hint "Tap a timer to change it" (phone) / "Use the arrows to reorder" (desktop).
- CSS: `.rule-picker` (summary reset; `[open]` body is a fixed bottom sheet below 64rem and an absolutely positioned card under the pill at 64rem and up), with fields shown via `.rule-picker:has(input[value=Fixed]:checked) .rule-picker__fixed` etc. Also `.steps-editor__row` and `.rule--muted`. `panel.js`: a click on `[data-close-details]` removes `open` from the closest `details`.

- [x] **Step 1: Write the failing unit tests**

```csharp
// StepTimingTextTests
[Fact] public void Pills_read_as_the_renders_do();   // FIXED 8 → "8 min"; FIXED 65 → "1 h 5 min"; PER_KG 22/20 → "22 min per kg + 20 min"; PER_KG 22/0 → "22 min per kg";
                                                     // ROAST_GUIDE OVEN → "Roast guide"; BENCH (bench 60) → "Roast guide · bench 60 min"; REST (rest 20) → "Roast guide · rest 20 min"; NONE → null
[Fact] public void A_roast_guide_step_without_a_guide_says_so(); // hasGuide false → "Roast guide (none chosen)"
[Fact] public void Aria_labels_name_the_step();      // (6, FIXED 45) → "Step 6 timer: 45 min"; (1, NONE) → "Step 1 timer: none"
// RecipeFormTests
[Fact] public void Moving_a_step_moves_its_timer();  // rows [A none, B FIXED 8]; "up:1" → [B FIXED 8, A none]; "down:0" back
[Fact] public void Deleting_the_last_step_leaves_a_blank_row();
[Fact] public void Blank_rows_are_not_saved();       // [A, "", "  "] → ToRecipe.Method.Count 1
[Fact] public void Add_appends_a_blank_row();
[Fact] public void Unknown_or_out_of_range_commands_change_nothing(); // "up:0", "delete:9", "drop" → rows unchanged, still true for the known verbs, false for "drop"
[Fact] public void From_a_recipe_without_method_reads_its_steps();   // imported draft: steps ["a","b"] → 2 NONE rows + 1 blank
// RecipeComponentTests (StepsEditor rendered with a Form of 2 rows)
[Fact] public void Each_row_has_text_rule_and_move_buttons();  // input#step-1; summary[aria-label="Step 1 timer: none"] .rule "Add timer"; button[name="Form.Command"][value="up:1"] aria-label "Move step 2 up"
[Fact] public void The_rule_radios_mark_the_current_rule();    // row FIXED 8 → input[type=radio][value=Fixed][checked]; summary .rule "8 min"
```

- [x] **Step 2: Run to fail** (`--filter "FullyQualifiedName~StepTimingText|FullyQualifiedName~RecipeForm|FullyQualifiedName~RecipeComponent"`), implement `StepTimingText`, `RecipeForm` changes, `StepsEditor`, `RulePicker`, CSS, icons and `panel.js`. PASS. If Blazor's `InputRadioGroup` cannot bind an enum inside the `for` loop, use plain `<input type="radio" name="Form.Steps[i].Rule">` with values from the enum names, and say so in the notes.

- [x] **Step 3: Wire `RecipeEdit.razor`** (OnSubmit, commands, error alert). Check by hand that an imported draft still fills the rows.

- [x] **Step 4: E2E tests**

```csharp
// StepEditorJourneyTests (parent)
[Fact] Timers_are_set_and_saved_without_javascript();  // javaScript:false; /recipes/new; title; #step-1 "Soften the onion"; open summary "Step 1 timer: none"; check "Fixed"; minutes 8;
                                                       // click "Add a step" → URL /recipes/new, #step-1 still "Soften the onion", #step-2 present; fill "Simmer"; Save → recipe page shows ".rule" "8 min" on step 1
[Fact] Add_and_move_swap_in_place_with_htmx();         // JS on; edit an existing 2-step recipe; type a new title (not saved); click "Add a step" → 3 rows, title input still holds the typed text (not reloaded);
                                                       // click "Move step 2 up" → row 1 text is the old step 2, its timer pill moved with it
[Fact] A_timer_without_minutes_is_refused_and_the_rows_are_kept(); // no-JS; step 3 Fixed, minutes blank → Save → alert "Step 3: give the timer 1 to 1440 minutes.", all 3 texts present, title kept
[Fact] A_child_cannot_open_the_editor();               // child → /recipes/{id}/edit → Denied (existing policy, pinned)
```

- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Recipe editor: steps as rows with a timer rule each"` (+ trailer).

**Notes (Task 3, as built)**
- Code commit `31bfe60`. `dotnet build Mise.slnx` 0 warnings, 0 errors. No proto change, so `buf` was not re-run.
- Verdicts (`scripts/test.sh`, run on the committed tree): unit launch `587952767027512883`, e2e launch `4275800674217117319`, both `meridian.git.sut-sha: 31bfe60999b6e93e1cc07ac72cb923227ea1d42c14bbfaf17dcd0c66463a6ca8`, both `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green: the unit tests were red (no `StepRow`, no `Recipes` components) then green. The e2e tests were written after the editor, so they were only seen green.
- **Correction to the plan:** `Timers_are_set_and_saved_without_javascript` checks the saved timer by reopening the editor (`.rule` "8 min" on step 1), not on the recipe page: the recipe page's pills are Task 4's `MethodList`. Task 4's `The_recipe_page_shows_timers_and_start_cooking` covers the page.
- Every field is a plain input (`name="Form.Steps[i].Text"`, `.Rule`, `.Minutes`, `.MinutesPerKg`, `.PlusMinutes`, `.Stage`), not `InputText`/`InputRadioGroup`. That keeps `StepsEditor` renderable without an `EditContext` (component tests) and sidesteps enum binding in the loop. Rule radio values are the C# enum names (`None`, `Fixed`, `PerKg`, `RoastGuide`), which the CSS `:has()` selectors use.
- `RecipeForm.New()` gives a new recipe its one blank row; the `Steps` initialiser is empty so form binding never doubles it. `ToRecipe` sends only `method`; the API fills the `steps` mirror.
- Command buttons carry `formnovalidate`, so "Add a step" works before the title is typed. The page's `SubmitAsync` runs `EditContext.ValidateAsync()` (`Validate()` is obsolete in .NET 11, and warnings are errors).
- Hint copy picks "An" for 8, 11 and 18 ("An 8 min timer starts when the cook reaches this step."); a blank minutes field reads "The timer starts when the cook reaches this step." The Per kg fields carry "Worked out from the weight entered at Start cooking." The stage select's hint says to choose a roast guide when the recipe has none.
- On phone the open timer sheet gets a scrim from `summary::before`. Tapping it toggles the details shut, with or without JS. `panel.js` also closes any other open timer when one opens.
- `RecipeJourneyTests` and the `LayoutSweepTests` fixture fill steps through a new `StepsUi.FillAsync` helper (the `#steps` textarea is gone).
- An imported draft filling the rows is pinned by `RecipeFormTests.From_a_recipe_without_method_reads_its_steps`. It was not checked by hand: the import fetch refuses loopback addresses (`SafeHttp`), so there is no local page to import from.
- **Already failing:** `RecipeJourneyTests.A_parent_adds_a_recipe_and_scales_it` fails at HEAD `74870e9` too, when run alone with filtered `dotnet test` (a local diagnostic, not a verdict). The recipe page shows "½ cup", not "2 cup". That looks like phase 3's who's-eating scaling following the household. Not changed here.

---

### Task 4: The recipe page: rule pills, Start cooking and Add to plan

**Files:**
- Modify: `Web/Components/Pages/RecipeView.razor` (remove the `.prep-card`), `wwwroot/css/mise.css`
- Create: `Web/Components/Recipes/MethodList.razor`
- Test: `tests/Mise.UnitTests/Ui/RecipeComponentTests.cs` (+), `tests/Mise.EndToEndTests/RecipeJourneyTests.cs` (+)

**Interfaces:**
- Consumes: `StepTimingText.Pill` (Task 3); `Recipe.method` (Task 1).
- Produces: `MethodList` (`[Parameter] IReadOnlyList<RecipeStep> Steps`, `RoastProfile? Profile`, `bool HasGuide`). It renders a header "Method" plus muted "{n} steps" ("1 step"; desktop adds " · timers start in cook mode"), then `ol.method > li.method__step` with `.method__num`, the text, and `span.rule` (timer icon + pill; `.rule--muted` for "none chosen"). Empty → "No method written down."
- Recipe page per `m-recipe` / `m-recipe-roast` / `d-recipe`:
  - A roast recipe shows a `card--plain` "Roast guide" summary card: Magnet, the guide name, "Change" (parents → edit). Its three stats are "Start" `{initial °C}` "for {n} min" (only with an initial stage), "Then" `{oven} °C` "{mpk} min per kg" (the default doneness), and "Rest" `{n} min` "loosely covered". Under it is an info alert: "Times depend on the weight you enter when you start."
  - Phone: an `.actionbar.only-phone` with "Add to plan" (secondary, parents only) and "Start cooking" (primary, lg, Play icon). "Start cooking" is `<a href="/recipes/{id}/prep" data-panel hx-get="/recipes/{id}/_prep" hx-target="#panel-host" hx-swap="innerHTML">`. The page gets `<div id="panel-host"></div>`. Both attributes are written now, and the fragment arrives in Task 5. Until then the link navigates.
  - Desktop: a `d-aside.only-desktop` "Cook it" outline card ("Pick who's eating, the servings and a serve time, then cook step by step together." + the same Start cooking link, block), and for parents an "Add to plan" card: a GET form to `/plan/{this week}/add` with `kind=cook`, `pick={id}`, a Day select (`date`, the 7 days of this week, "Sat 19" format, today selected) and a Meal select (`slot` 1–3, Dinner selected), and the button "Plan it". The phone "Add to plan" links to `/plan/{week}/add?kind=cook&pick={id}`. Check `AddMealChoices.KindName` for the exact `kind` value and use it.
  - The render's "Last cooked" / freezer history card is left out: it has no data behind it yet.

- [x] **Step 1: Write the failing component tests**

```csharp
[Fact] public void The_method_shows_rule_pills_and_a_step_count(); // bolognese method → ".t-small" "9 steps"; li:nth-child(6) .rule "45 min"; li:nth-child(1) has no .rule
[Fact] public void Roast_guide_pills_name_their_stage();            // rib eye method + profile → step 1 "Roast guide · bench 60 min"; step 6 "Roast guide · rest 20 min"
[Fact] public void A_missing_guide_is_muted();                      // HasGuide false → .rule.rule--muted "Roast guide (none chosen)"
```

- [x] **Step 2: Run to fail, implement `MethodList`, rebuild the recipe page, PASS.**

- [x] **Step 3: E2E** (add to `RecipeJourneyTests`):

```csharp
[Fact] The_recipe_page_shows_timers_and_start_cooking();   // parent creates a recipe with a FIXED 8 step (API helper or editor) → page shows ".rule" "8 min"; phone viewport: ".actionbar a" "Start cooking" href "/recipes/{id}/prep"
[Fact] Add_to_plan_from_the_recipe_works_without_javascript(); // desktop, no-JS; pick tomorrow + Dinner; "Plan it" → add panel open with the recipe picked; submit "Plan …" → plan shows the title tomorrow
```
Update any existing e2e that used `.prep-card` on the recipe page; `KitchenJourneyTests` is rewritten in Task 6. Until then, change its first step to `GotoAsync("/recipes/{id}/prep")`.

- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Recipe page: timer pills, roast guide card, Start cooking and Add to plan"` (+ trailer).

**Notes (Task 4, as built)**
- Code commit `88844dd`. `dotnet build Mise.slnx` 0 warnings, 0 errors. No proto change, so `buf` was not re-run.
- Verdicts (`scripts/test.sh`, run on the committed tree): unit launch `2644533355749422800`, e2e launch `2263085244588199899`, both `meridian.git.sut-sha: 88844dd17dc292d938b43a5a2ebe351126978a3c779eb76153094db15f0de312`, both `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green: the component tests were red (no `MethodList`, `RoastGuideCard`, `AddToPlanCard`) then green. The e2e tests were written after the page, so they were only seen green. A filtered local e2e diagnostic still shows `RecipeJourneyTests.A_parent_adds_a_recipe_and_scales_it` failing as noted under Task 3 (not a verdict; not changed here).
- **Corrections to the plan:**
  - `kind` is `recipe` (`AddMealChoices.KindName(MealKind.Recipe)`), not `cook`, and `pick` is `r:{id}` (`AddMealChoices.Apply`). The form and the phone link also send `q={title}`, so the recipe is among the panel's rows however many recipes there are (the panel lists at most 200).
  - "Start cooking" uses the Flame icon, as `m-recipe`, `m-recipe-roast` and `d-recipe` draw it, not Play.
  - Until Task 5's `/recipes/{id}/_prep` fragment exists, an htmx GET to it fails, and htmx would leave the click doing nothing. `panel.js` now follows a `data-panel` link's `href` when its fragment answers an error status or doesn't answer (`htmx:responseError` / `htmx:sendError`). That keeps the link working now, and it is a general fallback afterwards.
  - The roast guide stores no first-stage temperature, so "Start" reads it from the front of `initial_note` ("220°C to brown" → "220 °C"; `RoastGuideText.FirstStageHeat`; a note without one is shown as written). "Then" uses the guide's first timing, the start sheet's default doneness. A guide with no first stage shows only "Then" and "Rest". "Change" (to the recipe editor) is shown to parents only.
- New pieces: `Recipes/RoastGuideCard.razor`, `Recipes/AddToPlanCard.razor` (with `AddToPlanCard.Href` for the phone link) and `Web/RoastGuideText.cs`, alongside `MethodList`. The step count is two spans (`.only-phone` "9 steps", `.only-desktop` "9 steps · timers start in cook mode"). The list keeps the `steps` class next to `method`, which older e2e tests select. CSS: `.recipe` (column gap), `.section-head`, `.method__body`, `.roast-guide__stats`, `.actionbar > .btn` widths, `.add-to-plan__fields`, and `.recipe-page` (main + 300 px sticky aside from 64rem; ingredients | method become two columns only from 80rem, so the aside leaves room).
- Tests beyond the plan: `RecipeComponentTests.One_step_is_one_step_and_none_says_so`, `…The_roast_guide_card_shows_its_three_stages`, `…A_guide_without_a_first_stage_has_two_stats_and_no_change_link_for_children`, `…Add_to_plan_offers_this_weeks_days_and_dinner`; `RoastGuideTextTests`. The phone e2e also clicks "Start cooking" and lands on `/recipes/{id}/prep`. The no-JS e2e picks tomorrow, or today when tomorrow is next week (the card offers this week's days), and removes the meal afterwards. `KitchenJourneyTests`' roast test now opens `/recipes/{id}/prep` directly.

---

### Task 5: The start sheet with a live preview

**Files:**
- Create: `Web/StartCookingModel.cs`, `Web/CookPlanText.cs`, `Web/Components/Cooking/StartCookingPanel.razor`, `Cooking/StartCookingPreview.razor`, `Cooking/CookTimeline.razor`
- Modify: `Web/Components/Pages/RecipePrep.razor` (the sheet form; the timeline form comes in Task 6), `Web/WebEndpoints.cs`, `wwwroot/css/mise.css` (`.panel--wide`, `.cook-timeline`)
- Delete: `Web/Components/Partials/StartPrepping.razor`
- Test: `tests/Mise.UnitTests/Web/StartCookingQueryTests.cs`, `Web/CookPlanTextTests.cs`, `Ui/CookingComponentTests.cs`; `tests/Mise.EndToEndTests/StartCookingJourneyTests.cs`

**Interfaces:**
- Consumes: `MiseApiClient.GetCookPlanAsync`, `CookPlanner.NeedsWeight` (call the same rule client-side through a small `StartCookingModel.NeedsWeight(Recipe)` that delegates to it), `RecipeEatersQuery`, `HomeText.Serves`, `PeopleText.Portion`, `PersonCheck`, `InputStepper`, `Overlay` (Panel).
- Produces (C#):
  ```csharp
  public sealed record StartCookingQuery   // bound with [AsParameters] / [SupplyParameterFromQuery]; names are the query keys
  { string[]? Eater; bool? EatersPosted; int? Servings; string? Kg; string? Doneness; string? When /* "at"|"now" */;
    string? Serve /* "HH:mm" */; string? Started /* ISO UTC */; int? Start /* 1 = open the timeline */; }
  public sealed record CookRequest(int Servings, int WeightGrams, Doneness Doneness, DateTimeOffset? ServeTime, DateTimeOffset? StartTime, bool ServeTomorrow);
  public sealed record StartCookingModel(Recipe Recipe, RoastProfile? Profile, IReadOnlyList<Person> People, IReadOnlyList<string> Eating,
      int AutoServings, int Servings, bool ServingsOverridden, string KgText, Doneness Doneness, string When, string Serve,
      CookPlan? Plan, IReadOnlyDictionary<string, string> Errors, bool NeedsWeight, string? PinStarted)
  {
      public static (CookRequest? Request, Dictionary<string, string> Errors, string? PinStarted) Resolve(StartCookingQuery q, Recipe recipe,
          RoastProfile? profile, IReadOnlyList<Person> people, DateTimeOffset now, TimeZoneInfo zone); // pure
      public static Task<StartCookingModel?> LoadAsync(MiseApiClient api, string recipeId, StartCookingQuery q, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct);
      public static Doneness DefaultDoneness(RoastProfile profile);        // medium rare, else medium, else first (moved from StartPrepping)
      public string Url(bool start, string path = "prep");                 // the same choices as a query string; path "prep" | "_prep" | "_prep-preview"
  }
  public sealed record TimelineRow(string Time, string Title, string Sub, DateTimeOffset Start, int Minutes);
  public static class CookPlanText
  {
      public static string Clock(DateTimeOffset t, TimeZoneInfo zone);                 // "6:30 pm"
      public static string Scale(CookPlan plan);                                       // "Ingredients scaled ×1.25" | "Ingredients as written"; ×2.25, ×0.5, trailing zeros trimmed
      public static string Summary(CookPlan plan, TimeZoneInfo zone, DateOnly today);  // "Start 5:10 pm · eat 6:30 pm"; another day → "eat 6:30 pm tomorrow"
      public static string? LateWarning(CookPlan plan, DateTimeOffset now, TimeZoneInfo zone); // start < now − 1 min → "Too late to eat at 6:30 pm: it needs 2 h 37 min."
      public static string DonenessHint(RoastProfile p, Doneness d);                  // "Probe 54 °C in the centre for medium rare"
      public static IReadOnlyList<TimelineRow> Rows(CookPlan plan, RoastProfile? profile, TimeZoneInfo zone);
  }
  ```
  - `Resolve` rules. `Eating`: with `EatersPosted` it is `Eater` ∩ people; otherwise everyone. Servings: `Servings` 1–100 wins, else `RecipeEatersQuery.Serves`. Weight: parse `Kg` after trimming a trailing "kg" and turning "," into "."; invariant culture; grams = round(kg × 1000); outside 100–15000 or unparsable → `kg` "Weigh it between 0.1 and 15 kg.". Missing when needed → no request and no error (the sheet's first view). When: `"now"`, or `"at"` with `Serve`. The default is `"at"` 18:30 when it is before 18:30 locally, else `"now"`. A serve time ≤ now is tomorrow (`ServeTomorrow`). `now` without a valid `Started` sets `PinStarted` = now (UTC, `yyyy-MM-dd'T'HH:mm:ss'Z'`), and the page redirects to `Url` with it, as today, but only when `Start == 1`. The preview just uses now.
  - `Rows`. With a roast plan, the roast rows come first:
    - BENCH: "Out of the fridge" / "Bench {n} min, covered".
    - PREHEAT: "Turn the oven on to {t}" / "{20} min to heat".
    - INITIAL: "Into the oven at {t}" / "{n} min" + (" · {note}" when the note is not just a temperature).
    - ROAST: "Turn down to {oven} °C", or "Into the oven at {oven} °C" without an initial stage / "{Time.Format(n)} ({mpk} min per kg × {kg} kg)".
    - REST: "Out to rest" / "Probe {c} °C in the centre".
    - SERVE: "Carve and serve" / "Rest {n} min under foil".
    Then every timed non-ROAST_GUIDE step (title = step text, sub = pill or timing note), sorted by start. Without a roast plan: a "Start" row (sub = step 1's text), the timed steps, and a "Serve" row. Temperatures come from `{c} °C`; the initial temperature uses `RoastCalculator`'s regex on the note, falling back to the oven temperature.
- `StartCookingPanel` (`Overlay Kind=Panel Id="start-panel"`, class `panel--wide`, title "Start cooking", subtitle "{title} · base recipe serves {n}") wraps a GET form to `/recipes/{id}/prep`. The form has `hx-get="/recipes/{id}/_prep-preview" hx-trigger="change, input changed delay:500ms from:#kg" hx-target="#prep-preview" hx-swap="outerHTML"`, so a submit still navigates. Its contents:
  - "Who's eating" (`PersonCheck`, Sub = portion "1"/"¾"/"½", hidden `eaters_posted=1`; omitted with no people).
  - "Servings" (`InputStepper`, placeholder = auto; hint "{3¼} portions round up to {4}.", plus " You changed it to {5}." and a ghost link "Reset to {4}" when overridden).
  - When `NeedsWeight`: "Weight" (input `#kg`, `inputmode=decimal`, unit "kg", hint "From the label on the meat", the error under it).
  - With a profile: "Doneness" (`.segmented--radios` over the profile's timings, hint `DonenessHint`).
  - "When" (`.segmented--radios` "Eat at a set time" / "Start now"; "Serve at" `input[type=time]#serve`, shown via `:has()` when "at" is checked).
  - `StartCookingPreview`.
  - "Update the times" (`button.btn--ghost`, a plain submit, no `start`), "Cancel" (`form method=dialog`), and "Start cooking" (`button name="start" value="1"`, primary lg, Play icon).
- `StartCookingPreview` (`<section id="prep-preview" aria-live="polite">`):
  - An info alert: `<b>{Scale}</b>` and `<br>{Summary}`, or the late warning (alert warning) with a link "Start now instead" (`Url` with `when=now`).
  - With a roast plan, a `card--plain` "Your timeline" with a `.rule` naming the guide, a `CookTimeline` of `Rows`, and the hint "Change the weight and every time updates." (desktop: "Oven time {n} min: …" as `d-start-cooking`).
  - Without a weight yet: the muted text "Enter the weight to see the timeline.".
- `CookTimeline` (`[Parameter] IReadOnlyList<TimelineRow> Rows`, `DateTimeOffset? Now`, `bool Live`) renders `ol.list.list--divided.cook-timeline > li.row`, each with `span.t-num` time and `.row__body` title/sub. With `Now` it marks `row--done` for rows whose end is past (with a `check--on` "Done" icon) and `row--selected` plus `chip--accent` "Next" for the first row starting after now. `Live` adds `data-start` (ISO) and `data-minutes` per row (used in Task 6).
- Endpoints: `GET /recipes/{id}/_prep` → `StartCookingPanel` (Open false); `GET /recipes/{id}/_prep-preview` → `StartCookingPreview`; 404 when the recipe is missing. `RecipePrep.razor` without `start=1` renders an `m-header` (back to the recipe, the title) plus `<div id="panel-host"><StartCookingPanel Open="true"/></div>`. A recipe that isn't found shows the existing EmptyState "Recipe not found".

- [x] **Step 1: Write the failing unit tests**

```csharp
// StartCookingQueryTests (people: Mum 1, Dad 1, Ella 0.75, Sam 0.5; zone Australia/Brisbane; now 2026-12-20 14:00 local)
[Fact] public void Everyone_eats_by_default_and_servings_follow_portions(); // → Eating 4, AutoServings 4, request Servings 4
[Fact] public void A_typed_serving_wins();                                 // Servings 5 → 5, ServingsOverridden
[Fact] public void Nobody_ticked_is_nobody_not_everyone();                 // EatersPosted, Eater [] → Eating 0, Servings = recipe's
[Fact] public void Weight_accepts_a_comma_and_a_unit();                    // "2,6" → 2600; "2.6 kg" → 2600; " 2.6KG " → 2600
[Fact] public void An_out_of_range_weight_is_a_field_error();              // "0", "40", "abc" → Errors["kg"] "Weigh it between 0.1 and 15 kg.", Request null
[Fact] public void A_serve_time_already_gone_is_tomorrow();                // now 21:00, Serve "18:30" → ServeTime 2026-12-21 18:30 local, ServeTomorrow
[Fact] public void The_default_is_6_30_until_it_has_passed();              // now 14:00 → When "at", Serve "18:30"; now 19:00 → When "now"
[Fact] public void Start_now_pins_the_start_only_when_starting();          // When now, Start 1, no Started → PinStarted set; Start null → PinStarted null, StartTime = now
// CookPlanTextTests
[Fact] public void The_summary_reads_start_and_eat();                      // "Start 5:10 pm · eat 6:30 pm"; serve tomorrow → "… · eat 6:30 pm tomorrow"
[Fact] public void Scale_is_trimmed();                                     // 1.25 → "Ingredients scaled ×1.25"; 2.25; 1 → "Ingredients as written"
[Fact] public void A_start_before_now_warns();                             // start 15:53, now 17:45, serve 18:30, total 157 → "Too late to eat at 6:30 pm: it needs 2 h 37 min."
[Fact] public void Roast_rows_read_as_the_render();                        // rib eye 2.6 kg plan → rows: "3:53 pm" "Out of the fridge" "Bench 60 min, covered"; …; "5:13 pm" "Turn down to 180 °C" "57 min (22 min per kg × 2.6 kg)";
                                                                           // "6:10 pm" "Out to rest" "Probe 54 °C in the centre"; "6:30 pm" "Carve and serve" "Rest 20 min under foil"; the potatoes step at "5:20 pm"
[Fact] public void A_plain_recipe_gets_start_timed_steps_and_serve();      // bolognese → first "5:10 pm" "Start" "Dice the onion, carrots and celery."; last "6:30 pm" "Serve"
// CookingComponentTests
[Fact] public void The_sheet_asks_for_weight_only_when_needed();           // bolognese model → no #kg; rib eye → #kg with hint "From the label on the meat" and doneness radios incl. "Medium rare"
[Fact] public void The_sheet_starts_with_a_start_submit();                 // button[name=start][value="1"] "Start cooking"; form[method=get][action="/recipes/r1/prep"][hx-get="/recipes/r1/_prep-preview"]
[Fact] public void The_timeline_marks_done_and_next();                     // Now between rows 1 and 2 → li:nth-child(1).row--done, li:nth-child(2).row--selected with "Next"
```

- [x] **Step 2: Run to fail, implement** `StartCookingModel`, `CookPlanText`, the three components, the endpoints, the page and the CSS; delete `StartPrepping`. PASS.

- [x] **Step 3: E2E tests**

```csharp
// StartCookingJourneyTests (parent; a recipe "Roast {tag}" linked to the seeded rib eye guide with steps BENCH / none / OVEN / REST; and "Bolognese {tag}" serves 4 with FIXED steps)
[Fact] The_sheet_opens_over_the_recipe_and_retimes_with_htmx();   // JS; recipe page → "Start cooking" → dialog#start-panel open, URL still /recipes/{id}; fill #kg "3" → #prep-preview contains "Into the oven at 200 °C" and "1 h 30 min (30 min per kg × 3 kg)", URL unchanged (no navigation)
[Fact] The_sheet_works_without_javascript();                      // no-JS; /recipes/{id}/prep; fill #kg "2,6", choose "Rare", serve "18:30"; "Update the times" → page reloads with kg kept and "Your timeline" listed; "Start cooking" → URL has start=1
[Fact] Who_is_eating_scales_the_ingredients();                    // no-JS; bolognese; untick everyone but one person (portion 1) → Update → summary "Ingredients scaled ×0.25"; servings 5 → "×1.25"
[Fact] A_bad_weight_is_shown_on_the_field();                      // no-JS; kg "40" → "Weigh it between 0.1 and 15 kg." and no "Your timeline"
```

- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Start cooking sheet: who's eating, servings, weight, doneness and serve time with a live timeline"` (+ trailer).

**Notes (Task 5, as built)**
- Code commit `dac413c`. `dotnet build Mise.slnx` 0 warnings, 0 errors. No proto change, so `buf` was not re-run.
- Verdicts (`scripts/test.sh`, run on the committed tree): unit launch `2267065081957191221`, `meridian.git.sut-sha: dac413c2ad5b0d4276a33a88993e9b446f6e422068d7b6bf042f658eff12acb9`, `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). E2E launch `3782049704399964056`, same sut-sha, `RESULT: NO VERDICT` (same reason). **No verdict.** Filtered `dotnet test` runs were used only for red/green: the unit tests were red (no `StartCookingQuery`, `StartCookingModel`, `CookPlanText`, `Components.Cooking`) then green; the e2e tests were written after the sheet, so they were only seen green (local diagnostics, not verdicts).
- **Corrections to the plan:**
  - `Resolve` returns a `StartCookingChoices` record (eating, auto/typed servings, kg text, doneness, when, serve, started, needs weight, the `CookRequest` or null, field errors, `PinStarted`) rather than a tuple, so the model and `Url` use the same reading. `StartCookingModel` is `(Recipe, Profile, People, Choices, Plan, Errors, Now, Zone)`.
  - `StartCookingQuery` is a class of strings (plus `int? Start`), bound by `[FromQuery(Name = …)]` / `[SupplyParameterFromQuery(Name = …)]`: a blank stepper sends `servings=` and the hidden field sends `eaters_posted=1`, which `int?`/`bool?` binding would refuse with a 400. Query keys: `eater`, `eaters_posted`, `servings`, `kg`, `doneness`, `when`, `serve`, `started`, `start`.
  - `Url` gained `when:` ("Start now instead") and `resetServings:` ("Reset to 4"). Everyone eating is left out of the address.
  - The INITIAL row's sub follows the render, "20 min to brown" (the note's leading heat dropped); a note not led by its heat reads "20 min · {note}". The PREHEAT row is kept (the plan lists it; the renders don't draw it). All rows, roast and step, are in clock order.
  - The late warning replaces the scale alert only for "Eat at a set time". A serve time that won't parse is the field error "Choose a time to eat, or start now." The servings hint with nobody ticked reads "The recipe serves {n}.".
  - Cancel is `button formmethod="dialog"` (a nested `form method=dialog` is invalid inside the sheet's GET form).
  - The phone header is the existing `PageHeader` (one `h1`, back link on phone), not a bare `m-header`.
  - `start=1` already redirects to pin `started=` (Task 6's rule). Until Task 6, `start=1` shows the earlier roast timeline markup (`.roast-summary`, `.timeline`, old `roast-timer.js` contract) built from `CookPlan.roast`, or for a plain recipe the summary alert and a `CookTimeline` with `Now`. So `KitchenJourneyTests`' roast test only changed its form-filling part (the sheet's `#kg`, "Rare", "Eat at a set time", `#serve`, Start cooking).
- New: `Weeks.Zone(IConfiguration)` (the household zone, used by `LocalDate`, the endpoints and the page). `CookPlanText.OvenLine` for the desktop hint ("Oven time 77 min: 20 min at 220 °C, then 22 min per kg × 2.6 kg at 180 °C."). CSS: `.start-sheet*`, `.panel--wide` (min(56rem, 100vw), form | preview from 64rem), `.cook-timeline`; `.start-prepping` removed.
- Tests beyond the plan: `StartCookingQueryTests.A_blank_or_wild_serving_is_the_automatic_one`, `…Ticked_people_are_the_ones_eating`, `…No_weight_yet_is_no_plan_and_no_error`, `…A_recipe_without_a_weighed_step_ignores_the_weight`, `…Doneness_defaults_to_medium_rare_and_follows_the_choice`, `…A_serve_time_still_to_come_is_today`, `…The_address_keeps_every_choice`; `CookPlanTextTests.The_clock_is_lower_case_in_the_household_zone`, `…The_doneness_hint_names_the_probe_temperature`, `…A_guide_without_a_first_stage_goes_straight_in`, `…The_oven_line_spells_out_the_oven_time`; `CookingComponentTests.The_preview_summarises_the_scale_and_times`, `…A_roast_preview_lists_the_timeline`, `…A_bad_weight_is_shown_on_the_field`. `RecipeJourneyTests.The_recipe_page_shows_timers_and_start_cooking` now expects the sheet to open over the page. `Who_is_eating_scales_the_ingredients` adds its own portion-1 person and uses "Start now" so a late hour can't swap the scale alert for the late warning.

---

### Task 6: The cook timeline after Start (roast and step timelines)

**Files:**
- Create: `Web/Components/Cooking/CookTimelineView.razor`
- Modify: `Web/Components/Pages/RecipePrep.razor` (`start=1`), `wwwroot/js/roast-timer.js` (rewrite to `[data-cook-timeline]`), `wwwroot/css/mise.css`, `tests/Mise.EndToEndTests/KitchenJourneyTests.cs` (rewrite the prep test)
- Test: `tests/Mise.UnitTests/Ui/CookingComponentTests.cs` (+), `tests/Mise.EndToEndTests/StartCookingJourneyTests.cs` (+), `KitchenJourneyTests.cs`

**Interfaces:**
- Consumes: `StartCookingModel` (with `Plan`), `CookPlanText.Rows`/`Clock`/`Scale`, `CookTimeline` (`Live = true`, `Now`).
- Produces: `CookTimelineView` (`[Parameter] StartCookingModel Model`, `DateTimeOffset Now`, `TimeZoneInfo Zone`) per `m-roast-timeline` without the Live chip and `cook-nav` (Call 6):
  - `m-header`: back link "Back to the recipe" and an `h1.t-h3` with the title.
  - `section.timer.timer--running[role=timer][data-cook-timeline]`: label "Next, at {time}", `h2.t-h1` = the next row's title, `span.timer__time` = the countdown (server-rendered "in {Time.Format(m)}"; the script turns it into mm:ss), and the muted next-row sub. With every row past it reads `timer--done` with "Time to eat." and no countdown.
  - Chips: roast → "Probe {c} °C", "{kg} kg · {doneness lower-case}", link "Change weight" (`Model.Url(start:false)`); plain → "Serves {n}", "{Scale}", link "Change".
  - Section "Timeline · serve {time}" with `CookTimeline`; for a plain recipe, the section "Ingredients" (scaled `IngredientList` with `Factor = plan.Scale`) then "Method" (`MethodList` with each step's clock time in a leading `span.t-num`).
  - Info alert "Screen stays on while you cook. Times are a guide: trust the probe." (roast) / "Screen stays on while you cook." (plain).
  - The page title is "Cooking {title} · Mise".
- `roast-timer.js`: for each `[data-cook-timeline]` root, read `li[data-start]`. Each second, update the `.timer` card (next row title, mm:ss or h:mm:ss) and the `row--done`/`row--selected` classes and "Next" chip. Chime at each row's start (the existing `chime()`), and keep `keepAwake()`. Drop the old `data-oven-in`/`data-offset` contract. Keep the file name (CLAUDE.md names it).
- `RecipePrep.razor` with `start=1`: when `PinStarted` is set, it redirects (`Nav.NavigateTo(Model.Url(start: true))` with `started` added). If the plan has errors, it falls back to the sheet with those errors. Otherwise it renders `CookTimelineView`.

- [x] **Step 1: Write the failing component tests**

```csharp
[Fact] public void The_roast_timeline_names_the_next_step();   // rib eye plan, Now 16:40 → .timer__label "Next, at 4:53 pm"; h2 "Into the oven at 220 °C"; chips "Probe 54 °C", "2.6 kg · medium rare"; li[data-start] count = rows
[Fact] public void After_serve_time_it_is_time_to_eat();       // Now 18:45 → .timer--done "Time to eat."
[Fact] public void A_plain_recipe_lists_scaled_ingredients_and_timed_method(); // bolognese ×1.25 → "625 g" beef mince; method step 6 shows "5:35 pm" and ".rule" "45 min"
```

- [x] **Step 2: Run to fail, implement** `CookTimelineView`, the page branch, the script and the CSS. PASS.

- [x] **Step 3: E2E**

```csharp
// StartCookingJourneyTests (+)
[Fact] Starting_now_pins_the_start_and_survives_a_reload();  // no-JS; rib eye recipe; kg 3, "Start now"; "Start cooking" → URL has started=…; reload → the same first clock time
[Fact] The_countdown_runs_with_javascript();                 // JS; start now → .timer__time matches /^\d{1,2}:\d{2}(:\d{2})?$/ and changes within 2 s
// KitchenJourneyTests: rewrite Start_prepping_a_3kg_rib_eye_lays_out_the_whole_timeline as
[Fact] Starting_a_3kg_rib_eye_lays_out_the_whole_timeline(); // no-JS sheet: kg 3, Rare, serve 18:30 → Start cooking → timeline rows "Out of the fridge", "Into the oven at 200 °C" "1 h 30 min (30 min per kg × 3 kg)", "Out to rest" "Probe 60 °C in the centre", "Carve and serve" at "6:30 pm"
```
Keep the roast-guide tuning test as it is (it checks "Medium rare" now).

- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Cook timeline: clock times, next-step countdown and chimes for roasts and timed steps"` (+ trailer).

**Notes (Task 6, as built)**
- Code commit `05bae3b`. `dotnet build Mise.slnx` 0 warnings, 0 errors. No proto change, so `buf` was not re-run.
- Verdicts (`scripts/test.sh`, run on the committed tree): unit launch `3490503044638624862`, `meridian.git.sut-sha: 05bae3b2ddba8423ffc6af5a32400bfc962b587fcd342cc719e2a0de4db1f1de`, `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). E2E launch `2692983354439977903`, same sut-sha, `RESULT: NO VERDICT` (same reason). **No verdict.** Filtered `dotnet test` runs were used only for red/green: the component tests were red (no `CookTimelineView`) then green; the e2e tests were written after the page, so they were only seen green (local diagnostics, not verdicts).
- **Corrections to the plan:**
  - The header is the existing `PageHeader` (one `h1`, phone back link "Back to the recipe", a desktop "Back to the recipe" button), not a bare `m-header` with `h1.t-h3`, as Task 5's sheet page does.
  - `[data-cook-timeline]` sits on the `.timer` card, as planned, but the rows are outside it: the script reads `li[data-start]` from the card's `.cook-view` wrapper. The card's parts carry `data-next-label`, `data-next-title`, `data-next-left`, `data-next-sub`. The script also moves the "Done" check and the "Next" chip, and does not chime on the first tick.
  - The server countdown is rounded up ("in 13 min" at 4:40 for 4:53). With every row past, the card is `timer--done` with `h2` "Time to eat." and no label, countdown or sub.
  - Ingredients are `plan.ingredients` at `Factor` 1: the API already scales them, so `Factor = plan.Scale` would scale twice.
  - `MethodList` gained `Times` (each step's clock, by position, as a leading `span.t-num.method__time`); with it the desktop count drops "timers start in cook mode".
  - `start=1` with any field error, or no plan yet, falls back to the sheet with its errors (the old earlier-roast markup is gone). CSS: `.roast-summary`, `.roast-timeline`, `.timeline li.*` and `.steplist__left` removed; `.cook-view*` and `.method__time` added. The alert uses the Flame icon, as the render does.
- Tests beyond the plan: `The_roast_timeline_names_the_next_step` also checks the "Change weight" link drops `start=1` and the selected row; `A_plain_recipe_…` checks the "Serves 5" / scale chips and the plain alert. `Starting_a_3kg_rib_eye_…` keeps the 2 kg check (into the oven at 5:10 pm) and the chips "3 kg · rare", "Probe 60 °C".

---

### Task 7: Plan entry points, the phase sweep and docs

**Files:**
- Modify: `Web/Components/Plan/TonightCard.razor`, `Plan/DayPanel.razor`, `Plan/BoardCard.razor`, `Web/PlanModel.cs` (comment only, unless a rename is needed), `tests/Mise.UnitTests/Ui/PlanComponentTests.cs`, `tests/Mise.EndToEndTests/LayoutSweepTests.cs`, `CLAUDE.md` (Roasting paragraph + a "Step timing rules" line), this plan (notes)
- Test: `PlanComponentTests` (updated), `LayoutSweepTests` (+ pages)

**Interfaces:**
- Consumes: `/recipes/{id}/prep` (Tasks 5–6).
- Produces:
  - "Start cooking" (Play icon) replaces "Start prepping" on the Tonight card, the day panel and the board card for **every** planned RECIPE entry. Tonight card: primary "Start cooking" + secondary "Recipe". The day panel keeps the guide-name line where `RoastGuides` has one. The board card shows it on tonight's dinner card, as before, but for any recipe. With JS, the link opens the start panel over the plan (`data-panel hx-get="/recipes/{id}/_prep"`; the plan page already has `#panel-host`).
  - The `LayoutSweepTests.Pages` list adds `/recipes/{id}/prep?kg=2&start=1` (the sweep recipe needs a roast guide, so link the seeded one in `SweepRecipe`) and `/recipes/{id}/prep?when=now&start=1`. `/recipes/{id}/prep` is already listed. The touch target, single-`h1` and dark-mode checks run on all of them.
  - `CLAUDE.md` Roasting: "`/recipes/{id}/prep` is the start sheet (who's eating, servings, weight, doneness, serve time); `GetCookPlan` (`CookPlanner`) times each step from its rule (`recipe_steps.timing_*`: none / fixed / per kg / roast guide stage) and `RoastCalculator`, worked back from the serve time; `start=1` shows the timeline." Keep the FSANZ cap line.

- [x] **Step 1: Update `PlanComponentTests`** (lines asserting "Start prepping": now "Start cooking"; plus a non-roast tonight recipe → `a[href='/recipes/r1/prep']` "Start cooking"). Run to fail, change the three components, PASS.

- [x] **Step 2: Extend `LayoutSweepTests`**, run it with `dotnet test --filter LayoutSweep` while fixing anything it finds (touch targets in `.rule-picker`, `h1` count on the prep page with the panel open: the panel title is an `h2`, the page's `m-header` title is the `h1`).

- [x] **Step 3: Spec sweep.** Re-read the spec's "Live cooking" bullets and this plan's Calls. Check by hand in a dark-theme browser session (`/recipes/{id}`, the sheet, the timeline) that no colour fill breaks the dark-mode anti-goal, and fix the CSS if needed. Record what was checked in the notes.

- [x] **Step 4: Full tiers, commit.** `dotnet build Mise.slnx`, `buf lint`, `buf breaking`; `scripts/test.sh all`; record every VERDICT block. `git commit -m "Start cooking from the plan; phase 4 sweep and docs"` (+ trailer).

**Notes (Task 7, as built)**
- Code commit `6eca3d1`. `dotnet build Mise.slnx` 0 warnings, 0 errors. `buf lint` clean; `buf breaking` against a `git archive main buf.yaml proto` export clean (no proto change in this task).
- Verdicts (`scripts/test.sh all`, run on the committed tree, all `meridian.git.sut-sha: 6eca3d1001e7cb9116a9d28b19753da2d70de1e8c45f5de29ee1b5f5c1152474`): unit launch `2695968578568334480`, `RESULT: NO VERDICT`; integration launch `2286143452806322138`, `RESULT: NO VERDICT`; e2e launch `571476460933165939`, `RESULT: NO VERDICT` (all unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green: `PlanComponentTests` was red (3 failing: "Start prepping", no day-panel or Tonight link for a non-roast recipe) then green; `dotnet test --filter LayoutSweep` was green with the two new pages (local diagnostics, not verdicts).
- **Corrections to the plan:**
  - Icon: the buttons use the Flame icon, not Play. The `m-day` render shows Flame on "Start cooking", and the recipe page's "Start cooking" (Task 4) already uses Flame; Play stays on the sheet's own "Start cooking" submit.
  - `PlanModel.TonightHasRoastGuide` and its `GetRecipeAsync` call are removed rather than re-commented: with "Start cooking" on every recipe dinner nothing reads them, and the plan page saves an API call.
  - The day panel's button is `btn--lg btn--block` primary, as `m-day` shows, and is shown for every planned recipe entry that is not yet had (a meal already cooked offers no "Start cooking", matching "Cooked" being hidden then). The board card follows the same "not yet had" rule for tonight's first dinner.
  - The sweep's start-now page is `/recipes/{id}/prep?when=now&kg=2&start=1`: without `kg` the roast sweep recipe falls back to the sheet asking for a weight, so the timeline would not be swept.
  - `.tonight__actions .btn` is now `flex: 1 1 auto; white-space: nowrap`: with three actions ("Start cooking", "Recipe", "Change") the label wrapped to two lines at 390 px.
- Step 3 (spec sweep and dark mode): re-read "Live cooking" and Calls 1–11; nothing in phase 4's scope is missing (sessions, claims, Live, who's cooking and extra to freeze are phase 5 per Calls 6 and 10). The browser cannot run on this machine, so the dark check used a throwaway Playwright test (through the `mcr.microsoft.com/playwright` server, deleted before commit) that screenshotted, in the dark theme at 320, 390 and 1280 px: the recipe page, the start sheet (`?kg=2`), the timeline (`?kg=2&when=now&start=1`), the recipe editor, the plan and the day panel. Every new fill (`.rule` = `--tint`, `.rule--muted` = `--raised`, `.timer--running` = `--card` with the violet outline, `.timer--done` = `--success-bg`, `.rule-picker__body` = `--bg`) is a dark token; no bright solid fill was found, so the CSS needed no dark-mode change.

---

## Self-review notes

- Spec coverage: the timing rules NONE / FIXED / PER_KG / ROAST_GUIDE are Task 1, on the existing `recipe_steps` table as the builder-check decision says. Rule editing on phone and desktop is Task 3, and display is Task 4. The start sheet (who's eating → servings → scaled quantities, weight → PER_KG and roast times, doneness, serve time or start now, live preview) is Task 5. The timeline worked backwards comes from `CookPlanner` (Task 2), with the screens in Tasks 5–6. `RoastCalculator` is reused unchanged except for the doneness copy. Left to phase 5 on purpose: who's cooking, extra to freeze, sessions, claims, Live, `cook-nav` and meal-entry prefill (Calls 6 and 10).
- Names used across tasks: `Recipe.method`/`RecipeStep`/`StepTiming`/`StepTimingKind`/`RoastStage` (Task 1); `CookPlanner`, `CookPlanInput`, `GetCookPlanAsync`, `CookPlan`/`CookStep` (Task 2); `StepRow`, `RecipeForm.ApplyCommand`, `StepTimingText.Pill/AriaLabel`, `#steps-editor` (Task 3); `MethodList` (Task 4); `StartCookingQuery`, `StartCookingModel.Resolve/LoadAsync/Url/DefaultDoneness`, `CookPlanText`, `TimelineRow`, `CookTimeline`, `#prep-preview`, `#start-panel` (Task 5); `CookTimelineView`, `[data-cook-timeline]` (Task 6).
- Phase 5 room: `Recipe` 15+, `CookPlan` 12+ and `CookStep` 7+ are free, and the session Start reuses `CookPlanner`.

## Review fixes (after Task 7)

- **Enter in the recipe editor ran a step command.** The step move, delete and add buttons are submit buttons and come before "Save recipe", so the first of them was the form's default button. `RecipeEdit.razor` now opens the form with a hidden default submit (`button.sr-only[data-default-submit]`, `tabindex=-1`, `aria-hidden`, no text so `has-text('Save recipe')` still finds the visible one). Test: `StepEditorJourneyTests.Enter_in_a_field_saves_the_recipe` (with and without JS), red before the fix.
- **With htmx, the start sheet's field errors and hints went stale.** The form now re-renders whole: it moved into `Cooking/StartCookingSheet.razor` (`hx-target="this"`, `hx-swap="outerHTML"`), and `GET /recipes/{id}/_prep-sheet` replaces `_prep-preview`. Built differently from the plan: the weight trigger is `input[target.id=='kg'] delay:500ms`, because a `from:#kg` listener binds the field that is about to be swapped out. `InputStepper`'s buttons carry ids (`{Id}-less`, `{Id}-more`) so htmx can put focus back. `panel.js` (`form[data-keep-typing]`) puts back anything typed into the focused field while a request was out, then sends it. Tests: `StartCookingJourneyTests.With_htmx_a_bad_weight_and_the_hints_update_on_the_sheet` (red before the fix) and `CookingComponentTests.The_htmx_re_render_carries_the_field_errors_and_hints`.
- Verdicts (`scripts/test.sh all`, run on the committed tree, all `meridian.git.sut-sha: 70765db1d6c9d103cdcc9bd90baf14cb0b015d5c3ab5b11601da425b3510ed36`): unit launch `1257640106317055142`, integration launch `2097388955426173179`, e2e launch `519019840188114944`, all `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green (local diagnostics, not verdicts).

## Review fixes (second round)

- **With htmx, a keyboard change on the start sheet dropped focus.** The whole-form swap lets htmx put focus back only on an element with an id, and the eater checkboxes and the doneness and When radios had none. They are now `eater-{person id}` (`PersonCheck` takes an optional `InputId`), `doneness-{value}` and `when-at`/`when-now`. Tests: `StartCookingJourneyTests.With_htmx_focus_stays_on_the_choice_changed_from_the_keyboard` arrows through doneness and When from the checked radio and presses Space on an eater, waiting for each swap. It was red before the fix (focus lost after the first arrow key). `CookingComponentTests.Every_choice_has_a_stable_id_so_htmx_keeps_its_focus` and the `PersonCheck` component test were also red before the fix.
- Verdicts (`scripts/test.sh`, run on the committed tree `8f15916`, both `meridian.git.sut-sha: 8f159163a41d6416440394abb20ca78ceaf02f2eab53cec4aeb673d560db81be`): unit launch `3657043111768510921`, e2e launch `4492065806344589334`, both `RESULT: NO VERDICT` (unattributed: no `mise` Meridian project for the key). **No verdict.** Filtered `dotnet test` runs were used only for red/green (local diagnostics, not verdicts).
