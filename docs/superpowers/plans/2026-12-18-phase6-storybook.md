# Phase 6: BlazingStory component catalogue Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A dev-only `ui/Mise.Stories` BlazingStory project that renders every `Web/Components/Ui/*` component, and the key screens built from them, with the SCREENS-SPEC sample data, in light and dark side by side. It builds with `Mise.slnx`, never reaches the runtime image, and CLAUDE.md documents it.

**Architecture:** `ui/Mise.Stories` is a Blazor Web App that references `src/Mise.Server` and hosts BlazingStory's explorer with `BlazingStoryServerComponent<IndexPage, IFramePage>` in **interactive server** mode. BlazingStory has no static-SSR host: its explorer, args panel and preview iframe are an interactive Blazor app. ADR-0005 records that gap and confines the interactive host to the catalogue (dev-only, so ADR-0002 D1 still holds for `Mise.Server`). The Ui components have no event handlers, so they render the same markup in the catalogue as on the page. Every story renders inside a decorator layout (`ThemePair`, the `BlazingStoryApp.DefaultLayout`) that renders the story body twice, in `<div class="mise story-theme" data-theme="light">` and `data-theme="dark"`. Screen stories use `ThemeStack` instead, which puts the two copies one above the other. The iframe loads the real `mise.css` and Rubik font, embedded in the Stories assembly from `src/Mise.Server/wwwroot` and served at `/mise-assets/…`. It also loads `stories.css` (the pane layout) and `stories.js`, which stops form posts and link clicks inside a story. htmx and the app's own scripts are not loaded: the catalogue shows how things look, and the app's e2e suite tests how they behave. Screen stories take their data from the unit tests' `PlanSamples`/`CookSamples` (linked source files) and a new `StorySamples`, with a fixed clock at Saturday 19 December 2026, 5:30 pm Brisbane.

**Tech Stack:** .NET 11, BlazingStory `1.0.0-preview.97` (net11.0 build, already in the NuGet cache), Blazor Web App (interactive server, catalogue only), xUnit v3, Playwright for .NET against `WebApplicationFactory<Mise.Stories.Program>` on Kestrel, Testcontainers (the Playwright browser server).

**Spec:** `docs/superpowers/specs/2026-12-18-fridge-door-redesign-design.md`: goal 7, the "Design system" paragraph ("a `ui/Mise.Stories` BlazingStory project (dev-only, its own interactive render mode, never deployed) gets one story per component state, rendering the same Razor components the app uses (`Web/Components/Ui/*`)"), and "Decisions from the builder check" ("6 BlazingStory catalogue"). Design references: `src/Mise.Server/wwwroot/css/mise.css` (canonical since phase 1), `docs/design/SCREENS-SPEC.md` ("Sample data (use exactly)", "Icon set"), and the renders in `docs/design/screens/*.dc.html` for each state's copy. A working precedent for the host, on this machine and outside the repo, is `/home/ubuntu/meridian/ui/Meridian.Stories` (`Program.cs`, `Components/App.razor`, `Components/Pages/IndexPage.razor`, `IFramePage.razor`). Copy its shape, but leave out MudBlazor and the theme-sync interop. Meridian's E2E `Stories/StoriesSmokeTests.cs` shows the story URL form `/?path=/story/<slug>`.

## Global Constraints

