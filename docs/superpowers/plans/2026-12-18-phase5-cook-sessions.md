# Phase 5: Live cook sessions with SignalR Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Several people cook one recipe together. Pressing "Start cooking" on the start sheet starts a **cook session**, and others join from the Cook tab. Each person sees one step at a time on a phone, or three columns on a desktop: ingredients | steps | timers and cooks. They claim steps, tick ingredients and steps, and run shared timers. Every change reaches every screen within a second through a notify-only SignalR hub. Finishing marks the meal cooked and freezes the extra, through the same code `:cook` uses. With JavaScript off, every action is a plain form post, and a refresh shows the others' changes.

**Architecture:** API first. `proto/mise/cooking/v1/cook_sessions.proto` adds `CookSessionService` (`/v1/cook-sessions`) to `mise.cooking.v1`. `CookStep` gains fields 7–10: the step's ingredients, its claim and who did it. A session stores only its **inputs**: recipe, optional meal entry, servings, extra to freeze, weight, doneness, and serve or start time. It also stores per-person state in native tables: cooks, step claims and completions, ingredient ticks, and timers. Each read re-plans through phase 4's pure `CookPlanner`, so the session needs no plan snapshot (no JSONB). Every mutation is one transaction. It first runs `UPDATE cook_sessions SET version = version + 1 … RETURNING version`, which takes the row lock that serialises concurrent cooks. After the commit, `CookSessionNotifier` sends `changed(sessionId, version)` to the hub group `cook-session:{id}`. The hub (`/hubs/cook`, `CookHub`) has a single client-callable method, `Watch(sessionId)`, and never takes a state change (ADR-0004). The web stays static SSR + htmx (ADR-0002). The cook screens live in one region, `#cook-live`. `wwwroot/js/cook-live.js` listens on the hub and re-fetches that region with htmx when a newer version arrives. It also counts timers down from their server-stored end times, chimes, and holds a screen wake lock. Finish goes through a new `Plans/MealCooking` service, which `CookMealEntry` now calls too.

**Tech Stack:** .NET 11, gRPC + JSON transcoding, ASP.NET Core SignalR (shared framework, server side), the `@microsoft/signalr` browser client vendored as `wwwroot/js/signalr.min.js`, EF Core + PostgreSQL 17, Blazor static SSR + htmx 2, xUnit v3, `HtmlRenderer` + AngleSharp (component tests), Testcontainers, `Microsoft.AspNetCore.SignalR.Client` (integration tests only), Playwright for .NET.

**Spec:** `docs/superpowers/specs/2026-12-18-fridge-door-redesign-design.md`. Sections: "Live cooking" (the Cook session, Live updates and Screens bullets) and, overriding it where they differ, "Decisions from the builder check". That section says session Finish calls the same service code as `:cook`, `/recipes/{id}/prep` stays the start sheet, and phase 5 = cook sessions + SignalR (ADR-0004). Design references: `src/Mise.Server/wwwroot/css/mise.css` (canonical since phase 1; `.progress`, `.step`, `.timer*`, `.claim`, `.cook-nav`, `.steplist*`, `.live`, `.ing`, `.d-aside` already exist), `docs/design/SCREENS-SPEC.md` ("Cook mode (live, shared)", "Start cooking", the bolognese sample, the icon set), and the renders `m-cook`, `m-start-cooking`, `d-start-cooking`, `m-cook-step`, `m-cook-step-dark`, `m-cook-all`, `m-cook-timer-done`, `m-cook-finished`, `d-cook`, `d-cook-dark`, `m-roast-timeline`, `flow-cook-together`, `flow-sitemap`. Phase 4's plan (`docs/superpowers/plans/2026-12-18-phase4-step-rules-start-sheet.md`) lists the helpers this phase builds on: `CookPlanner`/`CookPlanInput`, `StartCookingQuery`/`StartCookingModel`/`StartCookingSheet`/`StartCookingPanel`, `CookPlanText`, `CookTimeline`/`CookTimelineView`, `roast-timer.js`, `panel.js` (focus kept through swaps only for elements with an `id`), `PersonCheck`, `InputStepper`, `Switch`, `Avatar`, `IsHtmx`, `UiRenderer`, `CookSamples`, `E2eFixture.SignInAsync(javaScript:)`.

## Global Constraints

- **ADR-0004 amends ADR-0002 D1 by one thing only.** One SignalR hub, `/hubs/cook`, may notify open pages that a cook session changed. It carries no state and accepts no state changes, and it is not a Blazor circuit. Never add `@rendermode`, a circuit or WebAssembly. **Every action also works as a plain form post or GET with JavaScript off**, and a refresh shows other people's changes. htmx swaps and the live re-fetch are enhancements.
- Proto first: write and review `cook_sessions.proto` before any handler. Every RPC has a `google.api.http` annotation, and every field and method has a description comment (ARCH-006). Changes are additive. `buf lint` (STANDARD) and `buf breaking` stay clean. This repo is SHA-256, so run `buf breaking` against a `git archive main buf.yaml proto` export, as phases 2–4 did. No hand-written API controllers. The hub is not an API: it is documented in ADR-0004 as the ARCH-010 carve-out for a push channel that transcoding cannot express.
- Field numbers: `CookStep` uses 7–10 here (`ingredient_indexes`, `claimed_by_person_id`, `done_by_person_id`, `done_time`). `CookPlan` stays at 1–11. Leave `CookStep` 11+, `CookPlan` 12+ and `CookSession` 19+ free. Phase 6 (BlazingStory catalogue) needs no proto. Say so in a comment on each message.
- Persistence: EF Core native tables (no JSONB). The migration comes from `dotnet ef migrations add CookSessions --project src/Mise.Server --output-dir Data/Migrations` (`dotnet tool restore` first). It is forward-only and never edited once applied (ARCH-020–022).
- Auth: deny by default. `CookSessionGrpcService` is `[Authorize(Policy = MisePolicies.Member)]`: any member may start, join, claim, tick, time and finish. **Marking the meal cooked and freezing portions on Finish are parent-only**, re-checked in the handler (`PERMISSION_DENIED`). They match `CookMealEntry` and `CreateFreezerBatch`, which are already Parent (IDN-032/034). The hub needs `MisePolicies.Member`, and an unauthenticated `/hubs/cook` request gets **401, never a sign-in redirect**. The cook pages are Member pages.
- Warnings are errors: every task ends with `dotnet build Mise.slnx` at 0 warnings, 0 errors.
- Raw colours appear only in `wwwroot/css/mise.css` custom-property declarations (`StylesheetTests`). No inline `style`: the renders' inline styles become classes (e.g. the live dot is `.live__dot`).
- Copy: sentence case, Australian English, buttons say what happens, no emoji. Copy is exact as in the renders unless a Call below changes it: "Cook", "Tonight · Saturday 19", "Nothing to cook tonight", "Set up Sunday's roast", "Cooking now", "Live", "Live · 3 cooking", "Started by Dad · serves 5 + 4 to freeze", "Join Dad and Ella", "Cook something else", "Leave cook mode", "Step 4 of 9", "Dad is on this", "Take over", "Claim" (+ sr-only " step 5"), "For this step", "×2.25 of 500 g", "Start", "Stop alarm", "Previous", "All steps", "Next", "Done", "All steps", "Spaghetti bolognese · 3 of 9 done", "Done by Mum", "All ingredients (scaled)", "Back to step 4", "Simmer done", "Step 6 · set by Dad", "Up next · step 7", "Go to step 7", "Ingredients", "5 of 11 ticked · grouped by step", "Step 4 · now", "8 min · timer running", "Uses 1.1 kg beef mince", "Timers", "Add a timer", "Cooks", "Free · claim a step", "Ticks and claims show up on every screen within a second.", "Dinner's ready", "All 9 steps done by Mum, Dad and Ella. 5 to eat, 4 portions to freeze.", "Mark as cooked", "4 extra portions to the freezer", "New batch: Spaghetti bolognese, frozen today", "Freeze 4 portions", "How was it?", "Optional", "Sam asked for seconds", "Who's cooking", "Plus 4 extra to freeze".
- Desktop starts at `min-width: 64rem` and phone is below it, with one markup (`.only-phone` / `.only-desktop`). Touch targets ≥ 44 px. One visible `h1` per page per layout (`LayoutSweepTests`). Cook mode hides the tab bar, phone header and sidebar (`CookLayout`), as the renders do.
- Times are shown in the household zone (`Mise:TimeZone`, default `Australia/Brisbane`), formatted with `CookPlanText.Clock` ("6:30 pm"). Countdowns are `m:ss`, or `h:mm:ss` from an hour.
- Every interactive element inside `#cook-live` has a stable `id` (`claim-4`, `tick-3`, `timer-{id}-pause` …), so htmx puts focus back after a swap (phase 4's lesson, commit `8f15916`).
- Commits on branch `fridge-door` only. Never push, never deploy, never touch `main`. Commit messages end with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01FUr7UTBr8xeXHDPKhnrrPh
  ```
- **Test verdicts** (binding on every worker, verbatim from the user's standing instructions): "On any repo that streams its test runs into Meridian (Meridian itself, Forge), there is exactly one acceptable way to answer "did the tests pass": 1. Run the tier through the sanctioned wrapper so the results stream into Meridian. 2. Read the pass/fail back from Meridian — the ===== VERDICT (from Meridian) ===== block the wrapper prints (launch id, results: N total · N passed · N failed, RESULT:), or the launch itself via the API/MCP. 3. Report it by quoting the launch id and meridian.git.sut-sha. Reading a local file or console line to establish that verdict is prohibited. Not a .trx, not .ci-trx/raw/*.trx.notaverdict, not <Counters>, not run.json, not a coverage file, not an xUnit Passed!/Failed! line, not a dotnet exit code, not a task notification's exit code. If there is no verdict, the answer is "no verdict." This binds every worker you spawn. A worker that cannot run tiers reports "builds clean, tiers not run, no Meridian verdict" — never a bare N/N passed."
  Use `dotnet test --filter …` for red/green while working, never as the result. Each task's last step runs the affected tiers through `scripts/test.sh <tier>`. It records the VERDICT block (launch id, `meridian.git.sut-sha`) under "Notes (Task N, as built)" at the end of the task, along with anything built differently from the plan. A missing block or `RESULT: NO VERDICT` gets recorded as "no verdict". Every run in phases 1–4 ended that way, because the key has no `mise` Meridian project.

## Calls made without the user (asleep; noted for review)

1. **A session stores inputs, not a plan.** Each read rebuilds the plan with `CookPlanner` from the current recipe and the stored servings + extra, weight, doneness and serve/start time. "Start now" stores `start_time` = the moment of Start, so every read gives the same clock times. Step state is keyed by step number and ticks by ingredient index. If the recipe is edited mid-session, state beyond the new counts is ignored rather than failing (Review Focus 2).
2. **Extra to freeze scales the whole recipe.** The plan is worked out for `servings + extra_to_freeze`. The render's "Sauce only, spaghetti stays at 5" needs a per-ingredient "not frozen" flag that recipes don't have, so its sub-line is left out, and the preview says "Ingredients scaled ×2.25 (5 + 4 to freeze)". Revisit if the family asks.
3. **Ingredients for a step** (`CookStep.ingredient_indexes`) come from the pure `StepIngredients.Assign`. Each ingredient goes to the **first** step whose text contains, as a whole word with plurals folded (`IngredientMatch.Words`), any word of the ingredient's name that is 3 or more letters long. An ingredient no step mentions belongs to no step. It shows under "Any step" on the ingredients column and page, and never under "For this step". This reproduces the `d-cook` grouping for the bolognese sample (Task 1's test pins it).
4. **"Next" completes the step you are on, if it is yours to complete.** That means you claimed it, or nobody has. It then goes to the next step, and on the last step it reads "Done" and goes to the finish screen. When someone else has claimed the step, Next is a plain link that changes nothing. Previous, All steps, "Go to step 7" and the step links are plain GET links. The step a viewer is on lives in the address (`?step=4`), never on the server. With no `step`, the page opens on the viewer's own claimed open step, else the first step not done, else the last step.
5. **Any action joins you.** Claiming, ticking, starting a timer or completing a step as a member who isn't yet a cook adds you to the session's cooks in the same transaction. `JoinCookSession` exists for the Cook tab's "Join Dad and Ella" button. Taking over a step someone else claimed is just `ClaimCookStep` (the last claim wins). Completing a step clears its claim and records `done_by`. "Release" (copy: "Release", with sr-only " step 4") clears your own claim. Assigning a step to someone else is left out (YAGNI).
6. **Timers.** A step's timer is created the first time someone presses Start on it: one per step, unique `(session_id, step_number)`. Its length is the plan step's `minutes`. "Add a timer" (`d-cook`) makes a free timer with a label (1–40 characters) and 1–1440 minutes. States are RUNNING (has `end_time`), PAUSED (has `remaining_seconds`) and STOPPED (its alarm silenced). DONE is never stored: it is RUNNING with `end_time ≤ now`, derived on every read. Start resumes a paused timer and restarts a stopped one from full. Reset deletes the timer, so a step timer goes back to "Start". "Stop alarm" calls `StopCookTimer`, which silences it on every screen. The timer done screen (`m-cook-timer-done`) appears on the step page whenever any timer is DONE.
7. **One active session per meal entry** (a partial unique index). Starting a second one is `FAILED_PRECONDITION` ("Dad is already cooking this: join in from the Cook tab."). In that case the start sheet and the Cook tab offer "Join Dad" instead. Sessions started from a recipe alone have no such limit.
8. **Abandoned sessions.** `ListCookSessions` lists ACTIVE sessions started in the last 24 hours, newest first. An older active session drops off the Cook tab but stays reachable by its address and can still be finished. Nothing deletes sessions. Deleting the recipe deletes its sessions (FK cascade). Deleting the meal entry only unlinks it (SET NULL).
9. **Finish.** `FinishCookSession{ mark_cooked, freeze_portions, note }` sets the session FINISHED, whether or not every step is done. For a session with a meal entry, `mark_cooked` calls `MealCooking.MarkCookedAsync(entry, freezePortions, today)`, the code `CookMealEntry` now uses too. An entry already marked cooked from the plan is left alone and freezes nothing a second time. For a session without an entry, or with `mark_cooked` off, `freeze_portions > 0` calls `MealCooking.FreezeAsync`. The batch is named after the recipe, linked to it and frozen **today**, as `flow-cook-together` says. `mark_cooked` and `freeze_portions` need a parent (Constraints). A child finishing sees "Ask a parent to mark it cooked." The note (≤ 500 characters) is stored on the session and shown on its finished summary. Recipes have no history yet, so the "Mark as cooked" sub-line says "Ticks it off on the plan" instead of "Adds tonight to the recipe's history".
10. **The finish screen is one form.** The render's "Freeze 4 portions" button is a checkbox-styled `.check-row` with that label, checked by default, inside the freezer card. "Mark as cooked" is the `Switch`, on by default and shown only for a meal-entry session. "Done" submits all of it. The flow's two taps ("Freeze 4 portions", then "Done") become one, because a separate freeze action would leave a half-finished session when someone walks away. The heading follows the entry's slot: "Breakfast's ready", "Lunch's ready" or "Dinner's ready". With no entry it is "Ready to eat".
11. **Starting from the sheet.** The sheet stays a GET form, because an antiforgery token must never ride in a GET URL. With JS, its "Start cooking" button posts with htmx (`hx-post="/cook/sessions"`, `hx-include` of the form plus a token input that sits in a separate hidden form) and follows `HX-Redirect` into the session. Without JS, the button is the GET `start=1`. `/recipes/{id}/prep?…&start=1` now renders a **"Ready to start" confirmation**: a summary plus a POST form of hidden fields and the "Start cooking" button. It replaces phase 4's start=1 timeline page. The roast timeline moves into the session (`/cook/sessions/{id}/timeline`, Task 9). The sheet gains "Who's cooking" (`PersonCheck`, `cook=`, with you ticked by default, plus `cooks_posted=1`) and "Extra to freeze" (`InputStepper`, `extra=`, default 0). With `entry={id}` it pre-fills eaters, servings and extra from the meal entry and carries the entry into Start. The plan's "Start cooking" links (`TonightCard`, `DayPanel`, `BoardCard`) now pass `entry=`.
12. **Cook tab and "What can we make?".** `/cook` becomes the `m-cook` screen: Tonight, Cooking now and Cook something else. "What can we make?" moves to `/what-can-we-make`, as `flow-sitemap` puts it under Recipes on phone ("Back to recipes") and as its own sidebar item on desktop. `/cook?with=…` and `/cook?go=…` redirect there with the query kept. The phone Recipes tab covers `/what-can-we-make`. The sidebar's Recipes item does not, so only one sidebar item is ever active.
13. **Live, but only where it matters.** Only cook mode pages are live. The Cook tab's "Cooking now" is rendered when the page loads. Without JS, the step, steps and ingredients pages carry `<noscript><meta http-equiv="refresh" content="30"></noscript>`. The finish page does not, so a half-typed note is never lost.
14. **SignalR client.** The official `@microsoft/signalr` browser build is vendored as `wwwroot/js/signalr.min.js` (`npm pack @microsoft/signalr@<latest 10.x or newer>`, `package/dist/browser/signalr.min.js`), with its version and licence on the first line. It loads only on cook mode pages (`CookLayout`), not on every page. If the package cannot be fetched, write a minimal client in `cook-live.js` instead, and say so in the notes. That client connects to `/hubs/cook` with `skipNegotiation` WebSockets, sends the JSON handshake `{"protocol":"json","version":1}\x1e`, answers type-6 pings, reads type-1 `changed` invocations and sends a type-1 `Watch` invocation.
15. **Chime and wake lock are shared.** They move from `roast-timer.js` into `wwwroot/js/cook-sound.js` (`window.miseCook = { chime(), keepAwake() }`), which `roast-timer.js` and `cook-live.js` both use. A DONE timer chimes once when it reaches zero, then again every 10 seconds while it stays DONE and the page is visible, up to 2 minutes. After that the screen still shows "Stop alarm".

## Review Focus

1. **Two cooks press at the same moment.** For example, Mum and Dad both claim step 5, or Ella ticks while Dad completes. The session row lock serialises them, so both succeed in some order: the last claim holds, the version goes up by 2, and both screens end up showing the same thing. Pinned in Task 3 (`CookSessionStepsApiTests.Simultaneous_claims_both_land_and_the_last_one_holds`).
2. **The recipe is edited while a session runs** (steps removed, ingredients reordered). The session still opens. Claims and ticks past the new counts are ignored. Claiming or completing a step number past the end is `INVALID_ARGUMENT` "There is no step 12.", and the web shows it as an alert rather than a crash. Pinned in Task 3 (`CookSessionStepsApiTests.A_shorter_recipe_drops_state_past_its_end`).
3. **Acting on a finished or abandoned session**, from a second phone that didn't notice, or an old tab. Every mutation is `FAILED_PRECONDITION` "This cook session has finished.". The web answers with the finished summary, not an error page. A session over 24 hours old leaves the Cook tab but still opens and finishes. Pinned in Task 4 (`CookSessionFinishApiTests.Nothing_changes_a_finished_session`) and Task 2 (`CookSessionApiTests.Old_active_sessions_leave_the_list`).
4. **A phone that slept or lost its connection** misses notifications. On reconnect, and whenever the page becomes visible again, `cook-live.js` re-fetches once. A timer that ended meanwhile shows DONE and chimes once. Timers count from server end times, so a woken phone agrees with the others. Pinned in Task 8 (`CookLiveJourneyTests.A_phone_that_was_offline_catches_up_when_it_reconnects`).
5. **The meal entry changes under the session**: it is marked cooked from the plan, or deleted, during cooking. Finish still finishes. It never freezes the extra a second time, and with the entry gone it just finishes (freezing only if asked). Pinned in Task 4 (`CookSessionFinishApiTests.Finishing_after_the_plan_marked_it_cooked_freezes_nothing_more`, `…Finishing_after_the_meal_was_deleted_still_finishes`).

---

## File structure

```
docs/adr/0004-notify-only-signalr-for-cook-sessions.md      amends ADR-0002 D1; ARCH-010 carve-out for the hub
proto/mise/cooking/v1/cooking.proto        CookStep 7–10
proto/mise/cooking/v1/cook_sessions.proto  CookSessionService + messages (new)
src/Mise.Server/
  Cooking/StepIngredients.cs               which step each ingredient belongs to (pure)
  Cooking/CookPlanner.cs                   fills CookStep.ingredient_indexes
  Cooking/CookPlanSource.cs                loads Recipe + RoastProfile contracts for a recipe id (shared by GetCookPlan and sessions)
  Cooking/CookTimers.cs                    timer state transitions and derived DONE (pure)
  Cooking/CookSessionGrpcService.cs        handlers
  Cooking/CookSessionStore.cs              load, bump version + lock, auto-join, ToContract
  Cooking/CookHub.cs, Cooking/CookSessionNotifier.cs
  Plans/MealCooking.cs                     MarkCookedAsync / FreezeAsync (used by CookMealEntry and Finish)
  Data/CookSessionEntities.cs, Data/MiseDbContext.cs, Data/Migrations/*_CookSessions.cs
  Auth/AuthSetup.cs                        /hubs: 401 not redirect; bearer accepted on /hubs when an Authorization header is sent
  Program.cs                               AddSignalR, MapHub, services
  Web/MiseApiClient.cs                     cook session calls
  Web/CookSessionModel.cs                  view model + current-step rule + LoadAsync
  Web/CookText.cs                          copy (pure)
  Web/CookEndpoints.cs                     /cook/sessions… posts and _live fragment
  Web/StartCookingModel.cs                 cook=, cooks_posted, extra=, entry=
  Web/AppNav.cs                            Cook item, What can we make route
  Web/Components/Layout/CookLayout.razor
  Web/Components/Pages/Cook.razor          rewritten (m-cook)
  Web/Components/Pages/WhatCanWeMake.razor moved from Cook.razor
  Web/Components/Pages/CookSession.razor   /cook/sessions/{id}[/steps|/ingredients|/finish|/timeline]
  Web/Components/Pages/RecipePrep.razor    start=1 → Ready to start
  Web/Components/Cooking/StartCookingSheet.razor, StartCookingPanel.razor, StartConfirm.razor
  Web/Components/Cooking/Session/CookLive.razor, CookHeader.razor, LiveChip.razor, StepProgress.razor, CookStepView.razor,
       CookBoard.razor, CookStepList.razor, CookIngredients.razor, CookTimerCard.razor, CookTimersAside.razor, CookFinish.razor
  Web/Components/Plan/TonightCard.razor, DayPanel.razor, BoardCard.razor   entry= on Start cooking
  wwwroot/js/signalr.min.js (vendored), cook-sound.js, cook-live.js, roast-timer.js (uses cook-sound)
  wwwroot/css/mise.css                     .cook-mode, .cook-board (3 columns), .cook-step-ings, .timer-done, .cook-finish
tests/Mise.UnitTests/   Cooking/StepIngredientsTests, Cooking/CookTimersTests, Web/CookTextTests, Web/CookSessionModelTests,
                        Web/StartCookingQueryTests (+), Ui/CookSessionComponentTests, AppNavTests (+), Web/CookSamples (+ session samples)
tests/Mise.IntegrationTests/  CookPlanApiTests (+), CookSessionApiTests, CookSessionStepsApiTests, CookSessionTimersApiTests,
                              CookSessionFinishApiTests, CookHubTests, StaticAssetsTests (+)
tests/Mise.EndToEndTests/     CookStartJourneyTests, CookModeJourneyTests, CookLiveJourneyTests, CookFinishJourneyTests,
                              StartCookingJourneyTests (updated for start=1), KitchenJourneyTests (What can we make), LayoutSweepTests (+)
```

---

### Task 1: ADR-0004, the session contract and ingredients per step

**Files:**
- Create: `docs/adr/0004-notify-only-signalr-for-cook-sessions.md`, `proto/mise/cooking/v1/cook_sessions.proto`, `src/Mise.Server/Cooking/StepIngredients.cs`, `tests/Mise.UnitTests/Cooking/StepIngredientsTests.cs`
- Modify: `proto/mise/cooking/v1/cooking.proto` (CookStep 7–10), `docs/adr/0002-static-ssr-with-htmx.md` (Status: "Amended by ADR-0004", one line under D1), `src/Mise.Server/Cooking/CookPlanner.cs`, `tests/Mise.IntegrationTests/CookPlanApiTests.cs` (+), `tests/Mise.UnitTests/Web/CookSamples.cs` (bolognese sample with the 11 ingredients and 9 steps from SCREENS-SPEC, if not already there)

**Interfaces:**
- Produces (proto, `cooking.proto`, `CookStep`):
  ```proto
  repeated int32 ingredient_indexes = 7;   // 0-based indexes into CookPlan.ingredients this step uses (Call 3)
  string claimed_by_person_id = 8;         // in a session: who is on it; empty when free or outside a session
  string done_by_person_id = 9;            // in a session: who ticked it done
  google.protobuf.Timestamp done_time = 10;
  // comment: "Fields 11 and up are free."
  ```
- Produces (proto, `cook_sessions.proto`, package `mise.cooking.v1`, imports `cooking.proto`). The RPC and route table is the contract. Every request carries the ids in its path, and `body: "*"`.
  | RPC | HTTP | Request fields | Response |
  |---|---|---|---|
  | `StartCookSession` | `POST /v1/cook-sessions` | `recipe_id 1`, `meal_entry_id 2`, `servings 3` (0 = the entry's servings, else the recipe's), `optional int32 extra_to_freeze 4` (unset = the entry's, else 0), `weight_grams 5`, `doneness 6`, `serve_time 7`, `start_time 8` (neither = now), `repeated string cook_person_ids 9` | `session` |
  | `GetCookSession` | `GET /v1/cook-sessions/{id}` | `id` | `session` |
  | `ListCookSessions` | `GET /v1/cook-sessions` | — | `repeated sessions` (Call 8) |
  | `JoinCookSession` | `POST /v1/cook-sessions/{id}:join` | `id` | `session` |
  | `ClaimCookStep` / `ReleaseCookStep` | `POST /v1/cook-sessions/{session_id}/steps/{number}:claim` / `:release` | `session_id`, `number` | `session` |
  | `CompleteCookStep` | `POST …/steps/{number}:complete` | + `bool reopen 3` (true undoes) | `session` |
  | `TickCookIngredient` | `POST /v1/cook-sessions/{session_id}/ingredients/{index}:tick` | + `bool ticked 3` | `session` |
  | `StartCookTimer` | `POST /v1/cook-sessions/{session_id}/timers:start` | `timer_id 2` (resume/restart) **or** `step_number 3` **or** `label 4` + `minutes 5` | `session` |
  | `PauseCookTimer` / `ResetCookTimer` / `StopCookTimer` | `POST /v1/cook-sessions/{session_id}/timers/{timer_id}:pause` / `:reset` / `:stop` | `session_id`, `timer_id` | `session` |
  | `FinishCookSession` | `POST /v1/cook-sessions/{id}:finish` | `mark_cooked 2`, `freeze_portions 3`, `note 4` | `session` |

  Every response is `{ CookSession session = 1; }` with `response_body: "session"` (List: `repeated CookSession sessions = 1`). Messages:
  ```proto
  enum CookSessionState { COOK_SESSION_STATE_UNSPECIFIED = 0; COOK_SESSION_STATE_ACTIVE = 1; COOK_SESSION_STATE_FINISHED = 2; }
  enum CookTimerState { COOK_TIMER_STATE_UNSPECIFIED = 0; COOK_TIMER_STATE_RUNNING = 1; COOK_TIMER_STATE_PAUSED = 2;
                        COOK_TIMER_STATE_DONE = 3;   // output only: running and past end_time
                        COOK_TIMER_STATE_STOPPED = 4; }
  message SessionCook { string person_id = 1; google.protobuf.Timestamp join_time = 2; }
  message CookTimer { string id = 1; int32 step_number = 2; /* 0 = free timer */ string label = 3; int32 duration_seconds = 4;
                      CookTimerState state = 5; google.protobuf.Timestamp end_time = 6; /* RUNNING, DONE */
                      int32 remaining_seconds = 7; /* PAUSED */ string started_by_person_id = 8; }
  message CookSession { string id = 1; string recipe_id = 2; string meal_entry_id = 3; string title = 4; CookSessionState state = 5;
                        CookPlan plan = 6;                  // re-planned on every read (Call 1); its steps carry fields 7–10
                        repeated SessionCook cooks = 7; repeated int32 ticked_ingredients = 8; repeated CookTimer timers = 9;
                        int64 version = 10;                  // goes up by one with every change; the hub sends it
                        string started_by_person_id = 11; google.protobuf.Timestamp create_time = 12; google.protobuf.Timestamp finish_time = 13;
                        int32 servings = 14; int32 extra_to_freeze = 15;   // plan.servings == servings + extra_to_freeze
                        bool marked_cooked = 16; string frozen_batch_id = 17; string note = 18; }   // 19+ free
  ```
  The service comment names the hub: "Changes are announced on the `/hubs/cook` SignalR hub as `changed(session_id, version)`. It carries no state; re-read the session." Document every validation rule from Tasks 2–4 on its field.
- Produces (C#): `public static class StepIngredients { public static IReadOnlyList<int>[] Assign(IReadOnlyList<Ingredient> ingredients, IReadOnlyList<string> stepTexts); }`. The result has one list of 0-based ingredient indexes per step, in ingredient order. `CookPlanner.Plan` fills `CookStep.IngredientIndexes` from it.
- ADR-0004 sections (match ADR-0002's shape): Status (Accepted, 2026-12-19, Amends ADR-0002 D1). Context: cooks on several phones need each other's ticks within a second, and polling every second from every phone is wasteful. Decision: D1, one notify-only hub, cookie auth (a bearer is accepted on `/hubs` too, for tests and the extension), a group per session, the one client method `Watch`, and the one server message `changed(id, version)`. D2, state changes stay REST/form posts. D3, pages work without it (refresh, noscript refresh). D4, no Blazor circuit and no render mode. D5, this is the ARCH-010 carve-out. Revisit when: a second live feature wants push, or the hub starts to carry state. Consequences.

- [x] **Step 1: Write the ADR and the proto** with full comments. `buf lint`; `buf breaking --against` the `git archive main buf.yaml proto` export. `dotnet build Mise.slnx`: the generated `CookSessionService.CookSessionServiceBase` exists, and nothing maps it yet.
- [x] **Step 2: Write the failing tests.** `StepIngredientsTests`:
  - `The_bolognese_groups_as_the_desktop_render`: with the SCREENS-SPEC bolognese, step 1 → [brown onion, carrots, celery sticks], step 2 → [garlic cloves], step 3 → [olive oil], step 4 → [beef mince], step 5 → [passata, tomato paste, beef stock] (in ingredient order), step 7 → [spaghetti], step 8 → [parmesan], and steps 6 and 9 → [].
  - `Each_ingredient_goes_to_its_first_step_only` ("spaghetti" is in steps 7 and 9 → step 7 only).
  - `Short_words_and_partial_words_do_not_match` ("browned" in step 4 doesn't take "brown onion"; a 2-letter word never matches).
  - `An_ingredient_no_step_mentions_belongs_to_none`.

  `CookPlanApiTests.Cook_plans_list_each_steps_ingredients`: GET `/v1/recipes/{id}/cook-plan` → `steps[0].ingredientIndexes` as expected; `claimedByPersonId` empty.
- [x] **Step 3: Run to fail** (`dotnet test tests/Mise.UnitTests --filter FullyQualifiedName~StepIngredients`): it fails to compile (no `StepIngredients`).
- [x] **Step 4: Implement** `StepIngredients.Assign` (words from `IngredientMatch.Words`, words of length ≥ 3) and the `CookPlanner` hook. Run to pass: unit + `--filter FullyQualifiedName~CookPlanApi` (integration).
- [x] **Step 5: Build, verdicts, commit.** `dotnet build Mise.slnx`, `buf lint`, `buf breaking`; `scripts/test.sh unit`, `scripts/test.sh integration`. Record the verdicts. `git commit -m "ADR-0004 and the cook session contract; cook plans list each step's ingredients"` (+ trailer).

**Notes (Task 1, as built)**

- `CookSamples.Bolognese()` already existed with 9 steps but only 3 ingredients and shortened step texts. It now
  holds the SCREENS-SPEC bolognese exactly (11 ingredients, 9 steps, same timers), so later tasks' "5 of 11 ticked"
  samples come from it. One `CookPlanTextTests` expectation followed the step 6 text ("Simmer, lid ajar, stirring
  now and then.").
- `StepIngredients` also skips a few joining words in an ingredient's name ("and", "the", "for", "with", "plus"),
  so "salt and pepper" doesn't go to the first step that says "and". Pinned by
  `StepIngredientsTests.Joining_words_in_a_name_do_not_match`. Everything else is Call 3 as written.
- `Cook_plans_list_each_steps_ingredients` uses the integration test's own short bolognese (3 ingredients), so it
  checks steps 4, 7 and 9 and an empty step 1. An empty `ingredientIndexes` is omitted from the JSON, as proto3
  JSON does.
- `buf lint` clean; `buf breaking` against the `git archive main buf.yaml proto` export clean. `dotnet build
  Mise.slnx`: 0 warnings, 0 errors. `CookSessionService.CookSessionServiceBase` is generated and not mapped yet.
- Verdicts, at commit `09a542f` (`meridian.git.sut-sha` 09a542fded5360cbfd59f75c0145bf843908620473f9adcc0cd0924f12631113):
  `scripts/test.sh unit`, launch 2791194836257222686, `RESULT: NO VERDICT`; `scripts/test.sh integration`, launch
  2286232151838436705, `RESULT: NO VERDICT`. As in phases 1–4, the key has no `mise` Meridian project, so the
  evidence cannot be read: **no verdict**.

---

### Task 2: Sessions stored: start, read, list, join; `MealCooking` extracted

**Files:**
- Create: `src/Mise.Server/Data/CookSessionEntities.cs`, migration `CookSessions`, `Cooking/CookPlanSource.cs`, `Cooking/CookSessionStore.cs`, `Cooking/CookSessionGrpcService.cs`, `Plans/MealCooking.cs`, `tests/Mise.IntegrationTests/CookSessionApiTests.cs`
- Modify: `Data/MiseDbContext.cs`, `Cooking/CookingGrpcService.cs` (use `CookPlanSource`; make `ToContract(RoastProfileEntity)` internal), `Plans/MealPlanGrpcService.cs` (`CookMealEntry` → `MealCooking.MarkCookedAsync`), `Program.cs` (register `MealCooking`, `CookSessionStore`, and map the service)

**Interfaces:**
- Produces (tables, snake_case):
  - `cook_sessions`: `id uuid pk`, `recipe_id uuid not null → recipes ON DELETE CASCADE`, `meal_entry_id uuid null → meal_entries ON DELETE SET NULL`, `servings int`, `extra_to_freeze int`, `weight_grams int`, `doneness smallint`, `serve_time timestamptz null`, `start_time timestamptz null`, `state smallint` (1 active, 2 finished), `version bigint not null default 1`, `started_by uuid null → people SET NULL`, `created_at`, `finished_at null`, `marked_cooked bool`, `frozen_batch_id uuid null → freezer_batches SET NULL`, `note text not null default ''`. Check `ck_cook_sessions_inputs`: `servings BETWEEN 1 AND 100 AND extra_to_freeze BETWEEN 0 AND 100 AND state IN (1,2) AND NOT (serve_time IS NOT NULL AND start_time IS NOT NULL)`. Unique index `ux_cook_sessions_active_entry` on `(meal_entry_id) WHERE state = 1 AND meal_entry_id IS NOT NULL`. Index on `(state, created_at)`.
  - `cook_session_cooks`: `(session_id → cascade, person_id → people cascade)` pk, `joined_at`.
  - `cook_session_steps`: `(session_id, number smallint)` pk, `claimed_by uuid null`, `done_by uuid null`, `done_at null` (both → people SET NULL).
  - `cook_session_ticks`: `(session_id, ingredient_index smallint)` pk, `person_id uuid null → people SET NULL`, `ticked_at`.
  - `cook_session_timers`: `id uuid pk`, `session_id → cascade`, `step_number smallint null`, `label text`, `duration_seconds int`, `state smallint` (1 running, 2 paused, 4 stopped), `ends_at timestamptz null`, `remaining_seconds int`, `started_by uuid null → people SET NULL`, `created_at`. Unique `(session_id, step_number) WHERE step_number IS NOT NULL`. Check: `duration_seconds BETWEEN 60 AND 86400 AND (state <> 1 OR ends_at IS NOT NULL)`.
  All five tables are created in this task's migration, so Tasks 3–4 need no further migration.
- Produces (C#):
  - `CookPlanSource.LoadAsync(MiseDbContext db, Guid recipeId, CancellationToken ct) → Task<(Recipe Recipe, RoastProfile? Profile)?>` (null = no recipe).
  - `sealed class MealCooking(MiseDbContext db, TimeProvider clock)`: `Task<FreezerBatchEntity?> MarkCookedAsync(MealEntryEntity entry, int freezePortions, DateOnly frozenOn, CancellationToken ct)` sets `Cooked` and adds a batch when the entry is RECIPE kind and `freezePortions > 0`. It returns null, with no change, when the entry is already cooked. `Task<FreezerBatchEntity> FreezeAsync(string name, Guid? recipeId, int portions, DateOnly frozenOn, CancellationToken ct)`. Neither saves nor opens a transaction: callers own both. `CookMealEntry` calls `MarkCookedAsync(entry, entry.ExtraToFreeze, entry.Date, ct)` after its existing checks, so its behaviour is unchanged.
  - `sealed class CookSessionStore(MiseDbContext db, PersonDirectory people, TimeProvider clock)`. `Task<long> BumpAsync(Guid id, CancellationToken ct)` runs `UPDATE cook_sessions SET version = version + 1 WHERE id = {id} AND state = 1 RETURNING version`; with no row, it throws NOT_FOUND or FAILED_PRECONDITION "This cook session has finished.". `Task<PersonEntity> JoinAsync(Guid id, ClaimsPrincipal user, CancellationToken ct)` is idempotent. `Task<CookSession> ContractAsync(Guid id, CancellationToken ct)` re-plans with `CookPlanner` and fills the step fields 8–10 and the timers (state via `CookTimers.StateAt`, from Task 3; until then, stored state). It ignores state past the plan's counts.
- Rules for `StartCookSession` (field errors are INVALID_ARGUMENT):
  - Give exactly one of `recipe_id` or `meal_entry_id`, or both naming the same recipe (otherwise `meal_entry_id`: "That meal isn't this recipe.").
  - The entry must be PLANNED, kind RECIPE, not cooked and not skipped. Otherwise FAILED_PRECONDITION "Only a planned recipe meal that isn't cooked yet can be cooked.".
  - With the entry, `servings` 0 means `MealServings.ServingsOf` for it, and unset `extra_to_freeze` means `entry.ExtraToFreeze`.
  - `CookPlanner.Validate` runs on `servings + extra` (its messages).
  - `cook_person_ids` must be existing people (`cook_person_ids`: "Choose cooks from the household."), at most 20. The caller is always added.
  - With neither `serve_time` nor `start_time`, store `start_time = now`.
  - A second active session for the entry is FAILED_PRECONDITION "{Name} is already cooking this: join in from the Cook tab." (Name = the starter's name).

- [x] **Step 1: Write the failing tests** in `CookSessionApiTests` (bearer clients from `MiseFixture`):
  - `Starting_from_a_recipe_returns_its_plan_and_you_as_a_cook`: `version` 1, `state` ACTIVE, `cooks` = [caller], `plan.servings` = servings + extra, `startTime` set.
  - `Starting_from_a_meal_entry_takes_its_servings_and_extra`: the entry serves 5 with `extraToFreeze` 4 → `servings` 5, `extraToFreeze` 4, `plan.servings` 9.
  - `Chosen_cooks_are_added`; `An_unknown_cook_is_a_field_error`.
  - `A_second_session_for_the_same_meal_is_refused` (400, message contains "already cooking this").
  - `A_cooked_or_candidate_meal_cannot_be_started`.
  - `Joining_twice_adds_you_once`; `A_child_can_start_and_join`.
  - `Old_active_sessions_leave_the_list`: insert a session row with `created_at` 25 h ago through the fixture's DbContext → not in `GET /v1/cook-sessions`; GET by id still works.
  - `Without_a_token_it_is_401`.
  - `Cooking_a_meal_entry_still_freezes_its_extra` (the `:cook` regression, through `MealCooking`).
- [x] **Step 2: Run to fail** (`--filter FullyQualifiedName~CookSessionApi`): 404/UNIMPLEMENTED.
- [x] **Step 3: Implement** the entities, `MiseDbContext` mappings (with the checks and indexes above), and the migration (`dotnet tool restore`, then `dotnet ef migrations add CookSessions …`; read the generated SQL for the partial indexes). Then `CookPlanSource`, `MealCooking`, the `CookMealEntry` change, `CookSessionStore`, and the Start / Get / List / Join handlers. The remaining RPCs stay on the base's UNIMPLEMENTED until Tasks 3–4.
- [x] **Step 4: Run to pass**: the same filter, plus `--filter FullyQualifiedName~MealPlanApi|FullyQualifiedName~CookPlanApi` for regressions.
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh integration`, `scripts/test.sh unit`. `git commit -m "Cook sessions: start from a recipe or a planned meal, read, list and join"` (+ trailer).