- **ADR-0002 is unchanged for the app.** No `@rendermode`, `AddInteractive*`, circuit or WebAssembly anywhere under `src/`. Interactive server rendering exists only in `ui/Mise.Stories`, under ADR-0005. Story files never add `@rendermode` (the host page sets it once) and never add `@onclick` or other event handlers to Mise components.
- **Dev-only.** `ui/Mise.Stories` is never copied into the `Dockerfile` (which copies `src/Mise.Contracts` and `src/Mise.Server` only), is not in `Mise.AppHost`, and has `<IsPublishable>false</IsPublishable>` and `<IsPackable>false</IsPackable>`. `Mise.Server` never references BlazingStory. Guarded by `StoriesProjectTests` (Task 1).
- **No proto, no migration, no API change.** Phase 6 needs none (phase 5's proto comments already say so). `buf lint` stays clean because nothing under `proto/` changes.
- Packages: add `<PackageVersion Include="BlazingStory" Version="1.0.0-preview.97" />` to `Directory.Packages.props` under a `<!-- Stories (dev-only) -->` comment. No other new package.
- Warnings are errors: every task ends with `dotnet build Mise.slnx` at 0 warnings and 0 errors. If BlazingStory's generated code or package raises a warning, suppress **that code only** in `ui/Mise.Stories/Mise.Stories.csproj` (`<NoWarn>$(NoWarn);CODE</NoWarn>`), with a comment saying why. Never suppress one in `Directory.Build.props`.
- Stories render the **real** components with SCREENS-SPEC data. Copy is the renders' copy: sentence case, Australian English, no emoji, no lorem, no `test`/`foo`, no GUIDs. People are Mum, Dad, Ella and Sam. Story names are sentence case ("Primary", "With icon", "Child view") and unique within their file.
- Raw colours stay in `mise.css` custom-property declarations only. `stories.css` uses `var(--…)` tokens and spacing literals, and no colour literals.
- One stories file per component, holding **exactly one** `<Stories>` block (BlazingStory indexes only the last block in a file). Ui component stories live at `ui/Mise.Stories/Stories/Ui/<Component>.stories.razor` with `@attribute [Stories("Ui/<Component>")]`. Screen stories live at `ui/Mise.Stories/Stories/Screens/<Name>.stories.razor` with `@attribute [Stories("Screens/<Name>")]` and `<Stories … Layout="typeof(ThemeStack)">` (BlazingStory ignores `@layout`; see Task 5 notes).
- Commits go on branch `fridge-door` only. Never push, never deploy, never touch `main`. Commit messages end with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01FUr7UTBr8xeXHDPKhnrrPh
  ```
- **Test verdicts** (binding on every worker, verbatim from the user's standing instructions): "On any repo that streams its test runs into Meridian (Meridian itself, Forge), there is exactly one acceptable way to answer "did the tests pass": 1. Run the tier through the sanctioned wrapper so the results stream into Meridian. 2. Read the pass/fail back from Meridian — the ===== VERDICT (from Meridian) ===== block the wrapper prints (launch id, results: N total · N passed · N failed, RESULT:), or the launch itself via the API/MCP. 3. Report it by quoting the launch id and meridian.git.sut-sha. Reading a local file or console line to establish that verdict is prohibited. Not a .trx, not .ci-trx/raw/*.trx.notaverdict, not <Counters>, not run.json, not a coverage file, not an xUnit Passed!/Failed! line, not a dotnet exit code, not a task notification's exit code. If there is no verdict, the answer is "no verdict." This binds every worker you spawn. A worker that cannot run tiers reports "builds clean, tiers not run, no Meridian verdict" — never a bare N/N passed."
  Use `dotnet test --filter …` for red/green while working, never as the result. Each task's last step runs the affected tiers through `scripts/test.sh <tier>` and records the VERDICT block (launch id, `meridian.git.sut-sha`) under "Notes (Task N, as built)" at the end of the task, along with anything built differently from the plan. A missing block or `RESULT: NO VERDICT` is recorded as "no verdict". Every run in phases 1–5 ended that way, because the key has no `mise` Meridian project.

## Calls made without the user (asleep; noted for review)

1. **Interactive host for the catalogue only (ADR-0005).** BlazingStory cannot serve static SSR, so the catalogue runs BlazingStory's interactive server host. This is allowed because the catalogue is dev-only and never deployed. The gap is real and written down: in the catalogue, htmx swaps, `panel.js`, `board.js`, roast and cook timers, and form posts do not run. The app's e2e suite keeps covering them. Revisit if BlazingStory gains a static-SSR mode, or if a Ui component ever needs its own interactivity.
2. **Light and dark side by side, not a toolbar switch.** The `ThemePair` decorator renders each story twice, light and dark. That puts both themes in every story without depending on an undocumented BlazingStory addon API. Each `.story-theme` pane has `transform: translateZ(0)`, so `position: fixed` overlays (sheets, drawers, dialogs) stay inside their own pane. The cost is that ids appear twice in the preview document, once per pane. Stories are not interactive, so the duplicates do no harm, and the e2e tests always scope their queries to a pane.
3. **The real stylesheet, embedded.** `mise.css` and `rubik-latin-wght-normal.woff2` are compiled into the Stories assembly as embedded resources (`<EmbeddedResource Include="../../src/Mise.Server/wwwroot/…" LogicalName="…" />`) and served by `MiseAssets.Map(app)` at `/mise-assets/css/mise.css` and `/mise-assets/fonts/rubik-latin-wght-normal.woff2` (the CSS's `../fonts/` URL resolves there). This needs no content-root path, so it works the same from `dotnet run` and from the test bin. It also avoids the referenced web app's static assets being swallowed by BlazingStory's catch-all route, which is the Meridian lesson in its `Program.cs`. It is never a copy that drifts: every build embeds the current file.
4. **Sample data is shared, not copied.** `ui/Mise.Stories` compiles `tests/Mise.UnitTests/Web/PlanSamples.cs` and `CookSamples.cs` as linked files (`<Compile Include="../../tests/Mise.UnitTests/Web/PlanSamples.cs" Link="Samples/PlanSamples.cs" />`). They stay `internal` in namespace `Mise.UnitTests.Web` and become internal to the Stories assembly. Data those files lack (freezer, pantry, shopping, people with allergies) goes into `ui/Mise.Stories/Samples/StorySamples.cs`, with the values copied exactly from SCREENS-SPEC. If a linked file needs a `Mise.Server` internal, add `<InternalsVisibleTo Include="Mise.Stories" />` to `Mise.Server.csproj` beside the two that exist, and say so in the notes.
5. **A fixed clock.** `StoriesHost` registers `FixedClock : TimeProvider` with `GetUtcNow()` = `2026-12-19T07:30:00Z` (5:30 pm Saturday in Brisbane). It also adds in-memory configuration `Mise:TimeZone=Australia/Brisbane`, so `FreezerList` (which injects `TimeProvider` and `IConfiguration`) shows "4 months old" on the korma every day of the year. Screen models are built with explicit dates (`PlanSamples.Saturday`, `CookSamples.FlowNow`), never with `DateTime.Now`.
6. **Which screens get stories** (the "key composite views"): `PlanBody` (phone parent, phone child, empty week, desktop board), `DayPanel` (Sunday roast, Thursday vote), `StartCookingPanel` (bolognese, rib eye roast), `CookTimelineView` (rib eye), `CookLive` (step, all steps, ingredients, timer done, finished), `ShoppingListView` (parent, child), `PantryList`, `FreezerList` (parent, child), `PeopleList`, `MethodList` (bolognese, rib eye with guide). Layouts (`MainLayout`, `CookLayout`) and routable pages are left out: they inject `MiseApiClient` and read `HttpContext`, which the catalogue does not have. Revisit if the shell needs visual review on its own.
7. **Phone and desktop screens are checked at their viewport.** Mise switches layouts with a media query at 64rem, so a pane cannot fake a phone. Screen story names start with "Phone" or "Desktop". The e2e sweep opens "Phone …" stories at 390×844 and everything else at 1440×900.
8. **No parameter descriptions in the Docs tab.** BlazingStory reads them from XML docs. Turning on `GenerateDocumentationFile` for `Mise.Server` would add CS1591 to every public type in the runtime project. It is left off (YAGNI). The args controls still work.
9. **How to run it.** `dotnet run --project ui/Mise.Stories` (http://localhost:5610, from `Properties/launchSettings.json`). It is not wired into Aspire: it needs no Postgres or OIDC, and Aspire is for running the app.
10. **No new user actions.** Phase 6 adds no endpoint to the app, so it has no htmx or form-post journeys. The one behaviour it adds is that `stories.js` keeps every click and submit in the catalogue, and that is pinned in e2e (Review Focus 1).

## Review Focus

1. **Someone clicks a button or link inside a story.** Stories render real `<form method="post" action="/plan/…">` and `<a href="/recipes/…">`. Without a guard, the preview iframe would navigate to a 404 or an antiforgery error page. `stories.js` cancels `submit` and in-story `a[href]` clicks in the capture phase, and writes `console.info("Story: would go to …")`. The iframe stays on the story. Pinned in Task 1 (`StoriesHostTests.A_click_or_submit_in_a_story_goes_nowhere`).
2. **An open overlay (sheet, drawer, dialog) in one pane covers the other pane, or the explorer.** Each pane is the containing block for fixed descendants, so each overlay stays inside its own pane. Pinned in Task 4 (`StoriesHostTests.Open_overlays_stay_inside_their_own_theme_pane`): the dialog's bounding box lies inside its pane's box, for both panes.
3. **A phone screen story shown at desktop width** shows the desktop markup, or nothing at all. The sweep opens "Phone …" stories at 390 px. A screen test asserts that the phone plan shows `.plan-phone` and hides `.only-desktop`, and that the desktop story shows the board. Pinned in Task 5 (`ScreenStoriesTests.Phone_plan_shows_tonight_and_desktop_plan_shows_the_board`).
4. **Sample data that depends on the real date.** Without the fixed clock, the freezer's "4 months old" flag, "Tonight" and "Rest of the week" would change from day to day. Pinned in Task 5 (`Tonight_is_rossos_pizza_in_both_themes`) and Task 7 (`Freezer_flags_the_korma_as_four_months_old`).
5. **The catalogue leaks into the product**: `Mise.Server` gains a BlazingStory reference or a `@rendermode`, the Dockerfile copies `ui/`, or a stories file grows a second `<Stories>` block that silently registers nothing. Pinned in Task 1 (`StoriesProjectTests`) and Task 2 (`StoriesCatalogueTests.Every_stories_file_has_exactly_one_stories_block`).

---

## File structure

```
ui/Mise.Stories/
  Mise.Stories.csproj            Web SDK; refs src/Mise.Server; BlazingStory; embedded mise.css + font; linked samples
  Program.cs                     namespace Mise.Stories; public sealed class Program (private ctor) { static Main => StoriesHost.Build(args).Run() }
  StoriesHost.cs                 builds the WebApplication (services, FixedClock, config, MiseAssets, BlazingStory endpoints)
  MiseAssets.cs                  serves the two embedded files at /mise-assets/…
  FixedClock.cs                  TimeProvider at 2026-12-19T07:30:00Z
  _Imports.razor                 usings: BlazingStory.Components, BlazingStory.Types, Mise.Server.Web(.Components.*), samples
  Properties/launchSettings.json http://localhost:5610, Development
  Components/App.razor           <BlazingStoryApp Title="Mise components" Assemblies=… DefaultLayout="typeof(ThemePair)" />
  Components/Pages/IndexPage.razor, IFramePage.razor
  Components/ThemePair.razor     LayoutComponentBase: story body twice, side by side (wraps)
  Components/ThemeStack.razor    LayoutComponentBase: story body twice, stacked
  wwwroot/css/stories.css        .story-themes, .story-theme (tokens only)
  wwwroot/js/stories.js          capture-phase submit/click guard
  Samples/StorySamples.cs        freezer, pantry, shopping, people, plan/day/cook models for screens
  Stories/Ui/<Component>.stories.razor     one per Web/Components/Ui/*.razor (30 files)
  Stories/Screens/<Name>.stories.razor     Plan, Day, StartCooking, RoastTimeline, CookMode, Shopping, Pantry, Freezer, People, Method
tests/Mise.UnitTests/Design/StoriesProjectTests.cs     dev-only and no-rendermode guards
tests/Mise.UnitTests/Design/StoriesCatalogueTests.cs   coverage and story-file rules
tests/Mise.EndToEndTests/Stories/StoriesFixture.cs     Playwright container + Stories host on Kestrel ("stories" collection)
tests/Mise.EndToEndTests/Stories/StoryCatalogue.cs     parses the stories files into (title, name, slug, phone) rows
tests/Mise.EndToEndTests/Stories/StoriesHostTests.cs   host, assets, themes, click guard, overlays
tests/Mise.EndToEndTests/Stories/StoriesSweepTests.cs  every story renders in both themes
tests/Mise.EndToEndTests/Stories/ScreenStoriesTests.cs screen-specific checks
docs/adr/0005-interactive-host-for-the-component-catalogue.md
Mise.slnx (+ /ui/ folder), Directory.Packages.props, CLAUDE.md
```

---

### Task 1: The Mise.Stories host, theme panes and dev-only guards (ADR-0005)

**Files:**
- Create: every `ui/Mise.Stories` file in the tree above except `Samples/` and all stories files but one, which is `Stories/Ui/Button.stories.razor`
- Create: `docs/adr/0005-interactive-host-for-the-component-catalogue.md`
- Create: `tests/Mise.UnitTests/Design/StoriesProjectTests.cs`, `tests/Mise.EndToEndTests/Stories/StoriesFixture.cs`, `StoryCatalogue.cs`, `StoriesHostTests.cs`
- Modify: `Mise.slnx` (add `<Folder Name="/ui/"><Project Path="ui/Mise.Stories/Mise.Stories.csproj" /></Folder>`), `Directory.Packages.props`, `tests/Mise.EndToEndTests/Mise.EndToEndTests.csproj` (add a `ProjectReference` to `../../ui/Mise.Stories/Mise.Stories.csproj`)

**Interfaces:**
- Produces: `Mise.Stories.Program` (namespaced, so it does not clash with `Mise.Server`'s global `Program` in the e2e project). `Mise.Stories.StoriesHost.Build(string[] args) : WebApplication`. `Mise.Stories.FixedClock` (`public static readonly DateTimeOffset Now = 2026-12-19T07:30:00Z`). Layouts `ThemePair` and `ThemeStack`, each rendering `<div class="story-themes[ story-themes--stacked]"><div class="mise story-theme" data-theme="light">@Body</div><div class="mise story-theme" data-theme="dark">@Body</div></div>`. E2e: `StoriesFixture` (`[CollectionDefinition(StoriesCollection.Name)]`, `Name = "stories"`) with `BaseUrl`, `Browser`, and `Task<IFrame> OpenStoryAsync(string title, string story, bool phone = false)`. `OpenStoryAsync` opens `/?path=/story/{StoryCatalogue.Slug(title, story)}` in a fresh context (viewport 390×844 if `phone`, else 1440×900), waits for the preview iframe to hold two `.story-theme` panes with content, and returns that frame. `StoryCatalogue.Slug(title, name)` lower-cases, maps space, `/` and `_` to `-`, drops other punctuation, and returns `"{slug(title)}--{slug(name)}"`.

- [x] **Step 1: Write the failing unit guards** in `StoriesProjectTests` (file scans through `RepoPaths`):
  - `Stories_project_is_in_the_solution`: `Mise.slnx` contains `ui/Mise.Stories/Mise.Stories.csproj`.
  - `Stories_project_is_dev_only`: the `Dockerfile` has no `ui/` and no `Mise.Stories`. `src/Mise.AppHost` has no `Mise.Stories`. `Mise.Stories.csproj` contains `<IsPublishable>false</IsPublishable>`.
  - `The_app_never_references_blazingstory`: no file under `src/` mentions `BlazingStory`.
  - `The_app_never_renders_interactively`: no `.razor` or `.cs` under `src/` contains `@rendermode`, `AddInteractiveServer`, `AddInteractiveWebAssembly` or `InteractiveServer`.
  - `Story_files_never_set_a_render_mode_or_theme`: no `*.stories.razor` contains `@rendermode` or `data-theme`.
- [x] **Step 2: Write the failing e2e tests** in `StoriesHostTests` (`[Collection(StoriesCollection.Name)]`):
  - `Mise_stylesheet_and_font_are_served`: `GET /mise-assets/css/mise.css` is 200 with content type `text/css`, and its body contains `.mise[data-theme="dark"]`. `GET /mise-assets/fonts/rubik-latin-wght-normal.woff2` is 200 with `font/woff2`. `GET /mise-assets/../appsettings.json` is not 200.
  - `Explorer_lists_the_button_stories`: on `/`, the sidebar has the text "Button", and after expanding it, "Primary".
  - `Button_story_renders_in_light_and_dark`: `OpenStoryAsync("Ui/Button", "Primary")`. The frame has exactly two `.story-theme` panes, with `data-theme` "light" then "dark". Each holds one `button.btn.btn--primary` with the text "Save". The panes' computed `background-color`s differ, and the pane font family contains "Rubik".
  - `A_click_or_submit_in_a_story_goes_nowhere`: `OpenStoryAsync("Ui/Button", "In a form")`. Clicking the light pane's submit button and then its link ("Recipe", `href="/recipes/r-bolognese"`) leaves `frame.Url` unchanged, and a console message starts "Story: would go to".
- [x] **Step 3: Run both and see them fail.** `dotnet test tests/Mise.UnitTests --filter FullyQualifiedName~StoriesProjectTests` fails on the missing project. The e2e filter `FullyQualifiedName~StoriesHostTests` fails to build until the project exists.
- [x] **Step 4: Build the host.** Follow Meridian's `Program.cs`/`App.razor`/`IndexPage`/`IFramePage`, without Mud or the theme sync:
  - `StoriesHost.Build`: `AddRazorComponents().AddInteractiveServerComponents()`, `AddSingleton<TimeProvider, FixedClock>()`, and in-memory config `Mise:TimeZone=Australia/Brisbane`. Then `UseAntiforgery`, `MapStaticAssets`, `MiseAssets.Map(app)`, and `MapRazorComponents<BlazingStoryServerComponent<IndexPage, IFramePage>>().AddInteractiveServerRenderMode()`.
  - `MiseAssets.Map` maps exactly two `GET` routes from the embedded resources `mise.css` and `rubik-latin-wght-normal.woff2`. Nothing else is served from them.
  - `IFramePage`: `<html lang="en-AU">`, links `mise-assets/css/mise.css` then `css/stories.css`, and loads `js/stories.js` before `_framework/blazor.web.js`. `IndexPage` keeps BlazingStory's defaults and the title "Mise components".
  - `stories.css`: `.story-themes { display: flex; flex-wrap: wrap; }`, `.story-themes--stacked { flex-direction: column; }`, and `.story-theme { flex: 1 1 22rem; min-height: 12rem; padding: 24px; background: var(--bg); color: var(--ink); transform: translateZ(0); }`.
  - `stories.js`: `document.addEventListener('submit', e => { e.preventDefault(); console.info('Story: would go to ' + (e.target.action || '')); }, true)`, plus the same for `click` on `a[href]` inside `.story-theme`.
  - `Button.stories.razor`: `<Stories TComponent="Button">` with these stories: "Primary" (child "Save"), "Secondary", "Ghost", "Danger", "Danger secondary", "Accent", "Small", "Large", "Block", "With icon" (`Icon="IconName.Plus"`, "Add a meal"), "As a link" (`Href="/recipes"`, "Recipes"), and "In a form" (`<form method="post" action="/plan/2026-12-19/entries">` holding a Primary "Save" and `<a href="/recipes/r-bolognese">Recipe</a>`).
  - If any of these BlazingStory details differ from the precedent, use what works and record it in the notes: the slug form, `DefaultLayout` taking a `LayoutComponentBase`, or the `/?path=/story/` route.
- [x] **Step 5: Write ADR-0005.** Follow ADR-0004's layout: Status Accepted, Date 2026-12-19, **Amends:** ADR-0002 (scope only). Context: spec goal 7 asks for a BlazingStory catalogue, ADR-0002 D1 bans interactive rendering, and BlazingStory has no static-SSR host. Decision: D1, the interactive server host is allowed only in `ui/Mise.Stories`. D2, the catalogue is dev-only and never in the image, Aspire or production. D3, the stories render the same static components with no event handlers added. Consequences: the gap list from Call 1, and the guards (`StoriesProjectTests`). Revisit when: BlazingStory offers static SSR, a Ui component needs interactivity, or the catalogue is wanted on the server.
- [x] **Step 6: Run the tests until they pass**, then run `dotnet build Mise.slnx` (0 warnings, 0 errors).
- [x] **Step 7: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record each VERDICT block (or "no verdict") in "Notes (Task 1, as built)".
- [x] **Step 8: Commit.** Message: "Stories: BlazingStory catalogue host with light and dark panes; ADR-0005".

**Notes (Task 1, as built)**

- Commit `d10bf5a` (code, tests, ADR-0005); the plan ticks and these notes follow in a second commit.
- `Mise.Stories.Program` is `public sealed class` with a private constructor, not `static`: C# refuses a static
  class as the type argument of `WebApplicationFactory<Program>` (CS0718). The file tree above is corrected.
- `App` is ambiguous in `.razor` (both `Mise.Stories.Components.App` and `Mise.Server.Web.Components.App`), so the
  host pages name `<Mise.Stories.Components.App @rendermode="InteractiveServer" />` in full, as Meridian does.
- The traversal check could not be "not 200": BlazingStory's catch-all answers every unknown path with the
  explorer's HTML (200 `text/html`), and `..` is normalised away before routing. `Mise_stylesheet_and_font_are_served`
  requests `/mise-assets/%2e%2e/appsettings.json` and asserts the response is not 200 or is that `text/html`
  page, never the file.
- The slug form, `DefaultLayout="typeof(ThemePair)"` (a `LayoutComponentBase`) and `/?path=/story/<slug>` all work
  as in the precedent. Button stories pass `@attributes="context.Args"` so the args panel drives them.
- IFramePage and IndexPage also link `Mise.Stories.styles.css` (the scoped-CSS bundle that carries BlazingStory's
  own styles). No `NoWarn` was needed: the solution builds at 0 warnings, 0 errors. `buf lint` clean (no proto change).
- TDD: the unit guards failed first (3 of 5 red on the missing project). The e2e tests were written against the
  project as it took shape, so their "red" was the build; to check the click guard has teeth, emptying
  `stories.js` makes `A_click_or_submit_in_a_story_goes_nowhere` fail (the iframe navigates away).
- Side observation: `Mise.Server`'s wwwroot reaches the catalogue as static web assets (`/js/htmx.min.js` answers
  200), but the IFramePage does not load any of it. `/css/mise.css` answers the explorer HTML, as Meridian noted.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `1570415118723577820`, execution `afaa4d30-3856-49ce-b713-18efcbad5e03`,
    `meridian.git.sut-sha: d10bf5a1c38559e833b8f4d87674feed1f9d2311e951dc46ddf89468c9713d2a`, results: none,
    **RESULT: NO VERDICT** (no `mise` Meridian project for this key). An earlier unit run on the same commit ended
    without a VERDICT block at all (unverified) and was re-run.
  - e2e: launch `2965777388412710699`, execution `6af4ff69-fef7-4c10-bfae-3f64b5d29490`,
    `meridian.git.sut-sha: db915e15e64c67f8cb9cf13aca3d74ec334354a2376ca50db30399d637263039` (the tree carried this
    plan's uncommitted edit), declared 113 selected, results: none, **RESULT: NO VERDICT**.

### Task 2: Catalogue guard, all-stories sweep, and the display components

**Files:**
- Create: `tests/Mise.UnitTests/Design/StoriesCatalogueTests.cs`, `tests/Mise.EndToEndTests/Stories/StoriesSweepTests.cs`
- Create: `ui/Mise.Stories/Stories/Ui/{Icon,Avatar,Chip,Magnet,DayBlock,Alert,Toast,EmptyState,Card,IconButton}.stories.razor`

**Interfaces:**
- Consumes: `StoryCatalogue`, `StoriesFixture.OpenStoryAsync` (Task 1).
- Produces: `StoriesCatalogueTests.Pending`, a `static readonly string[]` of Ui components not storied yet. Tasks 3 and 4 shrink it, and Task 4 deletes it. `StoryCatalogue.All()` returns `IEnumerable<StoryRow>`, where `record StoryRow(string Title, string Name, bool Phone)`, parsed with regexes from `[Stories("…")]` and `<Story Name="…">`. `Phone` is `Name.StartsWith("Phone ")`.

- [x] **Step 1: Write the failing guard** `StoriesCatalogueTests`. `Pending` = the 19 components outside this task and Button: TextField, SelectField, Switch, Segmented, Stepper, InputStepper, CheckRow, PersonCheck, PersonToggle, Tabs, ListRow, Table, PageHeader, Overlay, BottomSheet, Drawer, Dialog, Menu, MenuItem.
  - `Every_ui_component_has_a_stories_file`: for each `src/Mise.Server/Web/Components/Ui/*.razor` stem not in `Pending`, `ui/Mise.Stories/Stories/Ui/{stem}.stories.razor` exists, contains `@attribute [Stories("Ui/{stem}")]` and `TComponent="{stem}"`, and holds at least one `<Story Name=`.
  - `Pending_components_have_no_stories_yet`: no file exists for any name in `Pending`, so the list cannot go stale.
  - `Every_stories_file_belongs_to_a_component`: every `Stories/Ui/*.stories.razor` stem is a Ui component.
  - `Every_stories_file_has_exactly_one_stories_block`: `<Stories ` appears exactly once in each `*.stories.razor` file.
  - `Story_names_are_unique_and_sentence_case`: names are unique within a file and start with a capital letter. Words after the first are lower case unless they are in `{ "Mum", "Dad", "Ella", "Sam", "Rosso's", "Coles", "Saturday", "Sunday", "Thursday", "Tuesday" }`, and the leading "Phone"/"Desktop" is allowed.
  - `Stories_use_sample_data`: no story file matches (case-insensitive) `lorem|ipsum|\bfoo\b|\btest\b` or a GUID pattern `[0-9a-f]{8}-[0-9a-f]{4}-`.
- [x] **Step 2: Write the failing sweep** `StoriesSweepTests.Every_story_renders_in_both_themes(string title, string name, bool phone)` as a `[Theory]` over `StoryCatalogue.All()`. For each story: open it, check both panes have non-empty `innerText` or contain an `svg`, check `#blazor-error-ui` is not visible in the page or the frame, and check no console message of type `error` was logged. Write the screen test for this task's components into `StoriesHostTests` too:
  - `Icon_gallery_shows_every_icon`: the story "All icons" has as many `svg` per pane as `Enum.GetValues<IconName>().Length`, each next to its name.
- [x] **Step 3: Run them and see them fail** (the files are missing).
- [x] **Step 4: Write the ten stories files.** Use the enums in `UiEnums.cs` and the copy from the renders:
  - Icon: "All icons" (a grid of every `IconName`, each with its name), "Large" (Size 32).
  - Avatar: "Mum", "Dad", "Ella", "Sam" (colours 1–4), "Large", "With alert" (Ella, `Alert`).
  - Chip: one story per `ChipVariant`, "Meal kinds" (each `KindTone` with its icon and word: "Recipe", "Freezer", "Leftovers", "Takeaway"), "As a link", "As a button".
  - Magnet: "Meal kinds" (each `KindTone`), "Small", "Large", "Success".
  - DayBlock: "Filled" (Sat 19, takeaway), "Empty" (Fri 25), "Vote" (Thu 24).
  - Alert: one story per `AlertTone`, with copy from the renders (for example, Error: "Ella is allergic to peanuts.").
  - Toast: "Saved" ("Added to Sunday").
  - EmptyState: "Empty week" ("Nothing planned yet"), "With actions".
  - Card: one story per `CardVariant`, plus "As a link".
  - IconButton: "Default" (Close, "Close"), "Primary" (Plus, "Add a meal"), "Small", "As a link".
- [x] **Step 5: Run the tests until they pass**, then run `dotnet build Mise.slnx`.
- [x] **Step 6: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record each VERDICT (or "no verdict") in "Notes (Task 2, as built)".
- [x] **Step 7: Commit.** Message: "Stories: catalogue guard, all-stories sweep, display components".

**Notes (Task 2, as built)**

- Commit `a1a066e` (code and tests). The plan ticks and these notes follow in a second commit.
- `StoryCatalogue.All()` finds the repository by walking up from the test bin to `Mise.slnx`, as `RepoPaths` does
  in the unit tests. `StoryRow` sits beside it in `StoryCatalogue.cs`.
- Fixture correction: `OpenStoryAsync` used to wait for each pane's `innerHTML` to be non-empty. Blazor's
  `<!--!-->` comment markers satisfy that before the story renders, so the sweep flaked (a different story failed
  each run). It now waits for `childElementCount > 0`. It also takes an optional
  `ICollection<string>? errors`, which collects console errors and uncaught page errors from the first request,
  so the sweep can see errors logged before the frame comes back.
- Plan correction: the sweep checks panes with `textContent`, not `innerText`. Even with an element in the pane,
  `innerText` sometimes read empty for markup that was present (`<span class="dayblock …"><span>Sat</span>…`),
  probably because the explorer had not shown the preview yet and `innerText` skips text that isn't rendered.
  `Icon_gallery_shows_every_icon` reads each tile's name the same way. After both changes, five local runs were
  clean. That was a filtered `dotnet test` for diagnosis, not a verdict.
- The gallery uses `.story-icons`, `.story-icon` and a general `.story-row` (wrapping examples), added to
  `stories.css` with `var(--s2)`/`var(--s3)`/`var(--muted)` tokens only.
- Copy comes from the renders: alerts from `m-recipe-roast` (info), `m-coles` (success) and `m-freezer` (warn), and
  the error is the plan's "Ella is allergic to peanuts.". The empty state is `m-plan-empty` ("Nothing planned yet",
  "Plan Saturday", "Copy this week's dinners").
- TDD: the guard failed first on the ten missing files, and `Icon_gallery_shows_every_icon` timed out with no
  story. The 12 Button stories already passed the sweep before the new files existed.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto change, so `buf lint` was not affected.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `2348153732262592078`, execution `9e03f4f5-850c-43cf-8d2e-56d357ae3c20`,
    `meridian.git.sut-sha: a1a066e686d141fa2baf5a4c7321ee97e5405553ece0b1f3a3269fe0f9f20b94`, declared 682
    selected, results: none, **RESULT: NO VERDICT** (no `mise` Meridian project for this key).
  - e2e: launch `248222388393076390`, execution `13beca88-3019-435f-b67d-2f49742cef8d`,
    `meridian.git.sut-sha: a1a066e686d141fa2baf5a4c7321ee97e5405553ece0b1f3a3269fe0f9f20b94`, declared 281
    selected, results: none, **RESULT: NO VERDICT**.

### Task 3: Form, list and navigation control stories

**Files:**
- Create: `ui/Mise.Stories/Stories/Ui/{TextField,SelectField,Switch,Segmented,Stepper,InputStepper,CheckRow,PersonCheck,PersonToggle,Tabs,ListRow,Table,PageHeader}.stories.razor`
- Modify: `StoriesCatalogueTests.Pending` (remove these 13), `StoriesHostTests`

**Interfaces:**
- Consumes: Task 2's guard and sweep. The sweep picks up the new stories by itself.

- [x] **Step 1: Write the failing tests.** Remove the 13 names from `Pending`, which makes the guard fail. Add to `StoriesHostTests`:
  - `Field_error_state_is_described`: in the TextField story "With error", in each pane, the input has `aria-invalid="true"` and an `aria-describedby` pointing at an element in the same pane whose text is "Give the recipe a name".
  - `Switch_on_and_off_states`: in the Switch story "On and off", each pane has one checked and one unchecked switch input.
- [x] **Step 2: Run them and see them fail.**
- [x] **Step 3: Write the 13 stories files.** States come from the components' parameters, with SCREENS-SPEC copy:
  - TextField: "Default" ("Recipe name", "Spaghetti bolognese"), "With hint", "With error", "With unit" ("Weight", "2.6", "kg"), "Multiline", "Small", "Hidden label".
  - SelectField: "Default" (roast guides "Beef, rolled rib eye" and others), "With error".
  - Switch: "On and off" ("Mark as cooked"), "With value".
  - Segmented: "Doneness" (rare / medium rare / medium / well done, with medium rare selected), "Slot with icons".
  - Stepper: "Servings" (5), "Small", "At the minimum" (Value = Min).
  - InputStepper: "Extra to freeze" (4), "With hint", "Empty".
  - CheckRow: "Unticked" ("2.6 kg beef rolled rib eye"), "Ticked", "Auto ticked" ("Olive oil", "In the pantry"), "Dense", "With trail".
  - PersonCheck: "Household" (Mum ticked, Dad, Ella with alert, Sam), "Disabled".
  - PersonToggle: "Home and out" (Ella pressed out, with the sub-line "At Nan's").
  - Tabs: "Freezer and pantry" (one active).
  - ListRow: "With chevron", "Selected", "Done", "Dense", "With lead and trail" (a Magnet lead and a Chip trail).
  - Table: "People" (Mum, Dad, Ella, Sam with portion and notes), "With caption shown".
  - PageHeader: "Title only" ("Recipes"), "With back link" ("Back to recipes"), "With actions", "With sub-line".
- [x] **Step 4: Run the tests until they pass**, then run `dotnet build Mise.slnx`.
- [x] **Step 5: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record the VERDICTs in "Notes (Task 3, as built)".
- [x] **Step 6: Commit.** Message: "Stories: form, list and navigation controls".

**Notes (Task 3, as built)**

- Commit `c3eddb4` (code and tests). The plan ticks and these notes follow in a second commit.
- Plan correction: the Switch stories put a visible label beside each switch (`aria-labelledby`, as `CookFinish`
  does). A switch alone has no text and no `svg`, so the sweep read its panes as empty. "On and off" uses the
  checkbox form (`FieldName`), which is what `Switch_on_and_off_states` reads. A third story, "As a submit button",
  shows the default button form ("Kids love only", from `d-recipes`).
- Plan correction: PageHeader's "With sub-line" is "With subtitle". `StoryCatalogue.Slug` drops the hyphen
  (`with-subline`) and BlazingStory keeps it, so the story never opened. Renaming it was simpler than changing the
  slug rule that every other story relies on. Later story names should avoid hyphens, or the slug rule should be fixed.
- Plan correction: Segmented's "Slot with icons" is "Theme with icons" (Auto, Light with Sun, Dark with Moon). That is
  the only segmented control with icons in the renders (`d-settings`) and the app (`ThemeSwitch`). No slot picker
  uses icons.
- PersonToggle "Home and out" follows the app's `WhosHome`, where pressed means home: Mum, Dad and Sam are pressed
  with "Home", and Ella is not pressed, with the app's sub-line "Out, at Nan's" (`HomeText.ToggleSub`) and the
  render's label "Ella, out for dinner at Nan's. Mark home".
- Copy: roast guides come from the seeded names ("Beef, rolled rib eye" and others). The people table comes from
  `d-people`, with `PeopleText.Summary`'s foot ("All four of us is 3¼ portions, so recipes cook for 4."). Freezer,
  pantry and shopping rows use the SCREENS-SPEC samples.
- In the interactive host Blazor sets `checked` as a DOM property, not an attribute, so the switch test reads
  `input.checked` rather than `[checked]`.
- TDD: the guard failed first on the 13 missing files. Both new host tests timed out with no story. A filtered
  `dotnet test` of the Stories e2e tests (101) then came back clean. That was for diagnosis, not a verdict.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto change, so `buf lint` was not affected.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `2070948916226667463`, execution `213faf6d-ea02-4589-acaf-202cff9f55ed`,
    `meridian.git.sut-sha: c3eddb4c78129ad3cffd446983194f9df66ad71a44fe356ebf25e4db62f5b1ad`, declared 682
    selected, results: none, **RESULT: NO VERDICT** (no `mise` Meridian project for this key).
  - e2e: launch `3977728019603696948`, execution `becf4a4d-d762-4fda-b8b8-1562f9419d4c`,
    `meridian.git.sut-sha: c3eddb4c78129ad3cffd446983194f9df66ad71a44fe356ebf25e4db62f5b1ad`, declared 323
    selected, results: none, **RESULT: NO VERDICT**.

### Task 4: Overlay and menu stories; every Ui component storied

**Files:**
- Create: `ui/Mise.Stories/Stories/Ui/{Overlay,BottomSheet,Drawer,Dialog,Menu,MenuItem}.stories.razor`
- Modify: `StoriesCatalogueTests` (delete `Pending` and `Pending_components_have_no_stories_yet`), `StoriesHostTests`

- [x] **Step 1: Write the failing tests.** Delete `Pending` so the guard covers all 30 components. Add to `StoriesHostTests`:
  - `Open_overlays_stay_inside_their_own_theme_pane`: in the Dialog story "Open", for each pane, the `.dialog` element's bounding box lies within the pane's bounding box.
  - `Menu_lists_its_items`: in the Menu story "Meal actions", each pane's `details` element, once opened, lists "Move to another night", "Didn't happen" and a Danger "Remove".
- [x] **Step 2: Run them and see them fail.**
- [x] **Step 3: Write the six files.** All overlay stories pass `Open="true"`, except a "Closed" story that shows only the trigger markup:
  - Overlay: one story per `OverlayKind` ("Sheet", "Drawer", "Dialog", "Panel"), using day-sheet copy ("Sunday 20", Subtitle "Rolled rib eye roast"), and "Closed".
  - BottomSheet, Drawer, Dialog: "Open" (with Actions "Save" and "Cancel"), "Closed". Dialog also gets "Confirm remove" ("Remove Chicken tacos?").
  - Menu: "Meal actions". MenuItem: "Default", "With icon", "Danger", "As a link".
- [x] **Step 4: Run the tests until they pass**, then run `dotnet build Mise.slnx`.
- [x] **Step 5: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record the VERDICTs in "Notes (Task 4, as built)".
- [x] **Step 6: Commit.** Message: "Stories: overlays and menus; every Ui component has stories".

**Notes (Task 4, as built)**

- Commit `a51e853` (code and tests). The plan ticks and these notes follow in a second commit.
- Open overlays sit on a `.story-stage` in `stories.css`: `position: relative`, `min-height: 28rem`, and the app's
  `var(--scrim)` as the backdrop the page would show. The page renders overlays open but not modal, which the browser
  positions absolutely, so the stage holds them. The stage also caps them at the pane's width (`dialog-modal` is
  32rem, wider than a side-by-side pane) and drops the `100dvh` height of the drawer and the desktop panel. A Panel
  is still `position: fixed`, so it shows the pane's `translateZ(0)` containing block at work.
- The Menu story puts its trigger in `.story-end` (right-aligned, 14rem tall), because `.menu` opens right-aligned
  under its trigger and would otherwise hang out of the pane. MenuItem stories show the item inside
  `<div class="menu story-menu">`, with `.story-menu` putting the menu back in the flow.
- "Closed" stories render a secondary "Open Sunday" button (`Type="button"`, `aria-controls` the dialog) beside the
  closed overlay. Nothing opens it: the catalogue doesn't load `panel.js`.
- Menu "Meal actions" follows `BoardCard`: "Move to another night" (Calendar) and "Didn't happen" (Leftovers) are
  links, and "Remove" (Trash, Danger) is a submit button in a delete form. Dialog "Confirm remove" ("Remove Chicken
  tacos?") pairs a secondary "Cancel" with a Danger "Remove".
- TDD: with the six files moved aside, the guard failed on all six missing files and both new host tests timed out
  with no story. A filtered `dotnet test` of the Stories e2e tests (120) then came back clean, after a visual check
  of the overlay and menu stories in screenshots. That was for diagnosis, not a verdict.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto change, so `buf lint` was not affected.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `2087932202405724701`, execution `3e7c12f7-2f23-41ca-af59-31306db0ec93`,
    `meridian.git.sut-sha: a51e8533972e1db8ad4ab6f7a273878ae703c6b10e0acbd11bfd6e552aeffa14`, declared 681
    selected, results: none, **RESULT: NO VERDICT** (no `mise` Meridian project for this key).
  - e2e: launch `3513232852629527698`, execution `6a37ef50-c36e-42f7-b59c-6c051a73e8c5`,
    `meridian.git.sut-sha: a51e8533972e1db8ad4ab6f7a273878ae703c6b10e0acbd11bfd6e552aeffa14`, declared 342
    selected, results: none, **RESULT: NO VERDICT**.

### Task 5: Sample data, fixed clock and plan screens

**Files:**
- Create: `ui/Mise.Stories/Samples/StorySamples.cs`, `ui/Mise.Stories/Stories/Screens/{Plan,Day}.stories.razor`, `tests/Mise.EndToEndTests/Stories/ScreenStoriesTests.cs`
- Modify: `ui/Mise.Stories/Mise.Stories.csproj` (linked `PlanSamples.cs` and `CookSamples.cs`), `StoriesCatalogueTests`

**Interfaces:**
- Consumes: `PlanView.Build(Week week, Week? previous, DateOnly today, bool isParent, IReadOnlyList<FreezerBatch> freezer, …)` and `DayPanelModel.From(PlanModel, DateOnly, IReadOnlyDictionary<string,string>)`, used exactly as `tests/Mise.UnitTests/Ui/PlanComponentTests.cs` uses them. `PlanSamples.Week()`, `PlanSamples.Saturday`.
- Produces: `StorySamples.Plan(bool isParent = true, Week? week = null) : PlanModel`, which is `PlanView.Build(week ?? PlanSamples.Week(), PlanSamples.PreviousWeek(), PlanSamples.Saturday, isParent, Freezer(), null) with { MyName = isParent ? "Mum" : "Ella" }`. `StorySamples.Freezer() : IReadOnlyList<FreezerBatch>` holds the four SCREENS-SPEC batches: Beef and barley soup (5, 2026-10-03), Chicken korma (3, 2026-08-14), Bolognese sauce (4, 2026-12-02), Pumpkin soup (2, 2026-11-20). `StorySamples.People() : IReadOnlyList<Person>` is `CookSamples.People()` plus Ella's peanut allergy and Sam's mushroom dislike, in the `Person` fields phase 3 uses. `StorySamples.RoastGuides` maps `{ ["roast"] = "Beef, rolled rib eye" }`.

- [x] **Step 1: Write the failing tests.**
  - Add `Key_screens_have_stories` to `StoriesCatalogueTests`. It expects `Stories/Screens/{Plan,Day,StartCooking,RoastTimeline,CookMode,Shopping,Pantry,Freezer,People,Method}.stories.razor`, each with `@layout ThemeStack`. This task makes Plan and Day exist. Keep a `PendingScreens` list on the same pattern as Task 2, and Task 7 deletes it.
  - `ScreenStoriesTests.Tonight_is_rossos_pizza_in_both_themes`: in "Screens/Plan", story "Phone parent" at phone size, each pane's `.tonight .tonight__label` reads "Tonight · Saturday 19" and its `h1` reads "Rosso's Pizza".
  - `Phone_plan_shows_tonight_and_desktop_plan_shows_the_board`: in "Phone parent" at 390 px, `.plan-phone` is visible and `.only-desktop` is hidden. In "Desktop board" at 1440 px, `.only-desktop` is visible and shows seven day columns, with "Rolled rib eye roast" under Sunday.
  - `Child_plan_has_no_change_button`: in "Phone child", no `.tonight a.btn` has the text "Change".
  - `Day_sheet_for_the_roast_names_its_guide`: in "Screens/Day", story "Phone Sunday roast", each pane contains "Beef, rolled rib eye".
- [x] **Step 2: Run them and see them fail.**
- [x] **Step 3: Add the linked samples and `StorySamples`.** Then write `Plan.stories.razor` (`TComponent="PlanBody"`) with the stories "Phone parent", "Phone child", "Phone empty week" (a `Week { WeekStart = "2026-12-19" }` with no entries) and "Desktop board". Write `Day.stories.razor` (`TComponent="DayPanel"`, `Open="true"`) with "Phone Sunday roast" (2026-12-20), "Phone Thursday vote" (2026-12-24) and "Desktop Sunday roast".
- [x] **Step 4: Run the tests until they pass**, then run `dotnet build Mise.slnx`.
- [x] **Step 5: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record the VERDICTs in "Notes (Task 5, as built)".
- [x] **Step 6: Commit.** Message: "Stories: SCREENS-SPEC samples, fixed clock, plan and day screens".

**Notes (Task 5, as built)**

- Commit `ea701ee` (code and tests). The plan ticks and these notes follow in a second commit.
- Plan correction (affects Tasks 6 and 7 and the Global Constraints): BlazingStory 1.0.0-preview.97 ignores `@layout`
  on a stories file. It reads `<Stories Layout="typeof(…)">` (and `<Story Layout>`) and nests that layout *inside*
  the `DefaultLayout`, so a `ThemeStack` that rendered its own panes would give four. `ThemeStack` is now a marker
  (`<div class="story-stack">@Body</div>`), and `stories.css` stacks `ThemePair`'s two panes when a pane holds one
  (`.story-themes:has(> .story-theme > .story-stack)`, with `flex: none` so a pane is as tall as its screen).
  Screen files declare `<Stories TComponent="…" Layout="typeof(ThemeStack)">`, and `Key_screens_have_stories`
  checks for `Layout="typeof(ThemeStack)"` instead of `@layout ThemeStack`. Pinned by
  `ScreenStoriesTests.Screen_panes_stack_light_above_dark` (red first: the panes sat side by side). ADR-0005 and
  `App.razor`'s comment are worded to match.
- Fixture correction (Review Focus 3): at 390 px BlazingStory's explorer keeps its sidebar, which left the preview
  iframe 210 px wide, so "Phone …" stories were checked narrower than any phone. `OpenStoryAsync(phone: true)` now
  opens the preview page itself (`/iframe.html?viewMode=story&id=<slug>`) and returns `page.MainFrame`.
  `Phone_plan_shows_tonight_and_desktop_plan_shows_the_board` asserts the frame is 390 px wide (red before the change).
  Desktop stories still go through the explorer.
- Plan correction: "Phone empty week" uses next week, `Week { WeekStart = "2026-12-26" }`, as `m-plan-empty` does
  ("26 December – 1 January", "Nothing planned yet", the korma "Use soon" alert). An empty *this* week holds today, so
  `PlanBody` shows Tonight and the rest of the week instead of the empty state.
- `StorySamples.Plan` also sets `People` (the household of four, with roles, ages, Ella's peanuts and Sam's mushrooms,
  and `IsMe` on Mum or Ella) so the day sheet shows "Who's home for dinner". For parents it adds `ToBuy = 23` (the
  nav's shopping count) and the desktop shelf (`Shelf.Build` with the freezer and Rosso's Pizza), as `d-plan` shows.
  `StorySamples.Day(date, isParent)` is `DayPanelModel.From(Plan(isParent), date, RoastGuides)`. The freezer marks
  the korma `Stale`, which the API sets as output. No `InternalsVisibleTo` was needed for the linked samples.
- Day stories sit in a `.story-stage`, as the Task 4 overlay stories do.
- TDD: `Key_screens_have_stories` failed first on the missing Plan and Day files, and the four screen tests timed out
  with no story. A filtered `dotnet test` of all Stories e2e tests (132) then came back clean, after a visual check of
  every new story in screenshots. That was for diagnosis, not a verdict.
- Side observation: run on its own in a cold fixture, the first story open sometimes times out (15 s) waiting for
  the panes; in the full Stories run it did not recur. Not changed here.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto change, so `buf lint` was not affected.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `2720327095303982962`, execution `b7b13370-1a26-4030-9e48-7cfd8965adb4`,
    `meridian.git.sut-sha: ea701ee8dde13a887f8ff17922b68e833516dda83a95f7993e73f68202069915`, declared 683
    selected, results: none, **RESULT: NO VERDICT** (no `mise` Meridian project for this key).
  - e2e: launch `4247887349492785291`, execution `3c64db93-b07d-4556-a3ca-6dde71d9efeb`,
    `meridian.git.sut-sha: ea701ee8dde13a887f8ff17922b68e833516dda83a95f7993e73f68202069915`, declared 354
    selected, results: none, **RESULT: NO VERDICT**.

### Task 6: Cooking screens

**Files:**
- Create: `ui/Mise.Stories/Stories/Screens/{StartCooking,RoastTimeline,CookMode}.stories.razor`
- Modify: `StorySamples.cs`, `StoriesCatalogueTests` (`PendingScreens`), `ScreenStoriesTests`

**Interfaces:**
- Consumes: `StartCookingModel.Resolve(StartCookingQuery, Recipe, RoastProfile?, IReadOnlyList<Person>, DateTimeOffset, TimeZoneInfo)` and the `StartCookingModel` constructor, used as `CookingComponentTests.Model` uses them. `CookTimelineView` parameters `Recipe`, `Profile`, `Plan`, `BackHref`, `Now`, `Zone`. `CookSessionModel.Create(CookSession, IReadOnlyList<Person>, CookView, int?, DateTimeOffset, TimeZoneInfo)`. From `CookSamples`: `Bolognese()`, `RibEye()`, `RibEyeProfile()`, `RibEyePlan()`, `FlowSession()`, `AlarmSession()`, `AllDoneSession()`, `FlowPeople()`, `FlowNow`, `Zone`, `At(h, m)`.
- Produces: `StorySamples.StartCooking(bool roast) : StartCookingModel` and `StorySamples.CookMode(CookSession session, CookView view, int? step = null) : CookSessionModel`.

- [x] **Step 1: Write the failing tests** in `ScreenStoriesTests`:
  - `Start_sheet_scales_the_bolognese`: in "Screens/StartCooking", story "Phone bolognese", each pane shows "Start cooking" and the scaled ingredients line from `m-start-cooking`.
  - `Roast_timeline_works_back_from_six_thirty`: in "Screens/RoastTimeline", story "Phone rib eye", each pane contains "3:53 pm", "4:53 pm", "6:10 pm" and "6:30 pm".
  - `Cook_step_matches_m_cook_step`: in "Screens/CookMode", story "Phone step", each pane shows "Step 4 of 9" and "Dad is on this".
  - `Timer_done_offers_stop_alarm`: in the story "Phone timer done", each pane has a "Stop alarm" button.
- [x] **Step 2: Run them and see them fail.**
- [x] **Step 3: Write the three files.**
  - StartCooking (`TComponent="StartCookingPanel"`, `Open="true"`): "Phone bolognese", "Phone rib eye roast", "Desktop rib eye roast".
  - RoastTimeline (`TComponent="CookTimelineView"`, `BackHref="/recipes/r2/prep"`, `Now = CookSamples.At(14, 0)`): "Phone rib eye".
  - CookMode (`TComponent="CookLive"`): "Phone step" (FlowSession, Step, 4), "Phone all steps", "Phone ingredients", "Phone timer done" (AlarmSession), "Phone finished" (AllDoneSession, Finish), "Desktop cook mode".
  - Remove these three from `PendingScreens`.
- [x] **Step 4: Run the tests until they pass**, then run `dotnet build Mise.slnx`.
- [x] **Step 5: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record the VERDICTs in "Notes (Task 6, as built)".
- [x] **Step 6: Commit.** Message: "Stories: start sheet, roast timeline and cook mode screens".

**Notes (Task 6, as built)**

- Commit `45a9d84` (code and tests). The plan ticks and these notes follow in a second commit.
- Plan correction: `Start_sheet_scales_the_bolognese` checks the line the app renders, not the render's copy.
  `m-start-cooking` reads "Sauce scaled ×2.25 (5 + 4 to freeze), spaghetti ×1.25", but the app scales the whole
  recipe, and its preview reads "**Ingredients scaled ×2.25** (5 + 4 to freeze)" (as `CookingComponentTests` pins).
  The test asserts that, plus "Start cooking" as the panel's heading. Splitting sauce from pasta is a product change,
  not a catalogue one.
- `StorySamples.StartCooking(roast)` signs Mum in (`IsMe`) on the household of four, at `CookSamples.At(14, 0)`. The
  bolognese asks for `Servings = "5", Extra = "4"` and its plan is `BolognesePlan(5 + 4)`, as `DadModel` does. The roast
  asks for `Kg = "2.6"` and its plan is `RibEyePlan(2600, MediumRare)`. Start stories sit in a `.story-stage`, as the
  Day stories do.
- `StorySamples.CookMode(session, view, step)` is `CookSessionModel.Create(session, FlowPeople(), view, step, FlowNow,
  Zone) with { IsParent = true, Slot = MealSlot.Dinner }`, so Finish shows "Dinner's ready" and Mum's parent controls
  (mark as cooked, freeze 4 portions). "Phone timer done" passes step 6 (Dad's step, whose simmer timer rang);
  "Phone all steps" and "Phone ingredients" pass step 4.
- RoastTimeline passes `BackLabel="Back to the recipe"` beside `BackHref="/recipes/r2/prep"`, since the default
  "Back" says less. At 2 pm the next row is "Out of the fridge, in 1 h 53 min"; `m-roast-timeline` is drawn nearer
  4:40 pm. The plan's `Now = At(14, 0)` was kept.
- Side observation, not changed here: in "Phone finished" the `CookHeader` title wraps mid-word ("Spaghett / i /
  bolognes / e") in a pane about 358 px wide, because the finished header has no step bar to give the title room
  beside the Live chip and avatars. It is the app's CSS (a narrow phone would show it too), so it belongs with the
  CSS gaps, not the catalogue.
- TDD: `Key_screens_have_stories` failed first on the three missing files, and the four new screen tests timed out
  with no story. A filtered `dotnet test` of all Stories e2e tests (146) then came back clean, after a visual check of
  every new story in screenshots. That was for diagnosis, not a verdict.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto change, so `buf lint` was not affected.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `4342945452621720669`, execution `dd78d232-a5f8-4d3b-9550-4e04243b9081`,
    `meridian.git.sut-sha: 45a9d84e961ea68162d903dd96f8e574195ffa46707b38556509c887683444c5`, declared 683
    selected, results: none, **RESULT: NO VERDICT** (no `mise` Meridian project for this key).
  - e2e: launch `3372606881244129854`, execution `ac12f144-e3e0-4e45-b2ee-f48e1433903d`,
    `meridian.git.sut-sha: 45a9d84e961ea68162d903dd96f8e574195ffa46707b38556509c887683444c5`, declared 368
    selected, results: none, **RESULT: NO VERDICT**.

### Task 7: List screens (shopping, pantry, freezer, people, method)

**Files:**
- Create: `ui/Mise.Stories/Stories/Screens/{Shopping,Pantry,Freezer,People,Method}.stories.razor`
- Modify: `StorySamples.cs`, `StoriesCatalogueTests` (delete `PendingScreens`), `ScreenStoriesTests`

**Interfaces:**
- Consumes: `ShoppingListView` (`WeekStart`, `Items`, `IsParent`, `ShoppedOn`), `PantryList` (`Items`), `FreezerList` (`Batches`, `IsParent`; it injects `TimeProvider` and `IConfiguration`, which Task 1 registers), `PeopleList` (`People`, `IsParent`), `MethodList` (`Steps`, `Profile`, `HasGuide`), and `StorySamples.Freezer()` and `People()` from Task 5. Build `ShoppingItem` and `PantryItem` the way `DidntHappenPanelTests` and the pantry tests do.
- Produces: `StorySamples.Shopping() : IReadOnlyList<ShoppingItem>`, the 15 SCREENS-SPEC sample lines plus the 6 auto-ticked haves (olive oil, parmesan, eggs, basil, zucchini, plain flour). `StorySamples.Pantry() : IReadOnlyList<PantryItem>`, the SCREENS-SPEC pantry, fridge and garden list, with tomatoes not in season.

- [x] **Step 1: Write the failing tests** in `ScreenStoriesTests`:
  - `Freezer_flags_the_korma_as_four_months_old`: in "Screens/Freezer", story "Phone parent", each pane's Chicken korma row contains "4 months old", and Bolognese sauce's row does not.
  - `Shopping_list_ticks_what_we_have`: in "Screens/Shopping", story "Phone parent", each pane has the olive oil row checked and "2.6 kg beef rolled rib eye" unchecked. The child story has no "Send to Coles".
  - `Garden_tomatoes_are_out_of_season`: in "Screens/Pantry", story "Phone", the tomatoes row reads as not in season, using the text from `m-pantry`.
  - Make `Key_screens_have_stories` strict by deleting `PendingScreens`.
- [x] **Step 2: Run them and see them fail.**
- [x] **Step 3: Write the five files.**
  - Shopping: "Phone parent", "Phone child", "Desktop parent".
  - Pantry: "Phone", "Desktop".
  - Freezer: "Phone parent", "Phone child".
  - People: "Phone parent", "Phone child", "Desktop parent".
  - Method: "Bolognese" (`CookSamples.Bolognese().Steps`), "Rib eye with guide" (`RibEye()`, `RibEyeProfile()`, `HasGuide = true`).
- [x] **Step 4: Run the tests until they pass**, then run `dotnet build Mise.slnx`.
- [x] **Step 5: Run the tiers.** `scripts/test.sh unit` and `scripts/test.sh e2e`. Record the VERDICTs in "Notes (Task 7, as built)".
- [x] **Step 6: Commit.** Message: "Stories: shopping, pantry, freezer, people and method screens".

**Notes (Task 7, as built)**

- Commit `0d20c84` (code and tests). The plan ticks and these notes follow in a second commit.
- Plan correction: `MethodList` takes `Recipe.Method` (the proto's `repeated RecipeStep method`), not `.Steps`. The
  Method stories pass `CookSamples.Bolognese().Method` and `CookSamples.RibEye().Method`.
- Plan correction (`Shopping_list_ticks_what_we_have`): Mise has no "Send to Coles" button yet (the extension is still
  to come, ADR-0001), so "the child story has no Send to Coles" holds for the parent too and proves nothing. The test
  still asserts it, and also that the parent has "Done shopping" (the parent-only action that exists) and the child
  does not. Olive oil is matched by its checkbox's `aria-checked="true"`, the beef by `aria-checked="false"` and its
  "2.6 kg" amount.
- Plan correction (`Garden_tomatoes_are_out_of_season`): `m-pantry` reads "Not in season, goes on the list", but
  `PantryList` shows that state as a "Growing" chip, the `growing` row class and an off "Tomatoes in season" switch
  (ripe ones read "Ready to pick"). The test asserts what the app renders; changing the copy is a product change,
  not a catalogue one. The row is matched by its exact title, since "Tinned tomatoes" is in the pantry too.
- `StorySamples.Shopping()` holds the 15 SCREENS-SPEC lines and the 6 haves, with recipe titles from the sample week
  and `OnHand` (Pantry, Fridge or Garden) on the haves, ordered by name as the API orders them. `StorySamples.Pantry()`
  is the 13 SCREENS-SPEC items, by location then name, capitalised as `m-pantry` shows them.
- TDD: `Key_screens_have_stories` failed first on the five missing files, and the three new screen tests timed out
  with no story. A filtered `dotnet test` of all Stories e2e tests then came back clean, after a visual check of every
  new story in screenshots (light and dark). That was for diagnosis, not a verdict.
- `dotnet build Mise.slnx`: 0 warnings, 0 errors. No proto change, so `buf lint` was not affected.
- Tiers (VERDICT blocks from Meridian):
  - unit: launch `3770179822813980183`, execution `313450a2-c7eb-4681-aae0-1aa8ba8f80b6`,
    `meridian.git.sut-sha: 0d20c84f011b671f63d931a37ed187f549527edecdfe730616345eab7c689015`, declared 682
    selected, results: none, **RESULT: NO VERDICT** (no `mise` Meridian project for this key).
  - e2e: launch `3408106912807579338`, execution `35a8dc3f-b7ab-4e2a-be88-8bd9807ece23`,
    `meridian.git.sut-sha: 0d20c84f011b671f63d931a37ed187f549527edecdfe730616345eab7c689015`, declared 383
    selected, results: none, **RESULT: NO VERDICT**.

### Task 8: Docs and phase sweep

**Files:**
- Modify: `CLAUDE.md`, `docs/adr/0002-static-ssr-with-htmx.md` (one "See also: ADR-0005" line under Status), this plan (notes)

- [x] **Step 1: Write a failing doc guard** `StoriesProjectTests.Claude_md_documents_the_catalogue`. `CLAUDE.md` must contain `dotnet run --project ui/Mise.Stories`, `ADR-0005` and `ui/Mise.Stories`.
- [x] **Step 2: Update `CLAUDE.md`.**
  - Commands: add `dotnet run --project ui/Mise.Stories   # component catalogue (BlazingStory, dev-only) on :5610`.
  - Architecture: add a **Stories** bullet. It covers: one file per Ui component under `Stories/Ui`, key screens under `Stories/Screens`, the `ThemePair`/`ThemeStack` panes, the embedded `mise.css`, linked `PlanSamples`/`CookSamples` plus `StorySamples`, the fixed clock, and that a new Ui component fails `StoriesCatalogueTests` until it has a stories file.
  - "Web UI" section: add that the only interactive render mode in the repo is the catalogue's host (ADR-0005), never under `src/`.
- [x] **Step 3: Sweep.** Run `dotnet build Mise.slnx` (0 warnings) and `buf lint` (unchanged). `docker build -t mise:phase6 .` still succeeds (local build only, never pushed; the Dockerfile copies nothing from `ui/`). Run `dotnet run --project ui/Mise.Stories`, open http://localhost:5610 in the e2e browser, and check that the sidebar lists Ui (30) and Screens (10).
- [x] **Step 4: Run every tier.** `scripts/test.sh all`. Record each VERDICT block (or "no verdict") in "Notes (Task 8, as built)", with the phase summary.
- [x] **Step 5: Commit.** Message: "Phase 6 sweep: document the component catalogue in CLAUDE.md".

**Notes (Task 8, as built)**

- Commit `56e5c73` (CLAUDE.md, ADR-0002's "See also: ADR-0005" line, and the guard
  `StoriesProjectTests.Claude_md_documents_the_catalogue`). The plan ticks and these notes follow in a second commit.
- TDD: the guard failed first on the missing `dotnet run --project ui/Mise.Stories`, and passed after the CLAUDE.md
  edit (filtered `dotnet test`, diagnosis only, not a verdict).
- CLAUDE.md: the run command under Commands, a **Stories** bullet under Architecture (one file per Ui component under
  `Stories/Ui`, screens under `Stories/Screens`, one `<Stories>` block per file, `ThemePair`/`ThemeStack`, the embedded
  `mise.css` and font at `/mise-assets/…`, linked `PlanSamples`/`CookSamples` plus `StorySamples`, `FixedClock`, and
  `StoriesCatalogueTests` failing a new Ui component until it has a stories file), and in "Web UI" that the
  catalogue's host is the repo's only interactive render mode (ADR-0005), never under `src/`.
- Sweep: `dotnet build Mise.slnx` 0 warnings, 0 errors. `buf lint` clean (nothing under `proto/` changed).
  `docker build -t mise:phase6 .` succeeded (local only, never pushed). `dotnet run --project ui/Mise.Stories`
  served http://localhost:5610; Chromium from the Playwright image (host network) found 30 Ui components and
  10 Screens in the sidebar.
- Tiers (`scripts/test.sh all`, VERDICT blocks from Meridian), all at
  `meridian.git.sut-sha: 56e5c73effd23e0e5102a3a330ba2856bc99698e18146e080db66a84900a01bc`:
  - unit: launch `1368175347121312750`, execution `5ba2827b-2c6c-44e4-9a19-2dbfb18a3426`, declared 683 selected,
    results: none, **RESULT: NO VERDICT**.
  - integration: launch `911004704060195027`, execution `409540c8-31eb-4723-b2c5-b8be90a38820`, declared 186
    selected, results: none, **RESULT: NO VERDICT**.
  - e2e: launch `3300517093576735243`, execution `944d9795-900d-4c32-83fe-a29ad6d27315`, declared 383 selected,
    results: none, **RESULT: NO VERDICT**.
  - Overall: **no verdict** (the runs are unattributed: no `mise` Meridian project for this key).
- Phase summary: phase 6 adds the dev-only `ui/Mise.Stories` BlazingStory catalogue (ADR-0005): 30 Ui component
  stories files and 10 screen stories files, light and dark side by side, the real stylesheet, shared sample data and
  a fixed clock, with unit guards (dev-only, no rendermode in `src/`, catalogue coverage, docs) and e2e checks (host,
  sweep of every story in both themes, screen specifics). No proto, migration or API change. Every tier run in
  phase 6 ended in no verdict for the same reason as phases 1 to 5, so none of it is verified by Meridian yet.