**Notes (Task 2, as built)**

- Red was a compile failure (`CookSessions` and `CookSessionEntity` did not exist), not 404/UNIMPLEMENTED: the
  `Old_active_sessions_leave_the_list` test inserts a row through the DbContext.
- `PersonDirectory.EnsureCallerAsync` opens its own transaction on a first sign-in, so it cannot run inside a
  session transaction. Every handler resolves the caller **before** opening one; `CookSessionStore.JoinAsync` (which
  calls it again, now a plain lookup) documents this. Tasks 3–4 follow the same shape: `EnsureCallerAsync`, then
  begin, `BumpAsync`, `JoinAsync`, change, save, commit.
- `JoinCookSession` by someone already a cook changes nothing and so does **not** bump the version (it still answers
  FAILED_PRECONDITION on a finished session). A new joiner bumps it, as Task 5's `Every_change_is_announced` expects.
- Start validation, beyond the plan: neither `recipe_id` nor `meal_entry_id` is `recipe_id`: "Choose a recipe to
  cook."; `extra_to_freeze` outside 0–100 is "Freeze between 0 and 100 extra portions."; `servings` itself must be
  1–100 as well as `servings + extra` (both under `servings`). A malformed or unknown recipe or meal id is NOT_FOUND
  ("Recipe" / "Meal"). More than 20 cooks uses the same "Choose cooks from the household." message.
- With a meal entry nobody is eating (`servings` worked out to 0), `servings` 0 falls back to the recipe's servings,
  so the stored servings always satisfy the 1–100 check.
- The one-active-session-per-meal rule is checked before the insert (for the starter's name) and again by catching
  the `ux_cook_sessions_active_entry` unique violation, for two starts racing.
- The starter's cooks get `joined_at` a microsecond apart (starter first, then the chosen cooks in request order), so
  `cooks` keeps that order; `cooks` is ordered by `joined_at`, then person id.
- `weight_grams` is stored only when `CookPlanner.NeedsWeight` (else 0). Timer state in `ContractAsync` is the stored
  state until Task 3's `CookTimers.StateAt`.
- `CookSessionApiTests` also pins `A_meal_that_is_not_this_recipe_is_a_field_error` and
  `Bad_servings_are_a_field_error`. The generated migration was read: both partial unique indexes carry their
  filters, and the FKs cascade / set null as specified.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdicts, at commit `b84d3ba` (`meridian.git.sut-sha` b84d3bac01816d23d0228d4ade1f7df96579ddc00a6643fc44992bc90244c543):
  `scripts/test.sh unit`, launch 771814908878248485, `RESULT: NO VERDICT`; `scripts/test.sh integration`, launch
  1956630962892841171, `RESULT: NO VERDICT`. As before, the key has no `mise` Meridian project, so the evidence cannot
  be read: **no verdict**.

---

### Task 3: Claims, ticks and timers

**Files:**
- Create: `src/Mise.Server/Cooking/CookTimers.cs`, `tests/Mise.UnitTests/Cooking/CookTimersTests.cs`, `tests/Mise.IntegrationTests/CookSessionStepsApiTests.cs`, `tests/Mise.IntegrationTests/CookSessionTimersApiTests.cs`
- Modify: `Cooking/CookSessionGrpcService.cs`, `Cooking/CookSessionStore.cs`

**Interfaces:**
- Consumes: `CookSessionStore.BumpAsync`, `JoinAsync` and `ContractAsync` (Task 2).
- Produces (pure): `public static class CookTimers` over `CookSessionTimerEntity`:
  - `CookTimerState StateAt(CookSessionTimerEntity t, DateTimeOffset now)`: RUNNING with `ends_at ≤ now` → DONE.
  - `void Start(t, now)`: paused → `ends_at = now + remaining`; stopped or done → restart from `duration`; running → no change.
  - `void Pause(t, now)`: running → `remaining = ceil(ends_at − now)`, at least 0, then PAUSED; done → treated as Stop.
  - `void Stop(t)`: → STOPPED, `ends_at` null, `remaining` 0.
  - `int RemainingSeconds(t, now)`.
- Every mutating handler follows the same shape: begin a transaction, `BumpAsync` (lock and finished-guard), `JoinAsync` (Call 5), change, save, commit, return `ContractAsync`. Task 5 adds the notify after the commit.
- Rules:
  - `number` must be 1..plan step count, otherwise INVALID_ARGUMENT `number`: "There is no step {n}.".
  - `index` must be 0..ingredient count−1, otherwise "There is no ingredient {n}.".
  - Claim: `claimed_by` = caller (takes over). Release: clears it only when it is the caller's, otherwise FAILED_PRECONDITION "{Name} is on this step.".
  - Complete: `done_by` = caller, `done_at` = now, the claim cleared. `reopen` clears `done_*`.
  - Tick: upsert or delete the row.
  - `StartCookTimer`: give exactly one of `timer_id`, `step_number` or `label`+`minutes`. Otherwise INVALID_ARGUMENT `timer_id`: "Say which timer to start.".
    - `step_number` must be a step whose plan `minutes > 0`, otherwise "Step {n} has no timer.". It creates the step's timer (label `""`) or starts its existing one.
    - A free timer needs a `label` of 1–40 characters ("Name the timer (up to 40 characters).") and `minutes` 1–1440 ("Give the timer 1 to 1440 minutes.").
  - Pause, Reset and Stop on an unknown timer → NOT_FOUND "Timer". Reset deletes the row.

- [x] **Step 1: Write the failing tests.**
  - `CookTimersTests`: `Running_past_its_end_is_done`; `Pausing_keeps_whats_left` (start at t, pause at t+100 s on a 480 s timer → 380); `Starting_a_paused_timer_resumes_it`; `Starting_a_stopped_timer_restarts_it_full`; `Pausing_a_done_timer_stops_it`.
  - `CookSessionStepsApiTests`:
    - `Claiming_shows_you_on_the_step_and_bumps_the_version`.
    - `Taking_over_moves_the_claim`.
    - `You_cannot_release_someone_elses_claim`.
    - `Completing_records_who_and_clears_the_claim`; `Reopening_undoes_it`.
    - `Ticks_are_shared` (A ticks 3, B reads it).
    - `Acting_joins_you` (B claims without joining → B in `cooks`).
    - `Step_and_ingredient_numbers_out_of_range_are_field_errors`.
    - `Simultaneous_claims_both_land_and_the_last_one_holds`: `Task.WhenAll` of two claims from two sign-ins → both 200, the final `version` = start + 2, and the claim is one of the two.
    - `A_shorter_recipe_drops_state_past_its_end`: claim step 9, then update the recipe to 5 steps → GET ok, no step claimed, claiming 9 → 400.
  - `CookSessionTimersApiTests`:
    - `Starting_a_steps_timer_runs_it_for_the_steps_minutes`: `endTime` ≈ now + 8 min (±5 s), state RUNNING, `startedByPersonId` = caller.
    - `Pause_then_start_resumes`.
    - `Reset_removes_it`.
    - `Stop_silences_it_for_everyone` (state STOPPED from a second client).
    - `A_step_without_a_timer_cannot_start_one`.
    - `A_free_timer_needs_a_label_and_minutes`.
    - `A_free_timer_runs`.
- [x] **Step 2: Run to fail** (unit `--filter FullyQualifiedName~CookTimers`, integration `--filter FullyQualifiedName~CookSessionSteps|FullyQualifiedName~CookSessionTimers`).
- [x] **Step 3: Implement** `CookTimers`, the eight handlers, and the timer and step fields in `ContractAsync`.
- [x] **Step 4: Run to pass**, the same filters.
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh integration`. `git commit -m "Cook sessions: claim, release and complete steps, tick ingredients, shared timers"` (+ trailer).

**Notes (Task 3, as built)**

- Red: `CookTimersTests` failed to compile (no `CookTimers`); the 17 integration tests failed on the base's
  UNIMPLEMENTED. Green with the same filters (diagnostic `dotnet test`, not a verdict).
- Every mutating handler goes through one private `ChangeAsync` in `CookSessionGrpcService`: `EnsureCallerAsync`,
  then begin, `BumpAsync`, `JoinAsync`, `CookSessionStore.PlanAsync` (new: the plan as it stands, for the step and
  ingredient range checks), the change, save, commit, `ContractAsync`. A change that throws rolls back the bump too,
  so a refused action never moves the version. Task 5 adds the notify in that one place.
- `CookTimers.Pause` keeps `ceil(ends_at - now)`; `RemainingSeconds` is that while running, the kept value while
  paused, and 0 when stopped or done. A timer row starts with state 0, which `StateAt` reads as STOPPED, so a new
  timer's first Start runs it from full.
- `StartCookTimer`: "a free timer" means `label` or `minutes` was sent; giving that alongside `timer_id` or
  `step_number` (or none of the three) is "Say which timer to start." on `timer_id`. A `step_number` past the plan is
  "There is no step {n}." on `step_number`; one with no minutes is "Step {n} has no timer.". The label is trimmed
  before its 1-40 check. A step timer that is stopped or done takes the step's **current** planned minutes (capped at
  1440, the table's check) when started again, in case the recipe changed; a paused one resumes what it had.
  `started_by` changes only when Start actually starts it (not on a running timer).
- Release of an unclaimed step succeeds (and bumps). Ticking an already-ticked ingredient keeps the first ticker.
- `CookSessionStepsApiTests.Simultaneous_claims_both_land_and_the_last_one_holds` checks version = start + 2: Mum's
  claim also joins her, but in the same transaction, so it is one bump.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdicts, at commit `f633a8c` (`meridian.git.sut-sha`
  f633a8c2833602dacfd89e7ee259bd500a3e4fbc61c3c5ff6cfae36e1e1d1419): `scripts/test.sh unit`, launch
  34738766676012346, `RESULT: NO VERDICT`; `scripts/test.sh integration`, launch 3552904422752710910,
  `RESULT: NO VERDICT`. The key still has no `mise` Meridian project, so the evidence cannot be read: **no verdict**.

---

### Task 4: Finish: marked cooked, extra frozen, note

**Files:**
- Create: `tests/Mise.IntegrationTests/CookSessionFinishApiTests.cs`
- Modify: `Cooking/CookSessionGrpcService.cs`

**Interfaces:**
- Consumes: `MealCooking.MarkCookedAsync` and `FreezeAsync` (Task 2), `CookSessionStore` (Task 2).
- Rules (Call 9):
  - `freeze_portions` must be 0–100 ("Freeze between 0 and 100 portions.") and `note` at most 500 characters ("Keep the note under 500 characters.").
  - `mark_cooked` or `freeze_portions > 0` from a child → PERMISSION_DENIED "Ask a parent to mark it cooked.".
  - `mark_cooked` with an entry → `MarkCookedAsync(entry, freeze_portions, today)`. It sets `marked_cooked` and `frozen_batch_id` from the returned batch. An entry already cooked → `marked_cooked` true, no batch.
  - Otherwise, `freeze_portions > 0` → `FreezeAsync(recipe title, recipe id, n, today)`.
  - State → FINISHED, `finished_at` = now, note trimmed. All of this happens in one transaction behind `BumpAsync`.
  - `today` = `Weeks.Today(clock, configuration)`.

- [x] **Step 1: Write the failing tests** (`CookSessionFinishApiTests`):
  - `Finishing_a_planned_meal_marks_it_cooked_and_freezes_the_extra`: the entry `cooked`, `GET /v1/freezer-batches` has "{title}" with 4 portions, linked to the recipe and frozen today; the session FINISHED with `frozenBatchId` set.
  - `Finishing_from_a_recipe_freezes_only_when_asked`.
  - `A_child_can_finish_but_not_mark_cooked_or_freeze` (finish {} → 200; with `markCooked` → 403).
  - `Nothing_changes_a_finished_session`: claim, tick, timer and finish afterwards → 400 "This cook session has finished.".
  - `Finishing_after_the_plan_marked_it_cooked_freezes_nothing_more` (`:cook` first, then finish with `markCooked` and 4 → still one batch).
  - `Finishing_after_the_meal_was_deleted_still_finishes` (`mealEntryId` empty).
  - `A_finished_session_frees_its_meal_for_a_new_one`: Start again on the same entry is refused only because it is now cooked, not by the unique index.
  - `The_note_is_kept`.
- [x] **Step 2: Run to fail** (`--filter FullyQualifiedName~CookSessionFinish`).
- [x] **Step 3: Implement** `FinishCookSession`.
- [x] **Step 4: Run to pass**, plus `--filter FullyQualifiedName~MealPlanApi`.
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh integration`. `git commit -m "Cook sessions: finish marks the meal cooked and freezes the extra, through the :cook code"` (+ trailer).

**Notes (Task 4, as built)**

- Red: all 9 `CookSessionFinishApiTests` failed on the base's UNIMPLEMENTED; green with the same filter plus
  `MealPlanApi` and the other `CookSession*` classes (diagnostic `dotnet test`, not a verdict).
- `FinishCookSession` goes through the same `ChangeAsync` as Task 3's handlers, so finishing also joins the caller
  (Call 5) and a refused finish never moves the version. Field checks (`freeze_portions` 0–100, the trimmed `note`
  at most 500) come first, then the parent check, then the transaction: a child's refused finish leaves the session
  active.
- The parent check is on the request, not the session: `mark_cooked` or `freeze_portions > 0` from a child is
  PERMISSION_DENIED (403) even on a recipe-only session where `mark_cooked` would be ignored.
- `mark_cooked` uses `MealCooking.MarkCookedAsync` only while the entry is still PLANNED. An entry that has since
  become a candidate or been skipped is treated like a deleted one: no mark, and `freeze_portions` still freezes
  through `FreezeAsync`. An entry already cooked from the plan sets `marked_cooked` and freezes nothing more.
- Batches are frozen on `Weeks.Today` (household zone), named after the recipe's current title and linked to it,
  for both paths.
- Extra test beyond the plan: `Finish_checks_the_portions_and_the_note` (field errors, the session stays active).
  `Nothing_changes_a_finished_session` also covers complete, pause, join and a second finish.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdict, at commit `3a0a89a` (`meridian.git.sut-sha`
  3a0a89a0d3116c8ef3b39a8b30d7d9413d874a06e7966cd6ceef92cdf1748e48): `scripts/test.sh integration`, launch
  1095922869056482470, `RESULT: NO VERDICT`. The key still has no `mise` Meridian project, so the evidence cannot be
  read: **no verdict**. No unit code changed, so the unit tier was not re-run.

---

### Task 5: The notify-only hub

**Files:**
- Create: `src/Mise.Server/Cooking/CookHub.cs`, `Cooking/CookSessionNotifier.cs`, `tests/Mise.IntegrationTests/CookHubTests.cs`
- Modify: `Program.cs` (`builder.Services.AddSignalR()`, `app.MapHub<CookHub>("/hubs/cook").RequireAuthorization(MisePolicies.Member)`), `Auth/AuthSetup.cs`, `Cooking/CookSessionGrpcService.cs` (notify after every commit), `Directory.Packages.props` + `tests/Mise.IntegrationTests/Mise.IntegrationTests.csproj` (`Microsoft.AspNetCore.SignalR.Client` 11.0.x)

**Interfaces:**
- Produces:
  - `[Authorize(Policy = MisePolicies.Member)] public sealed class CookHub(MiseDbContext db) : Hub`. Its one method is `public async Task Watch(string sessionId)`: an unknown or malformed id → `HubException("No such cook session.")`. Otherwise it adds the connection to the group `CookHub.Group(Guid id) => $"cook-session:{id}"`.
  - `public sealed class CookSessionNotifier(IHubContext<CookHub> hub, ILogger<CookSessionNotifier> log)` with `Task ChangedAsync(Guid id, long version)`, which sends `"changed"` with args `(string id, long version)`. It catches and logs failures: a notification failure never fails the RPC.
  - Auth:
    - The policy-scheme selector sends `/hubs` requests carrying an `Authorization: Bearer` header to JWT, and other `/hubs` requests to the cookie.
    - The OIDC `OnRedirectToIdentityProvider` event answers 401 (`HandleResponse()`) for paths under `/hubs`.
    - The cookie `OnRedirectToAccessDenied` answers 403 there.
  - If the browser handshake fails with "WebSockets request was expected", add `app.UseWebSockets()` before `MapHub`, and note it.

- [x] **Step 1: Write the failing tests** (`CookHubTests`). They use `HubConnectionBuilder().WithUrl(new Uri(server.BaseAddress, "hubs/cook"), o => { o.Transports = HttpTransportType.LongPolling; o.HttpMessageHandlerFactory = _ => fixture.Factory.Server.CreateHandler(); o.AccessTokenProvider = () => token; })`. Add a `MiseFixture.TokenForAsync(role)` accessor if needed.
  - `A_watcher_hears_a_claim_with_the_new_version`: Watch, claim via REST, then `changed` arrives within 5 s with `(id, version)` equal to the response's version.
  - `A_watcher_of_another_session_hears_nothing` (within 2 s).
  - `Watching_an_unknown_session_fails`.
  - `Without_a_token_the_hub_answers_401_not_a_redirect`: `POST /hubs/cook/negotiate?negotiateVersion=1` with no auth → 401, no `Location`.
  - `Every_change_is_announced`: start a session, then join, tick, start a timer and finish, collecting versions → strictly increasing, one per call.
- [x] **Step 2: Run to fail** (`--filter FullyQualifiedName~CookHub`).
- [x] **Step 3: Implement** the hub, the notifier, the registration, the auth changes and the notify calls.
- [x] **Step 4: Run to pass**, plus the whole `CookSession*` filter.
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh integration`. `git commit -m "Notify-only SignalR hub: cook sessions announce each change on /hubs/cook"` (+ trailer).

**Notes (Task 5, as built)**

- Red: all 5 `CookHubTests` failed (302 to sign-in on the unmapped `/hubs/cook`); green with the same filter, then
  with `CookSession*`, `MealPlanApi` and `Recipe*` (diagnostic `dotnet test`, not a verdict).
- `CookSessionNotifier` is a singleton (it only needs `IHubContext`). It sends after the transaction commits, from
  `ChangeAsync` (every claim, release, complete, tick, timer change and finish) and from `JoinCookSession` when it
  actually joins. A repeat join changes nothing and announces nothing. `StartCookSession` announces nothing: no page
  can be watching a session that didn't exist yet.
- `CookHub.Watch` accepts finished sessions too, so a page left open on one still opens; only an unknown or
  malformed id is refused.
- Auth: `/hubs` requests carrying `Authorization: Bearer` go to JWT (its own 401), others to the cookie. Signed out,
  the OIDC redirect is replaced by 401; a cookie member without the role gets 403, not `/denied`.
- `app.UseWebSockets()` was not added: the in-process tests use long polling, so the browser's WebSocket handshake
  is first exercised by Task 8's e2e journey. Add it there if the handshake reports "WebSockets request was expected".
- `Microsoft.AspNetCore.SignalR.Client` 11.0.1 (test project only); `MiseFixture.TokenForAsync(role)` added.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdict, at commit `b091578` (`meridian.git.sut-sha`
  b0915786f6bcb48306c496e3636eb08f74d6801c6e85052e1d72560a5977718e): `scripts/test.sh integration`, launch
  1284368061032337509, `RESULT: NO VERDICT`. The key still has no `mise` Meridian project, so the evidence cannot be
  read: **no verdict**. No unit code changed, so the unit tier was not re-run.

---

### Task 6: Web: start a session from the sheet, and the Cook tab

**Files:**
- Create: `src/Mise.Server/Web/CookEndpoints.cs` (start and join posts in this task), `Web/Components/Cooking/StartConfirm.razor`, `Web/Components/Pages/WhatCanWeMake.razor` (moved from `Cook.razor`, `@page "/what-can-we-make"`, back link "Back to recipes" on phone), `tests/Mise.EndToEndTests/CookStartJourneyTests.cs`
- Modify: `Web/MiseApiClient.cs` (all 14 cook session calls, so later tasks only consume them), `Web/StartCookingModel.cs`, `Components/Cooking/StartCookingSheet.razor`, `StartCookingPanel.razor`, `StartCookingPreview.razor` (extra-to-freeze copy), `Pages/RecipePrep.razor`, `Pages/Cook.razor` (rewritten), `Pages/Pantry.razor` (link), `Web/AppNav.cs`, `Components/Plan/TonightCard.razor`, `DayPanel.razor`, `BoardCard.razor`, `Program.cs` (`app.MapCookEndpoints()`), `tests/Mise.UnitTests/Web/StartCookingQueryTests.cs` (+), `tests/Mise.UnitTests/AppNavTests.cs`, `tests/Mise.UnitTests/Ui/CookingComponentTests.cs` (+), `tests/Mise.EndToEndTests/StartCookingJourneyTests.cs` (start=1 now confirms), `KitchenJourneyTests.cs` ("What can we make" route), `LayoutSweepTests.cs` (+ `/what-can-we-make`)

**Interfaces:**
- Produces (`MiseApiClient`): `StartCookSessionAsync(StartCookSessionRequest, ct) → CookSession`, `GetCookSessionAsync(id, ct) → CookSession?` (null on 404), `ListCookSessionsAsync(ct) → IReadOnlyList<CookSession>`, `JoinCookSessionAsync(id, ct)`, `ClaimCookStepAsync(id, n, ct)`, `ReleaseCookStepAsync(id, n, ct)`, `CompleteCookStepAsync(id, n, bool reopen, ct)`, `TickCookIngredientAsync(id, index, bool ticked, ct)`, `StartCookTimerAsync(id, string? timerId, int? step, string? label, int? minutes, ct)`, `PauseCookTimerAsync`, `ResetCookTimerAsync`, `StopCookTimerAsync(id, timerId, ct)`, `FinishCookSessionAsync(id, bool markCooked, int freeze, string note, ct)`. Every one returns the `CookSession`. FAILED_PRECONDITION and INVALID_ARGUMENT arrive as the existing `ApiValidationException` (HTTP 400), as other calls do.
- Produces (`StartCookingQuery`): `Cook string[]?` (`cook`), `CooksPosted` (`cooks_posted`), `Extra` (`extra`), `Entry` (`entry`). `StartCookingChoices` gains `IReadOnlyList<string> Cooking`, `int Extra` and `string? EntryId`. `StartCookingModel` gains `CookSession? Running` (the active session for the entry, if any). Defaults: cooking = [me] (`Person.IsMe`). With an entry, the eaters, servings and extra come from it, unless the query sets them.
- Produces (web routes, Member):
  - `POST /cook/sessions`: form = the sheet's fields + antiforgery. Under htmx → 204 + `HX-Redirect: /cook/sessions/{id}`; otherwise → 303 to it. On `ApiValidationException` → back to `/recipes/{id}/prep?…` with `error=` (no-JS), or the sheet re-rendered with the message in an `Alert` (htmx).
  - `POST /cook/sessions/{id}/join` → 303 `/cook/sessions/{id}`.
  - Both set the antiforgery check as the other form posts do.
- The sheet's Start button: `<Button … name="start" value="1" hx-post="/cook/sessions" hx-include="closest form, #start-af input" hx-swap="none">` plus, outside the GET form, `<form id="start-af" hidden><AntiforgeryToken /></form>` (Call 11). With `Model.Running` set, the button is replaced by `Alert` "{Name} is already cooking this." and a POST form "Join {Name}".
- `RecipePrep` with start=1 and no errors renders `StartConfirm`: `Card` "Ready to start", the lines "Serves 5 + 4 to freeze", "Start 5:10 pm · eat 6:30 pm" (`CookPlanText`), "Who's cooking: Mum, Dad", a `form method=post action=/cook/sessions` of hidden inputs mirroring the query, "Start cooking" (primary, lg), and "Change" (link back to the sheet without `start`). The "Start now" pin is kept as today.
- `Cook.razor` (`m-cook`):
  - `?with`/`?go` → redirect to `/what-can-we-make` with the query kept.
  - **Tonight** (`section.tonight`): tonight's dinner (`Weeks.Today`, slot 3), using `ListCookSessions` and `GetWeek`.
    - A planned recipe → h2 with its title, and "Start cooking" → `/recipes/{rid}/prep?entry={eid}`. With an active session for it → "Join {names}".
    - Otherwise → "Nothing to cook tonight", tonight's kind chip (as `MealTile` shows it), and the next planned recipe meal this week as a `.row` ("Sunday 20" / title). When that recipe links a roast guide, add the button "Set up {Weekday}'s roast" → its prep link with `entry=`.
  - **Cooking now** (one `card--plain` per active session): the `LiveChip` ("Live · 2 cooking" + avatars), the `mag--lg` and title, "Started by Dad · serves 5 + 4 to freeze" (no " + … to freeze" when 0), "Step 4 of 9" with `StepProgress`, and a primary lg block button. The button is a POST "Join Dad and Ella" (names of the cooks other than you, `CookText.JoinLabel`), or the link "Back to it" when you are already a cook.
  - **Cook something else**: the recipe search (`/recipes/_results`, as the Recipes page uses it; placeholder "Search {n} recipes"), and a `.row` link "What can we make?".
- `AppNav`: the sidebar gets `WhatCanWeMake = ("What can we make", "/what-can-we-make", Search, ["/what-can-we-make"])` and `Cook = ("Cook", "/cook", Flame, ["/cook"])`, in the order Plan, Recipes, What can we make, Cook, Shopping, … (as `flow-sitemap`). The tabs' Recipes covers `["/recipes", "/what-can-we-make"]`.

- [x] **Step 1: Write the failing tests.**
  - `StartCookingQueryTests`: `Cooking_defaults_to_me`; `Nobody_cooking_posted_means_just_me` (the API adds the caller); `A_meal_entry_prefills_eaters_servings_and_extra`; `Extra_is_0_to_100`.
  - `CookingComponentTests`:
    - `The_sheet_asks_whos_cooking_and_extra_to_freeze` (`input[name=cook]` per person, `#extra`).
    - `Start_posts_with_htmx_and_falls_back_to_get` (`button[name=start][hx-post="/cook/sessions"]`; the token sits outside the GET form).
    - `A_running_session_offers_join_instead`.
    - `Ready_to_start_mirrors_the_choices_in_a_post_form`.
  - `AppNavTests`: the sidebar order; `What_can_we_make_lights_the_recipes_tab_only_on_phone`.
  - `CookStartJourneyTests` (e2e):
    - `Starting_from_the_sheet_opens_the_session` (JS: recipe page → Start cooking → tick a second cook → Start cooking → URL `/cook/sessions/…` and the h1 is the title).
    - `Starting_without_javascript_confirms_first` (`javaScript: false`: `/recipes/{id}/prep` → Start cooking → "Ready to start" → Start cooking → session).
    - `Tonights_dinner_starts_from_the_cook_tab_with_its_servings` (plan a recipe for tonight with serves 5 + 4 extra → `/cook` → Start cooking → the sheet shows 5 and 4).
    - `A_second_person_joins_from_cooking_now` (B sees "Join Ashley" → joins → session; also no-JS).
    - `The_old_cook_address_finds_what_can_we_make` (`/cook?with=eggs` → `/what-can-we-make?with=eggs`).
  - Update `StartCookingJourneyTests`' start=1 expectations to "Ready to start".
- [x] **Step 2: Run to fail** (unit `--filter FullyQualifiedName~StartCookingQuery|FullyQualifiedName~CookingComponent|FullyQualifiedName~AppNav`; e2e `--filter FullyQualifiedName~CookStart`).
- [x] **Step 3: Implement** the client calls, the query and model changes, the sheet, `StartConfirm`, the endpoints, the Cook tab, the move, the nav, and the plan links. The session page itself is Task 7. Until then `/cook/sessions/{id}` is a minimal `CookSession.razor` with the title h1 and "Leave cook mode", which Task 7 replaces.
- [x] **Step 4: Run to pass**, the same filters, plus `--filter FullyQualifiedName~StartCooking|FullyQualifiedName~Kitchen|FullyQualifiedName~LayoutSweep` (e2e).
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Start a cook session from the sheet or the Cook tab; What can we make moves under Recipes"` (+ trailer).

**Notes (Task 6, as built)**

- Red: the unit tests failed to compile (no `Cooking`, `Extra`, `EntryId`, `StartConfirm`, `Running`), and the
  `AppNav` tests failed on the old order. Green with the same filters, then `CookStart`, `StartCooking`, `Kitchen`,
  `LayoutSweep` and `Shell` (e2e). All diagnostic `dotnet test`, not a verdict.
- The session page is `Pages/CookSessionPage.razor`, not `Pages/CookSession.razor`: a component named `CookSession`
  in `Components.Pages` hides the contract's `CookSession` from every page (Cook.razor would not compile). Task 7
  modifies `CookSessionPage.razor`.
- `CookText.cs` (`JoinLabel`, `Names`, `Live`, `Started`, `CurrentStep`, `StepOf`, `Cooks`, `StarterName`), its
  `CookTextTests`, and `Session/LiveChip.razor` and `Session/StepProgress.razor` were created here, because the Cook
  tab's "Cooking now" needs them. Task 7 extends them rather than creating them.
- `entry=` links also carry `week=` (the Saturday of the meal's week): there is no GetMealEntry, so the sheet finds the
  entry in that week (or the week before) with the existing `WeekCache`, as the move panels do.
  `StartCookingModel.PrepUrl(entry, fragment)` builds both links; `TonightCard`, `DayPanel` and `BoardCard` use it.
- With an entry, the meal's servings hold while the ticked eaters are the meal's own (the form always posts its
  eaters back); a different set works servings out from the eaters as before. Extra comes from the entry unless
  `extra=` is given; `extra` outside 0–100 is a field error ("Freeze between 0 and 100 extra portions.").
- Nobody ticked under "Who's cooking" resolves to you (the API adds the caller anyway). The sub-line under each cook is
  `PeopleText.RoleText` ("Parent", "Child, 9").
- `#start-af` (in `StartCookingPanel`, outside the GET form) is a hidden POST form with the token. The htmx Start
  includes it, and the sheet's "Join {Name}" button submits it without JavaScript (`form="start-af"` +
  `formaction`), so no form is nested in the GET form. Starting yourself twice shows "You're already cooking this."
  and "Back to it".
- `POST /cook/sessions` reads the posted form (`StartCookingQuery.FromForm`), re-loads the sheet's model and starts
  from `StartCookingModel.StartRequest()`. Both posts carry `RequireAntiforgeryTokenAttribute` explicitly (they bind
  `IFormCollection`). A refused start under htmx re-renders the sheet (`HX-Retarget: #start-panel form.start-sheet`).
- "Ready to start" also shows a roast's timeline (`CookTimeline`, not live) and a "3 kg · rare · probe 60 °C" line,
  so `KitchenJourneyTests.Starting_a_3kg_rib_eye_lays_out_the_whole_timeline` still checks the roast times there
  (now without JavaScript, since with JavaScript Start goes straight into a session).
  `StartCookingJourneyTests.The_countdown_runs_with_javascript` was removed: the start=1 timeline it watched is gone,
  and the roast countdown returns with the session timeline in Task 9 (`/cook/sessions/{id}/timeline`), whose tests
  should cover it. `CookTimelineView` is kept, unused, for Task 9.
- Cook tab: several planned dinners tonight each get their own Start/Join; a cooked recipe meal counts as nothing to
  cook. Extra e2e test beyond the plan: `A_meal_someone_is_cooking_offers_to_join_them` (Call 7 on the Cook tab and
  the sheet). The Shell sidebar check now includes "Cook".
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdicts, at commit `33e2873` (`meridian.git.sut-sha`
  33e287350e60000b4e2b43398cd2635ec661e7c2f5b469950c2c6a850cbee1e2): `scripts/test.sh unit`, launch
  781494505505002671, `RESULT: NO VERDICT`; `scripts/test.sh e2e`, launch 1291726511927747861, `RESULT: NO VERDICT`.
  The key still has no `mise` Meridian project, so the evidence cannot be read: **no verdict**. No API code changed,
  so the integration tier was not re-run.

---

### Task 7: Cook mode: one step, all steps, ingredients, timers, claims (no live yet)

**Files:**
- Create: `Web/CookSessionModel.cs`, `Web/CookText.cs`, `Web/Components/Layout/CookLayout.razor`, `Web/Components/Cooking/Session/{CookLive,CookHeader,LiveChip,StepProgress,CookStepView,CookBoard,CookStepList,CookIngredients,CookTimerCard,CookTimersAside}.razor`, `tests/Mise.UnitTests/Web/CookTextTests.cs`, `tests/Mise.UnitTests/Web/CookSessionModelTests.cs`, `tests/Mise.UnitTests/Ui/CookSessionComponentTests.cs`, `tests/Mise.EndToEndTests/CookModeJourneyTests.cs`
- Modify: `Pages/CookSession.razor` (`@layout CookLayout`; routes `/cook/sessions/{Id}`, `/cook/sessions/{Id}/steps`, `/cook/sessions/{Id}/ingredients`), `Web/CookEndpoints.cs` (action posts and `_live`), `wwwroot/css/mise.css`, `Web/Components/Ui/Icons.cs` (Pause, Close, if missing), `tests/Mise.UnitTests/Web/CookSamples.cs` (+ the `flow-cook-together` session: Mum, Dad, Ella; steps 1–3 done, Dad on 4, Ella on 8; vegetables timer running), `LayoutSweepTests.cs` (+ the three pages, seeded with a session)

**Interfaces:**
- Consumes: `MiseApiClient` cook calls (Task 6), `CookPlanText.Clock`/`Scale`, `QuantityFormatter`, `Avatar`, `Button`, `Switch`.
- Produces:
  - `public enum CookView { Step, Steps, Ingredients, Finish, Timeline }`.
  - `sealed record CookSessionModel(CookSession Session, IReadOnlyList<Person> People, Person? Me, CookView View, int Step, DateTimeOffset Now, TimeZoneInfo Zone)`, with:
    - `static int CurrentStep(CookSession s, string? myPersonId, int? asked)` (Call 4: a valid `asked` wins, then my claimed open step, then the first not done, then the last).
    - `bool CanComplete(int n)`: not done, and claimed by me or nobody.
    - `IReadOnlyList<CookTimer> Alarms` (DONE timers).
    - `string BackUrl` for the current view and step.
    - `static Task<CookSessionModel?> LoadAsync(MiseApiClient api, string id, CookView view, int? step, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)`.
  - `public static class CookText` (pure, people by id). Each method returns the copy shown:
    - `Claim(step, people, meId)`: "Dad is on this", "You're on this", "" when free.
    - `DoneBy`: "Done by Mum", or "Done by you".
    - `StepCount(n, total)`: "Step 4 of 9".
    - `ProgressLabel`: "Steps 1 to 3 done, step 4 in progress, step 8 claimed by Ella"; "All 9 steps done".
    - `LiveLabel(cooks)`: "Live · 3 cooking" (count form) and its aria "Live · 3 cooking: Mum, Dad, Ella cooking".
    - `JoinLabel`: "Join Dad and Ella".
    - `StartedBy`: "Started by Dad · serves 5 + 4 to freeze".
    - `Clause(text)`: up to the first comma, " and " or full stop, at most 32 characters with "…". "Add the mince and cook…" → "Add the mince"; "Simmer, lid ajar…" → "Simmer".
    - `TimerLabel(timer, plan)`: "Step 4 · Add the mince", or a free timer's label + " · Ella" when it is someone else's.
    - `Countdown(seconds)`: "2:41"; "1:05:00".
    - `TickedCount`: "5 of 11 ticked".
    - `ScaledFrom(ingredient, original)`: "×2.25 of 500 g".
    - `NextLabel(plan, n)`: "Next: stir in tomato paste", or "Done" on the last step.
  - `CookLive.razor`: `<div id="cook-live" class="cook-live" data-session="{id}" data-version="{v}" data-live-url="/cook/sessions/{id}/_live?view=…&step=…" data-state="active|finished">`, wrapping the header and the view's body. It is the single swap target.
  - Phone step view (`m-cook-step`, `.only-phone`):
    - The `.progress`, then the other running or done timers as `.timer--mini` links to their step.
    - `section.step` with "Step 4 of 9", the `.rule` pill, `.step__text`, and the claim line with Take over / Claim / Release (each a POST form).
    - "For this step" ingredient rows: `button.row[role=checkbox]` submit in a tick form, `.row__sub` "×2.25 of 500 g".
    - The step's `CookTimerCard`: "Start" before a timer exists; running → time, Pause and Reset; paused → Resume and Reset; done → `timer--done` "Stop alarm".
    - `nav.cook-nav`: Previous (link, hidden on step 1), All steps (link), Next/Done. Next/Done is a POST complete form with `next=` when `CanComplete`, else a link (Call 4).
    - When `Alarms` is non-empty, the `m-cook-timer-done` layout leads instead: `section.timer.timer--done[role=alert]` with "{Clause} done", "Step 6 · set by Dad", the length, "Stop alarm", then the step, then "Up next · step 7" with "Go to step 7".
  - Desktop board (`d-cook`, `.only-desktop`, `.cook-board` three columns):
    - A `CookIngredients` column grouped by step ("Step 4 · now", plus "Any step" last), with "5 of 11 ticked · grouped by step".
    - The steps column: the done and later steps as `.steplist` items, and the current one as an `article.steplist__item--current` with the claim, the rule ("8 min · timer running"), "Uses 1.1 kg beef mince", Previous and "Next: …". Each item links to `?step=n`.
    - `CookTimersAside`: "Timers" (running, paused and done timers), "Add a timer" (`<details>` holding a POST form with `label`, `minutes` and "Start timer"), "Cooks" rows ("Free · claim a step" / "Step 4 · add the mince"), and the muted line.
    - The toolbar: "Leave cook mode" (→ `/cook`), the title h1, meta "×2.25 · 9 portions (5 + 4 to freeze)" and "Eat 6:30 pm", and `LiveChip`.
  - All steps (`m-cook-all`): h1 "All steps", "{title} · 3 of 9 done" + `.progress`, `ol.steplist` with the states, avatars and Claim buttons, each step's clock time in `.steplist__time` when the plan has serve times, the "All ingredients (scaled)" row → `/ingredients`, and the bottom "Back to step 4".
  - Ingredients page: `CookIngredients` + "Back to step 4".
  - The phone header (`CookHeader`): "Leave cook mode" (icon link to `/cook`), the title as `h1.t-h3` (the desktop toolbar carries its own h1, `.only-desktop`), and `LiveChip`. The live dot is `.live__dot`.
  - Without JS, the step, steps and ingredients views carry `<noscript><meta http-equiv="refresh" content="30"></noscript>` (Call 13).
  - Routes (`CookEndpoints`, Member, antiforgery). Every form has a hidden `back` (a path under `/cook/sessions/{id}`; anything else → `/cook/sessions/{id}`).
    - `POST /cook/sessions/{id}/steps/{n}/claim|release|complete` (`complete` takes `reopen`, `next`).
    - `POST /cook/sessions/{id}/ingredients/{i}/tick` (`ticked`).
    - `POST /cook/sessions/{id}/timers/start` (`timer`, `step`, `label`, `minutes`).
    - `POST /cook/sessions/{id}/timers/{t}/pause|reset|stop`.
    - `GET /cook/sessions/{id}/_live?view=&step=` → `RazorComponentResult<CookLive>`.
    - Under htmx every form has `hx-post` (same URL), `hx-target="#cook-live"`, `hx-swap="outerHTML"`, and the endpoint returns `CookLive` for `back` (for complete with `next`: the next step). Without htmx → 303 to `back`.
    - `ApiValidationException` shows an `Alert` at the top of `#cook-live` (htmx), or `?error=` on redirect.
    - A finished session → `CookLive` renders the finished summary (Task 9 fills it; until then, "This cook session has finished." + "Back to the Cook tab").
  - CSS:
    - `.cook-mode` (full-height column; `.cook-nav` sticky at the bottom on phone).
    - `.cook-board { display: grid; grid-template-columns: minmax(16rem, 1fr) minmax(0, 2fr) 20rem; }` at desktop.
    - `.cook-board__col` scrolls independently.
    - `.steplist .rule { align-self: flex-start; }` (css-gaps).
    - Everything else uses existing classes. Check both themes (`d-cook-dark`, `m-cook-step-dark`).

- [x] **Step 1: Write the failing tests.**
  - `CookTextTests`: one `[Theory]` per method, with the exact strings above (sample: the flow session).
  - `CookSessionModelTests`: `Opens_on_my_claimed_step`; `Else_the_first_step_not_done`; `An_asked_step_wins_if_it_exists`; `I_can_complete_free_or_my_steps_only`; `Done_timers_are_alarms`.
  - `CookSessionComponentTests` (`UiRenderer`, flow sample, me = Mum):
    - `The_phone_step_matches_m_cook_step`: `.progress span` ×9 with the classes done, done, done, current, …, claimed at 8; "Dad is on this" + "Take over"; "For this step" lists "1.1 kg beef mince"; the `.cook-nav` texts are "Previous", "All steps", "Next"; the timer card says "Start".
    - `Next_is_a_link_when_someone_else_has_the_step`; `On_the_last_step_next_reads_done`.
    - `The_desktop_board_has_three_columns` (`.cook-board > *` ×3, "5 of 11 ticked · grouped by step", "Step 4 · now", "Free · claim a step").
    - `A_done_timer_leads_with_stop_alarm` ("Simmer done", "Step 6 · set by Dad", "Go to step 7").
    - `All_steps_lists_states_and_claim_buttons`.
    - `Every_control_in_cook_live_has_an_id`.
    - `No_inline_styles`.
  - `CookModeJourneyTests` (e2e). Each runs **with htmx** and **with `javaScript: false`** (`[Theory]` over `bool js`):
    - `Claim_take_over_and_release`.
    - `Tick_an_ingredient`.
    - `Next_completes_my_step_and_moves_on`.
    - `Start_pause_resume_and_reset_a_step_timer`.
    - `Add_a_free_timer_on_desktop`.
    - `All_steps_and_back`.
    - `A_bad_step_number_shows_an_alert` (POST to step 99).
    - With JS, assert the URL doesn't change on actions (htmx swap) and that focus stays on the pressed control's id.
- [x] **Step 2: Run to fail** (unit `--filter FullyQualifiedName~CookText|FullyQualifiedName~CookSessionModel|FullyQualifiedName~CookSessionComponent`; e2e `--filter FullyQualifiedName~CookMode`).
- [x] **Step 3: Implement** the model, text, layout, components, page, endpoints and CSS.
- [x] **Step 4: Run to pass**, plus `--filter FullyQualifiedName~LayoutSweep|FullyQualifiedName~Stylesheet` (e2e/unit).
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Cook mode: one step at a time on phone, three columns on desktop, claims, ticks and timers"` (+ trailer).

**Notes (Task 7, as built)**

- Red: the unit tests failed to compile (no `CookView`, `CookSessionModel`, `CookLive`, nor the new `CookText` methods).
  Green with the same filters, then `CookMode`, `LayoutSweep`, `CookStart`, `StartCooking` and `Kitchen` (e2e) and
  `Stylesheet` (unit). All diagnostic `dotnet test`, not a verdict. The e2e tests were written with the code rather
  than run red first (the page they drive did not exist, so they could only have failed on navigation).
- `CookText`, `LiveChip` and `StepProgress` came from Task 6 and were extended. `LiveChip` gains `Short` (the phone
  header's plain "Live"); `StepProgress` gains `Current`, `People` and `MeId` and then reads the whole bar out
  ("Steps 1 to 3 done, step 4 in progress, step 8 claimed by Ella"), keeping "Step 4 of 9" on the Cook tab.
  `CookText` method names differ slightly from the plan: `StartedBy(session, people)`, `LiveLabel` returns
  `(Text, Aria)`, `TimerLabel(timer, plan, people, meId)`, `ScaledFrom(ingredient, scale)`, plus `Portions`,
  `DoneCount`, `AlarmTitle`, `SetBy`, `Spoken` (aria countdowns), `Amount`/`IngredientLine` (1125 g reads "1.1 kg",
  as the renders have it) and `Doing` (the Cooks rows).
- Components beyond the plan's list, to keep each one small: `CookForm` (the htmx + plain post form with token and
  `back`), `CookClaim` (claim line), `CookNext` (Next/Done as a complete form or a link), `CookStepItems` (steplist
  items shared by All steps and the board), `CookTickForm`, `CookBackBar` ("Back to step 4").
- Ids: the phone uses `claim-4`, `tick-3`, `timer-4`, `next`, `prev`, `all-steps`; the desktop board, rendered in the
  same page, prefixes `d-` so ids stay unique. A step's claim control keeps `claim-{n}` whatever it says (Take over,
  Release, Claim, Undo) and a step timer's main control keeps `timer-{n}` (Start, Pause, Resume, Stop alarm), so htmx
  puts focus back on it after the swap. A done step's claim control is "Undo" (complete with `reopen`), which the
  plan did not name.
- Next with htmx moves to the next step in place and sets `HX-Replace-Url` to `?step=n`, so a refresh and the live
  re-fetch stay on that step (the other actions keep the address, as planned). On the last step "Done" goes to
  `/cook/sessions/{id}/finish`. That route exists now with a placeholder body ("{title} · n of m done" and "All
  steps"); Task 9 fills it with the finish screen. `CookView.Timeline` has no route yet (Task 9).
- On desktop only the step view is the three-column board; All steps and Ingredients are a single column with the
  same header as on the phone (one visible h1 per layout either way).
- The timer done layout leads with one alarm section per DONE timer, then the step, then "Up next · step 7"; the
  step's ingredients and timer card are left out while an alarm sounds, as in `m-cook-timer-done`. DONE is also
  derived at render time (RUNNING past its end), and a paused timer is `.timer--paused` (new, dashed outline).
- A refused action shows its message: the API's field messages, or its status message ("This cook session has
  finished."); NOT_FOUND (a timer someone reset) reads "That isn't there any more: someone may have reset it. Have
  another look." A finished session renders "This cook session has finished." and "Back to the Cook tab", never the
  error.
- `CookStartJourneyTests` now looks for `h1:visible`: cook mode has the phone header's h1 and the desktop toolbar's.
- The sweep's `SweepRecipe` starts a session on its roast (2 kg, now) and sweeps `/cook/sessions/{id}`, `/steps` and
  `/ingredients`.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdicts, at commit `040cb89` (`meridian.git.sut-sha`
  040cb894a1e02604d1a4db6bb1ed754f403bcf16624bbba3fa32afac75118d9b): `scripts/test.sh unit`, launch
  273924659549180155, `RESULT: NO VERDICT`; `scripts/test.sh e2e`, launch 3894361746819636304, `RESULT: NO VERDICT`.
  The key still has no `mise` Meridian project, so the evidence cannot be read: **no verdict**. No API code changed,
  so the integration tier was not re-run.

---

### Task 8: Live: `cook-live.js`, countdowns, chimes and wake lock

**Files:**
- Create: `wwwroot/js/signalr.min.js` (vendored, Call 14), `wwwroot/js/cook-sound.js`, `wwwroot/js/cook-live.js`, `tests/Mise.EndToEndTests/CookLiveJourneyTests.cs`
- Modify: `wwwroot/js/roast-timer.js` (use `miseCook.chime`/`keepAwake`), `Components/App.razor` (`cook-sound.js` before `roast-timer.js`), `Layout/CookLayout.razor` (`signalr.min.js`, `cook-live.js`, deferred), `Cooking/Session/CookTimerCard.razor` and `CookTimersAside.razor` (`data-timer-end="{ISO}"`, `data-timer-state`, `data-timer-id`), `tests/Mise.IntegrationTests/StaticAssetsTests.cs` (+ the three scripts are served and `signalr.min.js` carries its version line)

**Interfaces:**
- Consumes: the hub (`Watch`, `changed`) from Task 5, and the `#cook-live` data attributes from Task 7.
- `cook-live.js` behaviour (an IIFE, no globals but what it reads):
  - **Connect.** On DOMContentLoaded, with `#cook-live[data-state=active]`, build `new signalR.HubConnectionBuilder().withUrl("/hubs/cook").withAutomaticReconnect([0, 2000, 5000, 10000, 30000]).build()`. On start and on `onreconnected`, call `invoke("Watch", id)` and then `refresh()`.
  - **Refresh.** On `changed(id, v)` with `v > Number(root.dataset.version)`, call `refresh()`: `htmx.ajax("GET", root.dataset.liveUrl, { target: "#cook-live", swap: "outerHTML" })`, debounced to at most one request in flight plus one queued. After each swap (`htmx:afterSwap` on `#cook-live`), re-read the root. A page that turns visible again (`visibilitychange`) also calls `refresh()`.
  - **Keep the step.** The fragment URL keeps the viewer's `step`. After a swap, the address bar is not changed.
  - **Count down.** Each second, every `[data-timer-end]` with `data-timer-state=running` gets its `.timer__time` set to `m:ss`, and its aria-label kept in step ("… 2 minutes 41 seconds left"). At ≤ 0 it switches to `timer--done`, calls `miseCook.chime()` and calls `refresh()` once, so the server renders "Stop alarm" and the timer-done layout. DONE timers (`data-timer-state=done`) chime every 10 s while the page is visible, up to 2 min (Call 15).
  - **Stay awake.** `miseCook.keepAwake()` while the session is active, re-requested on visibilitychange.
  - **Fail quietly.** With no `signalR` or no `htmx`, nothing happens, and the page keeps working as plain posts.
- `cook-sound.js`: `window.miseCook = { chime: function () {…}, keepAwake: function () {…} }`, both moved verbatim from `roast-timer.js`.

- [x] **Step 1: Vendor the client.** `npm pack @microsoft/signalr@<version>` into the scratchpad, copy `package/dist/browser/signalr.min.js`, and prepend `/*! @microsoft/signalr <version> · MIT · vendored for ADR-0004 */`. Record the version in the notes, or the Call 14 fallback if npm can't reach the registry.
- [x] **Step 2: Write the failing tests** (`CookLiveJourneyTests`, two signed-in contexts on one session, both with JS):
  - `A_claim_shows_on_the_other_phone_without_a_reload`: B claims step 5 → A's page shows "{B} is on this" in the steps list within 3 s. Check that A's `page.Url` is unchanged, and that a `window.__marker` set before the claim is still there (no reload).
  - `A_tick_and_a_completed_step_reach_the_desktop`.
  - `A_timer_counts_down_on_both_screens`: start step 2's timer on A → B's `.timer__time` changes between two reads 1.5 s apart.
  - `Stop_alarm_silences_every_screen`: seed a 1-minute free timer, wait for DONE, A presses Stop alarm → B's `.timer--done` is gone within 3 s.
  - `A_phone_that_was_offline_catches_up_when_it_reconnects`: `B.Context.SetOfflineAsync(true)`, A completes a step, `SetOfflineAsync(false)` → B shows it within 35 s.
  - `The_live_chip_counts_the_cooks`: "Live · 2 cooking".
  - `Wake_lock_is_requested`: stub `navigator.wakeLock.request` with `AddInitScriptAsync` and assert it was called.
  - `Roast_timeline_still_chimes` (the `roast-timer.js` regression: the `miseCook` global exists on `/recipes/{id}/prep`).
- [x] **Step 3: Run to fail** (e2e `--filter FullyQualifiedName~CookLive`).
- [x] **Step 4: Implement** `cook-sound.js`, `cook-live.js`, the timer data attributes and the script tags.
- [x] **Step 5: Run to pass**, plus `--filter FullyQualifiedName~CookMode|FullyQualifiedName~StartCooking` (e2e) and `--filter FullyQualifiedName~StaticAssets` (integration).
- [x] **Step 6: Build, verdicts, commit.** `scripts/test.sh integration`, `scripts/test.sh e2e`. `git commit -m "Live cook mode: hub notifications re-fetch the screen, shared countdowns, chimes and wake lock"` (+ trailer).

**Notes (Task 8, as built)**

- Vendored `@microsoft/signalr` **11.0.0** (`npm pack`, `package/dist/browser/signalr.min.js`, MIT), with the version
  line prepended and its `sourceMappingURL` line dropped (the map is not vendored, so it would only 404). No Call 14
  fallback was needed.
- Red: `StaticAssetsTests` failed for `cook-sound.js` and `cook-live.js` (404); all 8 `CookLiveJourneyTests` failed
  (nothing live). Green with the same filters, then `CookMode`, `StartCooking`, `CookStart` and `LayoutSweep` (e2e),
  `CookHub` + `StaticAssets` (integration) and the whole unit project. All diagnostic `dotnet test`, not a verdict.
  `CookSessionComponentTests.Timers_carry_what_cook_live_counts_down_by` and `A_done_timer_rings_from_its_end_time`
  were written after the attributes; a mutation (dropping the aside's `data-timer-end`) turns the first red.
- Built differently from the plan:
  - **`Watch` answers the session's version** (`Task<long>`; it joins the group first, then reads, so nothing falls
    between). The plan's "Watch, then `refresh()`" re-fetched on every connect, and that re-fetch could land after a
    quick first action and wipe its answer (`CookModeJourneyTests.A_bad_step_number_shows_an_alert` caught it: the
    alert vanished). Now the page re-fetches only when it is behind: a change while it loaded, or while it was
    offline. ADR-0004 D1 says so; `CookHubTests.Watch_answers_the_version_it_is_watching_from` pins it.
  - **No re-fetch while an action is out.** A `changed` can reach the page before the answer to the action that
    caused it. A re-fetch swapped in first left the action's answer nowhere to land (its target was the old
    `#cook-live`), so Next stayed on the old step (`A_phone_that_was_offline_catches_up_when_it_reconnects` caught it
    once). `cook-live.js` tracks the htmx requests that target `#cook-live`, holds or drops a re-fetch while one is
    out, and tries again 250 ms later. An answer older than the version on screen is never swapped in.
  - The countdown ticks **every 250 ms**, not every second: with a 1 s tick a fresh timer could read "5:00" for
    nearly 2 s on the other screen (the tick's phase plus the ceiling), which `A_timer_counts_down_on_both_screens`
    showed. Text and aria-label are written only when they change.
  - The countdown attributes are `data-timer-id`, `data-timer-state` (`running|paused|done|stopped|none`),
    `data-timer-end` (UTC ISO) and `data-timer-aria` (the label with `{left}`), on the step's timer card, the desktop
    timers, the phone's mini chips and the timer done alarm. A timer that reaches zero turns `timer--done`, chimes
    and re-fetches (up to 3 tries per run, in case the server's clock is a moment behind).
  - Also re-fetches on the window's `online` event. While someone is typing in a field inside `#cook-live` (Add a
    timer), the re-fetch waits for them to leave it; an open "Add a timer" stays open through a re-fetch. A page that
    swaps to `data-state=finished` stops watching (Task 9 relies on it).
  - `cook-sound.js` keeps `chime` and `keepAwake` verbatim; `roast-timer.js` no longer clears the lock on
    visibilitychange, as the lock's own `release` event already does.
  - `app.UseWebSockets()` was not needed: the browser connects over WebSockets through `MapHub` as it is.
  - `Stop_alarm_silences_every_screen` waits for a real 1-minute timer (about 60 s): free timers are whole minutes.
- `StartCookingJourneyTests.The_sheet_opens_over_the_recipe_and_retimes_with_htmx` failed once in four diagnostic
  runs and passed on the other three; that page loads no cook mode script (only `cook-sound.js` via `roast-timer.js`),
  so it looks like an existing flake. Recorded here for the phase sweep.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto changed, so `buf` was not re-run.
- Verdicts, at commit `baeafa5` (`meridian.git.sut-sha`
  baeafa5d3b679bd6bfee21726fdc1d35cbdcc85ce7dd665c5f42af21dcd4aaba): `scripts/test.sh integration`, launch
  1834015459250962287, `RESULT: NO VERDICT`; `scripts/test.sh e2e`, launch 4554381820083491564, `RESULT: NO VERDICT`;
  `scripts/test.sh unit`, launch 817765070693500084, `RESULT: NO VERDICT`. The key still has no `mise` Meridian
  project, so the evidence cannot be read: **no verdict**.

---

### Task 9: Finish screen, session timeline, docs and the phase sweep

**Files:**
- Create: `Web/Components/Cooking/Session/CookFinish.razor`, `tests/Mise.EndToEndTests/CookFinishJourneyTests.cs`
- Modify:
  - `Pages/CookSession.razor` (+ `/cook/sessions/{Id}/finish`, `/cook/sessions/{Id}/timeline`) and `Web/CookEndpoints.cs` (`POST /cook/sessions/{id}/finish`).
  - `Components/Cooking/CookTimelineView.razor`: take `(Recipe, RoastProfile?, CookPlan, string BackHref, DateTimeOffset Now, TimeZoneInfo Zone)` instead of `StartCookingModel`. Its only remaining caller is the session timeline. If `RecipePrep` no longer uses it after Task 6, say so.
  - `Web/CookText.cs` (+ `ReadyHeading(slot?)` and `FinishedLine`).
  - `tests/Mise.UnitTests/Ui/CookSessionComponentTests.cs` (+), `tests/Mise.UnitTests/Web/CookTextTests.cs` (+), `LayoutSweepTests.cs` (+ finish and timeline).
  - `CLAUDE.md`: a "Cook sessions" architecture bullet (service, the inputs-not-snapshot rule, the version lock, the hub per ADR-0004, `cook-live.js`, Finish → `MealCooking`) and the Cook tab / What can we make routes.
  - This plan (notes).

**Interfaces:**
- `CookFinish` (`m-cook-finished`), a POST form to `/cook/sessions/{id}/finish`:
  - The `.progress` and `h2.t-display` `CookText.ReadyHeading` ("Dinner's ready"), with the muted `FinishedLine`: "All 9 steps done by Mum, Dad and Ella. 5 to eat, 4 portions to freeze." When steps are not all done: "7 of 9 steps done by Mum and Dad. 5 to eat." Leave out ", N portions to freeze" when the extra is 0.
  - For a parent: the `.row` "Mark as cooked" / "Ticks it off on the plan" with a `Switch` (`name=cooked`, on; shown only with a meal entry), and the freezer `card--plain k-freezer` "4 extra portions to the freezer" / "New batch: {title}, frozen today" with the `.check-row` "Freeze 4 portions" (`name=freeze value={extra}`, checked). The card is shown only when the extra is > 0.
  - For a child: the muted line "Ask a parent to mark it cooked." instead.
  - The `.field` "How was it?" `<span class="muted">Optional</span>`, textarea `#note`, placeholder "Sam asked for seconds", maxlength 500.
  - "Done" (primary, lg, block).
  - The POST maps to `FinishCookSessionAsync(markCooked: cooked == "on", freeze: freeze ?? 0, note)` and then goes 303 to `/cook/sessions/{id}/finish`, which for a FINISHED session renders the read-only summary: heading, line, "Frozen: {n} portions" when there is a batch, the note, and "Done" → `/cook`. Under htmx it swaps `#cook-live`.
  - The step page's last "Done" (Task 7) goes to `/finish`.
  - Other cooks' screens, on the `changed` that follows, render the finished summary (`CookLive` with `data-state=finished`; `cook-live.js` stops watching).
- Session timeline (`m-roast-timeline` inside cook mode): `/cook/sessions/{id}/timeline` → `CookTimelineView` from the session's plan, with `LiveChip`. It is linked as a `.row` "Roast timeline" from All steps and the desktop aside when `plan.Roast` is set.

- [x] **Step 1: Write the failing tests.**
  - `CookTextTests`: `ReadyHeading` for each slot and for none; `FinishedLine` (all done / some done / no extra).
  - `CookSessionComponentTests`: `Finish_matches_m_cook_finished_for_a_parent`; `A_child_sees_no_cooked_or_freeze_controls`; `No_freezer_card_without_extra`; `A_finished_session_is_a_read_only_summary`.
  - `CookFinishJourneyTests` (e2e, `[Theory]` over `js`):
    - `Finishing_a_planned_meal_marks_it_cooked_and_fills_the_freezer`: plan a recipe tonight with serves 5 + 4 → start from the Cook tab → Next through every step → Done → the finish screen → Done. `/freezer` lists "{title}" with "4 left", and the plan's tonight shows it cooked.
    - `The_other_cook_sees_dinners_ready` (JS only, two contexts).
    - `A_child_finishes_without_freezing`.
    - `The_roast_timeline_opens_from_all_steps`.
  - `LayoutSweepTests`: the finish and timeline pages added.
- [x] **Step 2: Run to fail** (unit `--filter FullyQualifiedName~CookText|FullyQualifiedName~CookSessionComponent`; e2e `--filter FullyQualifiedName~CookFinish`).
- [x] **Step 3: Implement** `CookFinish`, the routes, the `CookTimelineView` change and the `CookText` additions.
- [x] **Step 4: Spec sweep.** Re-read the spec's "Live cooking" bullets and this plan's Calls 1–15, and tick each against what was built. Check every cook screen in the dark theme, through a throwaway Playwright screenshot test as phase 4 Task 7 did (deleted before commit): Cook tab, step, all steps, timer done, desktop board and finished, at 320, 390 and 1280 px. Fix any bright fill. Update `CLAUDE.md`. Record what was checked.
- [x] **Step 5: Full tiers, commit.** `dotnet build Mise.slnx`, `buf lint`, `buf breaking`; `scripts/test.sh all`; record every VERDICT block. `git commit -m "Cook sessions: dinner's ready, freeze the extra, roast timeline in cook mode; phase 5 sweep and docs"` (+ trailer).

**Notes (Task 9, as built)**

- Red: the unit tests failed to compile (no `CookText.ReadyHeading`/`FinishedLine`, no `CookSessionModel.IsParent`,
  `Slot`, `FrozenBatch`, `Recipe`, `Profile`). Green with the same filter plus `CookingComponent`, `CookSessionModel`,
  `Stylesheet` and then the whole unit project. The e2e tests (`CookFinish`) were written with the code rather than run
  red first, as in Task 7 (the pages they drive were placeholders), then green with `CookFinish`, `LayoutSweep`,
  `CookMode`, `CookStart` and `StartCooking`. All diagnostic `dotnet test`, not a verdict.
- Built differently from the plan:
  - `CookSessionModel.LoadAsync` takes `isParent` (from the role claim, `PlanView.IsParent`) and loads what the view
    needs: for Finish or a finished session, the meal entry's slot and the frozen batch; for the timeline, the recipe and
    its roast profile. Sessions carry no slot (`CookSession` 19+ stays free), so the slot is found by reading the week of
    the plan's serve time, then the week the session started in. An entry outside both reads "Ready to eat".
  - "Frozen: 4 portions" reads the batch (`ListFreezerBatches`, empty ones included), falling back to the session's
    extra. The summary also says "Marked as cooked on the plan" when it was, and the note sits in a
    `.cook-finish__note` block quote.
  - `FinishedLine` names whoever did a step, in the order they joined; with no step done it is "0 of 3 steps done.
    4 to eat." (no "by").
  - `CookTimelineView` takes `(Recipe, Profile, Plan, BackHref, BackLabel, Now, Zone)`: `BackLabel` was added for
    "Back to step 4". It no longer renders a `PageHeader` (cook mode's `CookHeader` carries the h1 and the Live chip) or
    the "Change weight" / "Change" chip, as a session's weight and serve time are fixed once it starts. `RecipePrep` has
    not used it since Task 6 (`start=1` is "Ready to start"), so the session timeline is its only caller.
  - The timeline has the single-button "Back to step N" bar, not the render's Previous / All steps / Next.
  - "Roast timeline" rows: `#roast-timeline` (All steps) and `#d-roast-timeline` (the desktop aside), shown only when
    `plan.Roast` is set, with "Serve 6:30 pm" as the sub-line.
  - The e2e checks the freezer's `.item-amount` "4 portions" (what `/freezer` shows), not the plan's "4 left", and the
    day page's "Had it" chip for "cooked".
  - The timeline's time column is 76 px and `nowrap` (it was 68 px, so "10:59 am" wrapped).
- Spec sweep: the spec's "Live cooking" bullets (cook session service, live updates, every screen including finished
  and roast timeline, wake lock) and Calls 1 to 15 were checked against the code: each is built, with Call 10 (one
  finish form, the freeze check-row checked by default, the switch only for a meal entry, the heading by slot) and
  Call 13 (no refresh on the finish page) landing in this task.
- Dark theme: a throwaway Playwright screenshot test (deleted before commit) shot the Cook tab, step, all steps,
  ingredients, timer done, desktop board, finish form, finished summary and roast timeline at 320, 390 and 1280 px in
  the dark theme. No bright fills beyond the design's primary buttons and kind magnets; the timeline's wrapping time
  column was the only fix.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. `buf lint` clean; `buf breaking` against a `git archive main buf.yaml
  proto` export clean (no proto changed).
- Verdicts, at commit `7031afa` (`meridian.git.sut-sha`
  7031afa923514a2573abfe38c3b19c5e54cef36db75492bb3497758e608fdcc4), `scripts/test.sh all`: unit, launch
  1062328956711290592, `RESULT: NO VERDICT`; integration, launch 4600167793549805306, `RESULT: NO VERDICT`; e2e, launch
  705882313800380200, `RESULT: NO VERDICT`. The key still has no `mise` Meridian project, so the evidence cannot be
  read: **no verdict**.

---

## Self-review notes

- **Spec coverage.**
  - ADR-0004: Task 1.
  - `CookSessionService` Start (recipe or meal entry, servings, weight, doneness, serve time, cook person ids): Task 2. Join: Task 2. ClaimStep, ReleaseStep, CompleteStep, StartTimer, PauseTimer, ResetTimer (plus StopTimer for "Stop alarm"): Task 3. Finish through the `:cook` code, extras to a freezer batch: Tasks 2 (`MealCooking`) and 4.
  - Scaled ingredients per step: Task 1. Computed step timers come from phase 4's `CookPlanner`.
  - Notify-only hub with cookie auth and a group per session: Task 5. `cook-live.js` and the htmx re-fetch: Task 8. Timers counted client-side from server-stored times: Tasks 3 and 8. Wake lock and chimes: Task 8.
  - Screens. Cook tab (tonight, in progress, join): Task 6. Start sheet who's cooking and extra: Task 6. Phone step with Previous / All steps / Next, step ingredients, timer, claims and mini timers: Task 7. Desktop three columns: Task 7. All steps: Task 7. Timer done: Tasks 7 and 8. Finished: Task 9. Roast timeline: Task 9.
  - No-JS: every task's e2e runs its new actions both ways, and Calls 11 and 13 cover start and refresh.
- **Interface consistency.** `CookSessionStore.BumpAsync`/`JoinAsync`/`ContractAsync` are defined in Task 2 and used in Tasks 3–5. `MealCooking.MarkCookedAsync(entry, portions, frozenOn, ct)` is defined in Task 2 and used in Task 4. The `MiseApiClient` calls are all defined in Task 6 and used in Tasks 7 and 9. `CookView` and `CookSessionModel` are defined in Task 7 and extended in Task 9. `#cook-live` and its `data-*` are defined in Task 7 and consumed in Task 8. `CookText.Clause` is used by the timer labels (Task 7) and "Simmer done" (Task 7).
- **Proportion.** The tasks name signatures, rules, copy and tests. Handler and component bodies are left to the implementer.
