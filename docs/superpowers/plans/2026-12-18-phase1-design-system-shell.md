# Phase 1: Design system and app shell Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move every page of Mise onto the "Fridge door" design system: one stylesheet, self-hosted Rubik, light/dark/auto themes rendered server-side, a phone shell (header + bottom tabs) and a desktop shell (sidebar) on one markup, and a library of Razor UI components, with no change in behaviour.

**Architecture:** `docs/design/mise.css` moves to `wwwroot/css/mise.css` (with the review fixes, an `auto` theme block and an app-shell section) and becomes the only stylesheet. `App.razor` reads the `mise-theme` cookie and renders `<html class="mise" data-theme="…">`; `POST /theme` sets it. `MainLayout` renders sidebar, phone header, `<main>` and tab bar once; CSS breakpoints at 64rem show one or the other. Reusable static-SSR components live in `Web/Components/Ui`; every page and partial is rewritten onto them, keeping routes, forms, htmx attributes, button copy and the test-hook classes.

**Tech Stack:** .NET 11, Blazor static SSR + htmx, xUnit v3, `HtmlRenderer` + AngleSharp for component tests, Testcontainers, Playwright for .NET.

**Spec:** `docs/superpowers/specs/2026-12-18-fridge-door-redesign-design.md` (the "Decisions from the builder check" section wins where it differs from earlier text). Design references: `docs/design/mise.css`, `docs/design/css-gaps-from-review.md`, `docs/design/SCREENS-SPEC.md`, `docs/design/screens/*.dc.html`.

## Global Constraints

- Static SSR + htmx only: never `@rendermode`, no SignalR circuit, no WebAssembly, no MudBlazor (ADR-0002). Every action also works as a plain form post.
- Warnings are errors: every task ends with `dotnet build Mise.slnx` reporting 0 warnings, 0 errors.
- Raw colours live only in `wwwroot/css/mise.css` custom-property declarations (ARCH-071). No hex/rgb in `.razor`, `.js` or other CSS, and no inline `style` with colours.
- Theme cookie: name `mise-theme`, values `auto` | `light` | `dark`, 1 year, `SameSite=Lax`, path `/`. Set by a plain form post `POST /theme` that redirects back. The server renders `data-theme`, so there is no flash.
- Tokens and type: Rubik 400/500/700/800, self-hosted woff2 in `wwwroot/fonts` (no Google Fonts request). Headline 34/800, section 20/800, tile title 17/700, body 15/400, small 13/500. Tiles 18 px radius, buttons 14–16 px, chips pill. Touch targets ≥ 44 px on phone. Text/background pairs ≥ 4.5:1 (3:1 at ≥ 24 px).
- Breakpoint: desktop layout at `min-width: 64rem`; phone layout below it. One markup for both.
- Phone tabs, in order: Plan, Recipes, Cook, Shopping, More (icons calendar, book, flame, cart, menu).
- Copy: sentence case, Australian English ("colour", "favourite"), buttons say what happens. No emoji, no all-caps labels, no gradients, no left-border cards. Every meal kind shows colour + icon + word.
- Icons: only the SCREENS-SPEC icon set plus `minus` (`M5 12h14`) and `info`; stroke `currentColor`, `aria-hidden="true"`; icon-only buttons carry `aria-label`.
- Auth unchanged: deny by default; parents-only actions keep `RequireAuthorization(MisePolicies.Parent)`; the UI hides parent controls from children but the server still decides.
- No proto, migration or API change in this phase.
- Commits on branch `fridge-door` only; never push, never deploy, never touch `main`. Commit messages end with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01FUr7UTBr8xeXHDPKhnrrPh
  ```
- **Test verdicts** (binding on every worker, verbatim from the user's standing instructions): "On any repo that streams its test runs into Meridian (Meridian itself, Forge), there is exactly one acceptable way to answer "did the tests pass": 1. Run the tier through the sanctioned wrapper so the results stream into Meridian. 2. Read the pass/fail back from Meridian — the ===== VERDICT (from Meridian) ===== block the wrapper prints (launch id, results: N total · N passed · N failed, RESULT:), or the launch itself via the API/MCP. 3. Report it by quoting the launch id and meridian.git.sut-sha. Reading a local file or console line to establish that verdict is prohibited. Not a .trx, not .ci-trx/raw/*.trx.notaverdict, not <Counters>, not run.json, not a coverage file, not an xUnit Passed!/Failed! line, not a dotnet exit code, not a task notification's exit code. If there is no verdict, the answer is "no verdict." This binds every worker you spawn. A worker that cannot run tiers reports "builds clean, tiers not run, no Meridian verdict" — never a bare N/N passed."
  `dotnet test --filter …` is fine for red/green while working; it is never reported as the result. Each task's final step runs the affected tiers through `scripts/test.sh <tier>` and reports the VERDICT block (launch id + `meridian.git.sut-sha`), or "no verdict" if the block is missing or says `RESULT: NO VERDICT` (the spec notes there may be no `mise` Meridian project yet).

## Calls made without the user (asleep; noted for review)

1. **One stylesheet.** `docs/design/mise.css` is `git mv`-ed to `src/Mise.Server/wwwroot/css/mise.css` and is canonical from then on (no second copy to drift). `tokens.css` and `site.css` are deleted in Task 9 once nothing uses them. Where the spec's token table and `mise.css` differ (e.g. raised `#EEF0F6` vs `#E6E9F2`), `mise.css` wins: it is the later, reviewed artefact.
2. **Renders over older spec text for the shell.** The approved renders put an avatar link to More in the phone header (no hamburger `<details>` menu) and the shopping count on the Shopping tab / sidebar item. We follow the renders.
3. **Nav lists only pages that exist now.** Takeaway places and People (phases 2–3) and a separate "Cook" sessions page (phase 5) are left out of the sidebar/More until built. The phone **Cook** tab points at `/cook` ("What can we make") for now. Roast guides shows for parents only.
4. **More/Settings is one page** at `/more` (alias `/settings`): household rows, Appearance (theme switch) and the account card. Its `h1` reads "More" on phone and "Settings" on desktop (two spans toggled by `.only-phone` / `.only-desktop`). Row subtitles are static text, not counts (no extra API calls).
5. **Secondary pages' back button** (renders put it in the phone header) is rendered by `PageHeader` as a phone-only chevron link before the page `h1` in `<main>`, so each page keeps exactly one `h1` and the header stays shared.
6. **Theme cookie is HttpOnly** (no script reads it), `Secure` when the request is HTTPS. `POST /theme` keeps the default member policy (not anonymous); anonymous pages (Denied, NotFound) do not show the switch.
7. **Shopping count** = unticked items on this week's list (`ShoppingItem.checked == false`), fetched by the layout; any failure hides the count rather than failing the page. It is not refreshed by htmx swaps on the Shopping page (later phases can add an out-of-band swap).
8. **Component tests** use the framework's `HtmlRenderer` and AngleSharp (already referenced) rather than adding bUnit.
9. **Test hooks survive.** Semantic hook classes the e2e tests and htmx targets use (`day`, `entry planned|candidate`, `slot-dinner`, `add-entry`, `shopping-item`, `shopping-items have`, `item-amount`, `item-sources`, `freezer-item`, `pantry-item`, `match`, `prep-card`, `roast-summary`, `timeline`, `time`, `vote-count`, `steps`, ids like `#results`, `#ingredients`, `#d-<date>`) stay on the restyled elements. Purely visual classes (`button`, `primary`, `small`, `badge`, `form-error`, `error`, `success`, `card-link`, `page-head`, `visually-hidden`, `panel`) go. E2E selectors change only where markup really changed; each change is listed in its task.
10. **Fonts:** one variable Rubik woff2 (latin subset, weights 300–900) from the `@fontsource-variable/rubik` package, plus its OFL licence, committed under `wwwroot/fonts`.
11. **Stepper** in this phase is the form-post kind (two forms posting a delta). An input-driven stepper for servings arrives with the add-meal sheet in phase 2.

## Review Focus

1. **Tampered theme cookie** (`mise-theme=purple`, `mise-theme=dark"><script>`): the page renders `data-theme="auto"`, never echoes the value. Pinned in Task 2 (`ThemeTests.Parse_unknown_or_hostile_values_fall_back_to_auto`, `ThemeRenderingTests.A_hostile_cookie_renders_auto`).
2. **Open redirect through `returnUrl`** on `POST /theme` (`https://evil.example`, `//evil.example`, `/\evil.example`, empty): redirects to `/plan`. Pinned in Task 2 (`ThemeTests.SafeReturnUrl_only_allows_local_paths`).
3. **Layout on a page the user can't use** (anonymous on `/not-found`, API down, a signed-in user with no role): the page renders its own content without the nav, theme switch or a count, and never throws. Pinned in Task 6 (`ShellJourneyTests.An_anonymous_page_renders_without_the_app_chrome`).
4. **Small phones** (320 px wide): no horizontal scrolling, tab labels and buttons fit, every `.btn`, `.btn-icon`, `.tabbar a`, `.chip--tap` and `.switch` is ≥ 44 px tall. Pinned in Task 6 (shell at 320 px) and Task 9 (every page).
5. **`auto` theme on a dark device:** with the OS in dark mode and no cookie, the page is dark (body background `#0F1220`), and every token pair still meets contrast in both themes. Pinned in Task 1 (`StylesheetTests.Token_pairs_meet_contrast_in_both_themes`) and Task 6 (`ShellJourneyTests.Auto_follows_a_dark_device`).

---

## File structure

```
src/Mise.Server/
  wwwroot/css/mise.css                 (moved from docs/design; review fixes, auto theme, app shell, overlays)
  wwwroot/fonts/rubik-latin-wght-normal.woff2, OFL.txt
  Web/Theme.cs                         ThemeChoice, cookie parse/write, safe return URL
  Web/AppNav.cs                        nav items for sidebar, tabs and More; active-item rule
  Web/Components/App.razor             <html class="mise" data-theme>, mise.css only, font preload
  Web/Components/Layout/MainLayout.razor   sidebar + phone header + main + tab bar
  Web/Components/Layout/ThemeSwitch.razor  POST /theme form around a Segmented
  Web/Components/Pages/More.razor      /more and /settings
  Web/Components/Ui/                   Css.cs, Icons.cs, enums (UiEnums.cs) and one .razor per component
  Web/WebEndpoints.cs                  + POST /theme
tests/Mise.UnitTests/
  Design/StylesheetTests.cs            colour guard, contrast, legacy-class guard
  ThemeTests.cs, AppNavTests.cs
  Ui/UiRenderer.cs + Ui*ComponentTests.cs
tests/Mise.IntegrationTests/StaticAssetsTests.cs, ThemeRenderingTests.cs
tests/Mise.EndToEndTests/ShellJourneyTests.cs, LayoutSweepTests.cs (+ selector updates in existing files)
```

---

### Task 1: The stylesheet, fonts and guards

**Files:**
- Move: `docs/design/mise.css` → `src/Mise.Server/wwwroot/css/mise.css` (`git mv`)
- Create: `src/Mise.Server/wwwroot/fonts/rubik-latin-wght-normal.woff2`, `src/Mise.Server/wwwroot/fonts/OFL.txt`
- Modify: `src/Mise.Server/Web/Components/App.razor` (link `css/mise.css` after `site.css`, preload the font)
- Test: `tests/Mise.UnitTests/Design/StylesheetTests.cs`, `tests/Mise.IntegrationTests/StaticAssetsTests.cs`

**Interfaces:**
- Produces: CSS classes later tasks use (all of `mise.css` plus the additions below); `RepoPaths.Root` test helper (`tests/Mise.UnitTests/Design/RepoPaths.cs`: walks up from `AppContext.BaseDirectory` to the folder holding `Mise.slnx`).

- [x] **Step 1: Write the failing tests**

`StylesheetTests` (unit):
```csharp
[Fact] public void Raw_colours_appear_only_in_mise_css_custom_properties()
// Scan src/Mise.Server/wwwroot/**/*.css (except mise.css), **/*.js except htmx.min.js, and Web/Components/**/*.razor
// for /#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(/ → none. In mise.css every line matching it also matches /--[a-z0-9-]+\s*:/.
// (site.css/tokens.css are excluded until Task 9 deletes them; list them in an explicit `LegacyFiles` set.)

[Theory]
[InlineData("light")] [InlineData("dark")]
public void Token_pairs_meet_contrast_in_both_themes(string theme)
// Parse the token block for the theme (light: `.mise, .mise[data-theme="light"]`, dark: `.mise[data-theme="dark"]`).
// WCAG relative luminance; assert ≥ 4.5 for: ink/bg, ink/surface, ink/card, muted/bg, muted/surface, muted/raised,
// btn-ink/btn, outline-ink/outline, outline/bg, block-ink on rec|left|frz|take|p1..p5, danger/danger-bg,
// success/success-bg, ink/warn-bg, bg/danger (.btn--danger text).

[Fact] public void Auto_theme_repeats_the_dark_tokens_under_prefers_color_scheme()
// The `@media (prefers-color-scheme: dark) { .mise[data-theme="auto"] {…} }` block declares exactly the same
// custom properties and values as `.mise[data-theme="dark"]`.

[Fact] public void Review_fixes_are_in_the_stylesheet()
// mise.css contains these selectors: ".mise a:where(:not([class]))", ".sr-only", ".table", ".menu", ".menu__item",
// ".person-toggle", ".check-row", ".actionbar", ".chip--warn", ".chip--tap", ".row--dense", ".row__chev",
// ".btn--danger-secondary", ".input--sm", ".input-unit", ".card--add", ".live__dot", ".avatar-link", ".app",
// ".only-phone", ".only-desktop", "@font-face"; and does NOT contain the rule ".mise a {".
```
`StaticAssetsTests` (integration, `[Collection(MiseCollection.Name)]`, anonymous client):
```csharp
[Fact] public async Task Rubik_is_served_from_our_own_origin()
// GET /fonts/rubik-latin-wght-normal.woff2 → 200, Content-Type font/woff2, body starts with "wOF2".
[Fact] public async Task The_stylesheet_loads_no_third_party_fonts()
// GET /css/mise.css → 200; body contains "url(\"../fonts/rubik-latin-wght-normal.woff2\")"; no "googleapis", no "gstatic".
```

- [x] **Step 2: Run them to see them fail**

Run: `dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~StylesheetTests"` and `dotnet test tests/Mise.IntegrationTests --filter "FullyQualifiedName~StaticAssetsTests"`
Expected: FAIL (file not found / 404).

- [x] **Step 3: Fetch the font**

```bash
mkdir -p src/Mise.Server/wwwroot/fonts
curl -fsSL -o src/Mise.Server/wwwroot/fonts/rubik-latin-wght-normal.woff2 https://cdn.jsdelivr.net/npm/@fontsource-variable/rubik@5/files/rubik-latin-wght-normal.woff2
curl -fsSL -o src/Mise.Server/wwwroot/fonts/OFL.txt https://cdn.jsdelivr.net/npm/@fontsource-variable/rubik@5/LICENSE
head -c4 src/Mise.Server/wwwroot/fonts/rubik-latin-wght-normal.woff2   # must print wOF2
```
If jsDelivr is unreachable, `npm pack @fontsource-variable/rubik` in the scratchpad and copy the same two files out.

- [x] **Step 4: Move and fix the stylesheet**

`git mv docs/design/mise.css src/Mise.Server/wwwroot/css/mise.css`, then edit it:
- `@font-face { font-family: "Rubik"; src: url("../fonts/rubik-latin-wght-normal.woff2") format("woff2"); font-weight: 300 900; font-style: normal; font-display: swap; }` at the top.
- **Auto theme:** add `@media (prefers-color-scheme: dark) { .mise[data-theme="auto"] { …the dark declarations, copied verbatim… } }`. Replace `.mise:not([data-theme="dark"]) .tile__icon` with `.mise[data-theme="light"] .tile__icon` plus `@media (prefers-color-scheme: light) { .mise[data-theme="auto"] .tile__icon {…} }`.
- **Fold in `docs/design/css-gaps-from-review.md`** (all items except the storyboard/sitemap ones: `.sb-*`, `.tree`, `.node--*`, which are style-guide-only):
  - link bug: replace `.mise a { color: var(--ink); }` with `.mise a:where(:not([class])) { color: var(--ink); }`;
  - `.mise svg { flex: none; }`; `.rule { align-self: flex-start; }`; `.cook-nav .btn { padding: 0 10px; gap: 4px; white-space: nowrap; }`; `.board__cell .vote-btn { flex: none; }`;
  - `.sr-only` (position absolute, 1 px, `clip-path: inset(50%)`, overflow hidden, white-space nowrap) and `.sr-only--focusable:focus-visible` (undoes it, for the skip link);
  - `.table` (border-collapse; `th` as `.t-label` with 2 px `var(--border)` bottom; `td` 1 px `var(--border)` bottom; cell padding 10px 8px), `.table__row--selected { background: var(--tint); }`;
  - `.menu-wrap` (`details`, position relative; `summary` list-style none), `.menu` (bg `--bg`, 1.5 px `--border`, `--r-md`, `--shadow`, absolute, right 0, min-width 220 px, z-index 20), `.menu__item` (a `.row`-like line, transparent bg, button reset), `.menu__item--danger { color: var(--danger); }`;
  - `button.row, .check-row { border: 0; font: inherit; text-align: left; width: 100%; cursor: pointer; }`, `.list--divided > .check-row` gets the divided border too; `.row--dense { min-height: 44px; padding: 6px 4px; }`; `.row__chev { color: var(--muted); display: inline-flex; }`;
  - `.check-label` (hidden native input with `.sr-only` + `.check` span + text; `input:checked + .check` styled as `.check--on`; `input:focus-visible + .check` gets the focus ring);
  - `.person-toggle` (button: avatar--lg over the name, 2 px `--border`, `--r-lg`; `[aria-pressed="true"]` → 2 px `--outline` + `--tint`; `[aria-pressed="false"] .avatar { opacity: .45 }`), `.avatar--alert { box-shadow: 0 0 0 2px var(--danger); }`, `.avatar-link` (44 px square, inline-flex centre, no underline);
  - `.chip--warn { background: var(--warn-bg); }`, `.chip--tap` and `button.chip` (border none, font inherit, cursor pointer, min-height 44 px, padding 0 14px), `.btn--danger-secondary` (transparent, border and text `--danger`), `.mag--success` (bg `--success`, colour `--success-bg`), `.step-num--accent`, `.stepper--sm` (36 px buttons, value min-width 36 px, 17 px), `.input--sm { min-height: 40px; }`, `.input-unit` (grid: input + muted unit span), `.field-row` (grid auto-fit minmax(8rem,1fr)), `.card--add` (dashed `--border`, transparent), `.live`, `.live__dot` (10 px `--success` circle), `.m-header__title` (flex, gap 8 px, align centre), `.steplist__time { width: 72px; flex: none; }`, `.is-focus` (same outline as `:focus-visible`);
  - `.segmented button { display: inline-flex; align-items: center; justify-content: center; gap: 6px; white-space: nowrap; cursor: pointer; }`;
  - `.actionbar` (sticky, bottom 77 px on phone / 0 on desktop, padding 12px 16px, bg `--bg`, top border);
  - sidebar: `.sidebar { width: 224px; }`, `.nav-item { font-size: 14px; white-space: nowrap; }`, and `.mise .nav-item--active, .mise a.btn--primary, .mise a.btn--accent, .mise a.btn--danger, .mise a.btn-icon--primary, .mise a.chip--selected, .mise a.chip--accent` keep their own colours (belt and braces beside the `:where` fix).
- **App shell section** (new, after "Desktop frame"; `.m-screen` and `.d-app` stay for the style guide):
  - `html.mise, html.mise body { margin: 0; min-height: 100%; }`
  - `.app { min-height: 100dvh; display: flex; flex-direction: column; }`; `.app__main` = `.m-content` padding on phone, `flex: 1; min-width: 0`.
  - `.app > .tabbar { position: sticky; bottom: 0; z-index: 10; padding-bottom: max(18px, env(safe-area-inset-bottom)); }`
  - `@media (max-width: 63.999rem) { .only-desktop { display: none !important; } .btn--sm, .btn-icon--sm { min-height: 44px; } .btn-icon--sm { width: 44px; height: 44px; } .segmented button { min-height: 44px; } }`
  - `@media (min-width: 64rem) { .only-phone { display: none !important; } .app { flex-direction: row; } .app > .sidebar { position: sticky; top: 0; height: 100dvh; overflow-y: auto; } .app__main { padding: 22px 28px; gap: var(--s4); } .actionbar { bottom: 0; } }`
  - `.switch` sits in a 44 px tap area: `.switch { margin: 6px 0; }` plus `.switch-tap` wrapper (inline-flex, min-height 44 px, align centre).
- **Overlays** (for Task 5): `dialog.sheet-dialog`, `dialog.drawer-dialog`, `dialog.dialog-modal` reset (`padding: 0; border: 0; background: transparent; color: inherit; max-width: none;`), `::backdrop { background: var(--scrim); }`; sheet-dialog pinned to the bottom (`margin: auto 0 0; width: 100%;` max-width 40rem centred at ≥ 64rem), drawer-dialog pinned right (`margin: 0 0 0 auto; height: 100dvh; width: min(460px, 100vw)`; its `.drawer` becomes `position: static; height: 100%`), dialog-modal centred with `width: min(32rem, calc(100vw - 32px))`.
- Update the header comment: "Canonical copy. Theme: class "mise" on the root with data-theme auto | light | dark."

- [x] **Step 5: Load it**

In `App.razor`, add `<link rel="preload" href="fonts/rubik-latin-wght-normal.woff2" as="font" type="font/woff2" crossorigin />` and `<link rel="stylesheet" href="css/mise.css" />` **after** `site.css` (both old sheets stay until Task 9; mise.css rules are scoped to `.mise`, so nothing changes visually until Task 2 puts the class on `<html>`).

- [x] **Step 6: Run the tests and the build**

Run: `dotnet build Mise.slnx` → 0 warnings, 0 errors. Rerun both filters from Step 2 → PASS. If a contrast pair fails, change that token value in `mise.css` (and record the old → new value in the commit message).

- [x] **Step 7: Verdicts and commit**

Run `scripts/test.sh unit` and `scripts/test.sh integration`; record each VERDICT block (launch id, `meridian.git.sut-sha`) or "no verdict".
```bash
git add -A src/Mise.Server/wwwroot src/Mise.Server/Web/Components/App.razor docs/design tests/Mise.UnitTests/Design tests/Mise.IntegrationTests/StaticAssetsTests.cs
git commit -m "Design system: mise.css with review fixes, auto theme and app shell; self-hosted Rubik" -m "<trailer lines>"
```

**Builder notes (Task 1, done):**
- Tile icon: `.mise:not([data-theme="dark"]):not([data-theme="auto"]) .tile__icon` instead of `.mise[data-theme="light"] .tile__icon`, so a `.mise` root with no `data-theme` (style guide, renders) keeps the light rule as before; plus the `prefers-color-scheme: light` auto rule as planned.
- Added `color-scheme: light` on `.mise` and `color-scheme: dark` in the dark and auto-dark blocks (form controls and scrollbars follow the theme). The auto test compares custom properties only.
- Step 5's "nothing changes visually" is not quite true: mise.css component classes are global, and `card`, `check`, `chip`, `empty`, `field`, `meta`, `method`, `muted`, `search` are already used by current pages, so they pick up mise.css rules now (mise.css loads after site.css). Its tokens are scoped to `.mise`, so outside it `var(--surface)` and friends are undefined: e.g. `.card` loses its background, `.check` becomes a 28 px box, `.chip` loses its 44 px height. The plan already mixes old and new styles from Task 2 until Task 9 restyles every page; run the e2e tier no later than Task 6 to catch any interaction this causes.
- Contrast: every listed pair already met 4.5:1 in both themes; no token values changed.

---

### Task 2: Theme preference rendered server-side

**Files:**
- Create: `src/Mise.Server/Web/Theme.cs`
- Modify: `src/Mise.Server/Web/WebEndpoints.cs` (map `POST /theme`, add `ThemeForm`), `src/Mise.Server/Web/Components/App.razor`
- Test: `tests/Mise.UnitTests/ThemeTests.cs`, `tests/Mise.IntegrationTests/ThemeRenderingTests.cs`

**Interfaces:**
- Produces (namespace `Mise.Server.Web`):
  ```csharp
  public enum ThemeChoice { Auto, Light, Dark }
  public static class Theme
  {
      public const string CookieName = "mise-theme";
      public static ThemeChoice Parse(string? value);              // "light"/"dark" case-insensitive; anything else → Auto
      public static ThemeChoice FromRequest(HttpRequest request);  // Parse(cookie)
      public static string ToAttribute(ThemeChoice choice);        // "auto" | "light" | "dark"
      public static string ColorScheme(ThemeChoice choice);        // "light dark" | "light" | "dark"
      public static CookieOptions CookieOptions(bool secure, DateTimeOffset now); // Expires now+365d, SameSite Lax, HttpOnly, Path "/", IsEssential, Secure=secure
      public static string SafeReturnUrl(string? returnUrl);       // local path or "/plan"
  }
  ```
  Endpoint `POST /theme` form fields `theme`, `returnUrl`; default (member) policy; antiforgery-checked.

- [x] **Step 1: Write the failing tests**

`ThemeTests` (unit):
```csharp
[Theory] [InlineData("light", ThemeChoice.Light)] [InlineData("DARK", ThemeChoice.Dark)] [InlineData("auto", ThemeChoice.Auto)]
public void Parse_reads_the_three_values(string value, ThemeChoice expected);
[Theory] [InlineData(null)] [InlineData("")] [InlineData("purple")] [InlineData("dark\"><script>")] [InlineData(" light")]
public void Parse_unknown_or_hostile_values_fall_back_to_auto(string? value); // == Auto
[Fact] public void Attribute_and_color_scheme_match_the_choice(); // Dark → "dark"/"dark", Light → "light"/"light", Auto → "auto"/"light dark"
[Fact] public void Cookie_lasts_a_year_and_is_lax();
// now = 2026-12-19T09:00+10:00: Expires == now.AddDays(365), SameSite Lax, HttpOnly true, Path "/", Secure == argument
[Theory] [InlineData("/recipes?q=pie", "/recipes?q=pie")] [InlineData("/more", "/more")]
[InlineData("https://evil.example/", "/plan")] [InlineData("//evil.example", "/plan")] [InlineData("/\\evil.example", "/plan")]
[InlineData("", "/plan")] [InlineData(null, "/plan")] [InlineData("javascript:alert(1)", "/plan")]
public void SafeReturnUrl_only_allows_local_paths(string? input, string expected);
```
`ThemeRenderingTests` (integration, anonymous client; `/not-found` is `[AllowAnonymous]` and renders through `App.razor`):
```csharp
[Fact] public async Task The_theme_cookie_is_rendered_on_the_html_element()
// GET /not-found with header Cookie: mise-theme=dark → html has class "mise", data-theme="dark",
// <meta name="color-scheme" content="dark">.
[Fact] public async Task No_cookie_renders_auto(); // data-theme="auto", color-scheme "light dark"
[Fact] public async Task A_hostile_cookie_renders_auto(); // Cookie: mise-theme=dark%22%3E%3Cscript%3E → data-theme="auto"; body has no "<script>" from it
```
Parse the HTML with AngleSharp (`new HtmlParser().ParseDocument(body)`).

- [x] **Step 2: Run them to see them fail**

Run: `dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~ThemeTests"` → FAIL (type missing); integration filter `ThemeRenderingTests` → FAIL (no data-theme).

- [x] **Step 3: Implement `Theme` in `Web/Theme.cs`**

`SafeReturnUrl`: accept only strings starting with a single `/` whose second character is not `/` or `\`, with no control characters; otherwise `/plan`.

- [x] **Step 4: Render it in `App.razor`**

Add `[CascadingParameter] public HttpContext? HttpContext { get; set; }` in an `@code` block; `choice = HttpContext is null ? ThemeChoice.Auto : Theme.FromRequest(HttpContext.Request)`. Render `<html lang="en-AU" class="mise" data-theme="@Theme.ToAttribute(choice)">` and `<meta name="color-scheme" content="@Theme.ColorScheme(choice)" />` (replacing the fixed one).

- [x] **Step 5: Map `POST /theme`** in `WebEndpoints.MapWebEndpoints`:

```csharp
app.MapPost("/theme", ([FromForm] ThemeForm form, HttpContext http, TimeProvider clock) =>
{
    var choice = Theme.Parse(form.Theme);
    http.Response.Cookies.Append(Theme.CookieName, Theme.ToAttribute(choice), Theme.CookieOptions(http.Request.IsHttps, clock.GetUtcNow()));
    return Results.Redirect(Theme.SafeReturnUrl(form.ReturnUrl));
});
internal sealed class ThemeForm { public string? Theme { get; set; } public string? ReturnUrl { get; set; } }
```
(No `.AllowAnonymous()`: the fallback member policy applies. The UI for it arrives in Task 6, where e2e covers it with and without JavaScript.)

- [x] **Step 6: Run tests and build**

`dotnet build Mise.slnx` clean; both filters PASS.

- [x] **Step 7: Verdicts and commit**

`scripts/test.sh unit`, `scripts/test.sh integration` → quote VERDICT blocks or "no verdict".
`git commit -m "Theme: mise-theme cookie, POST /theme, data-theme rendered server-side"` (+ trailer).

---

### Task 3: UI components: display primitives

**Files:**
- Create in `src/Mise.Server/Web/Components/Ui/`: `Css.cs`, `UiEnums.cs`, `Icons.cs`, `Icon.razor`, `Button.razor`, `IconButton.razor`, `Chip.razor`, `Magnet.razor`, `DayBlock.razor`, `Card.razor`, `Avatar.razor`, `Alert.razor`, `Toast.razor`, `EmptyState.razor`, `PageHeader.razor`
- Modify: `src/Mise.Server/Web/Components/_Imports.razor` (`@using Mise.Server.Web.Components.Ui`)
- Test: `tests/Mise.UnitTests/Ui/UiRenderer.cs`, `tests/Mise.UnitTests/Ui/UiDisplayComponentTests.cs`

**Interfaces:**
- Produces (namespace `Mise.Server.Web.Components.Ui`):
  ```csharp
  internal static class Css
  {
      public static string Join(params string?[] classes);   // skips null/empty, single spaces
      // Merges a caller's "class" into baseClass; returns every other captured attribute unchanged.
      public static IReadOnlyDictionary<string, object> Attrs(string baseClass, IReadOnlyDictionary<string, object>? captured);
  }
  public enum IconName { Recipe, Freezer, Leftovers, Takeaway, Vote, Plus, Minus, Close, Check, ChevronLeft, ChevronRight, Menu,
      Calendar, Book, Search, Cart, Pantry, Flame, Timer, People, Leaf, Settings, Play, Pause, List, Edit, Trash, Warning, Info,
      Link, Grip, Sun, Moon }
  public enum KindTone { Recipe, Freezer, Leftovers, Takeaway }          // → k-recipe | k-freezer | k-leftovers | k-takeaway
  public enum ButtonVariant { Primary, Secondary, Ghost, Danger, DangerSecondary, Accent }
  public enum UiSize { Sm, Md, Lg }
  public enum ChipVariant { Default, Kind, Accent, Outline, Selected, Danger, Success, Warn }
  public enum ChipElement { Span, Link, Button, Label }
  public enum DayBlockState { Filled, Empty, Vote }
  public enum CardVariant { Surface, Outline, Plain, Add }
  public enum AlertTone { Info, Success, Warn, Error }
  public static class Ui { public static string KindClass(KindTone kind); }  // "k-recipe" …
  ```
  Every component below captures unmatched attributes (`[Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? Attributes`) and splats `Css.Attrs(...)` on its root element, so `hx-*`, `name`, `value`, `id`, `aria-*`, `disabled` and an extra `class` pass through.
  | Component | Parameters | Root markup |
  |---|---|---|
  | `Icon` | `IconName Name` (required), `int Size = 20` | `<svg class="icon" width height viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">` + path markup from `Icons.Markup(name)`; `Grip` uses `viewBox="0 0 12 18" fill="currentColor" stroke="none"` |
  | `Button` | `ButtonVariant Variant = Primary`, `UiSize Size = Md`, `bool Block`, `string? Href`, `string Type = "submit"`, `IconName? Icon`, `ChildContent` | `<a class="btn btn--…">` when `Href` set (no `type`), else `<button type=…>`; icon before text |
  | `IconButton` | `IconName Icon`, `string Label` (required → `aria-label`), `bool Primary`, `bool Small`, `string? Href`, `string Type = "submit"` | `.btn-icon[.btn-icon--primary][.btn-icon--sm]` |
  | `Chip` | `ChipVariant Variant`, `KindTone? Kind` (implies `chip--kind k-*`), `IconName? Icon`, `ChipElement Element = Span`, `string? Href`, `ChildContent` | `span`/`a`/`button type=submit`/`label` with `chip chip--…`; Button and Label also get `chip--tap` |
  | `Magnet` | `IconName Icon`, `KindTone? Kind`, `UiSize Size = Md`, `bool Success` | `<span class="mag [mag--sm|mag--lg] [k-*] [mag--success]" aria-hidden="true">` |
  | `DayBlock` | `DateOnly Date`, `KindTone? Kind`, `DayBlockState State` | `<span class="dayblock …"><span>Sat</span><b>19</b></span>` (en-AU `ddd` / `d`) |
  | `Card` | `CardVariant Variant`, `string Tag = "section"` (`section`/`div`/`article`/`li`), `string? Href`, `ChildContent` | `card [card--outline|card--plain|card--add]`; `<a>` when `Href` |
  | `Avatar` | `string Name`, `int? Colour` (1–5), `bool Large`, `bool Alert` | `<span class="avatar pa…pe [avatar--lg] [avatar--alert]" aria-hidden="true">E</span>`; colour defaults to `1 + (sum of UTF-16 code units of Name.ToUpperInvariant()) % 5` |
  | `Alert` | `AlertTone Tone`, `ChildContent` | `<div class="alert alert--…" role="alert|status">` + icon (Info→Info, Success→Check, Warn/Error→Warning) |
  | `Toast` | `IconName? Icon`, `ChildContent` | `<div class="toast" role="status">` |
  | `EmptyState` | `string Title`, `IconName? Icon`, `bool IsPageTitle`, `ChildContent`, `RenderFragment? Actions` | `<section class="empty">` + Magnet Lg + `h1.t-h1` (page title) or `h2.t-h2` + text + actions |
  | `PageHeader` | `string Title`, `string? Sub`, `string? BackHref`, `string BackLabel = "Back"`, `RenderFragment? Actions`, `RenderFragment? TitleContent` (replaces Title text) | `<div class="toolbar page-header">` [phone-only `IconButton ChevronLeft` link `only-phone`] `<div><h1 class="t-h1">…</h1><p class="t-small muted">Sub</p></div>` [actions] |

  `Icons.Markup(IconName)` returns the exact SCREENS-SPEC path strings, plus `Minus` = `<path d="M5 12h14"/>` and `Info` = `<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h0"/>`; rendered via `MarkupString` (constants only, never user input).

- [x] **Step 1: Write the test helper**

`UiRenderer.RenderAsync<TComponent>(object? parameters = null) : Task<AngleSharp.Dom.IElement>`: builds a `ServiceCollection` with `AddLogging()` and `AddRazorComponents()`, a `HtmlRenderer`, renders inside `Dispatcher.InvokeAsync`, parses `ToHtmlString()` with `HtmlParser.ParseFragment` into a wrapper `<div>` and returns that wrapper. `RenderFragment` parameters are passed as `(RenderFragment)(b => b.AddContent(0, "text"))`. If `AntiforgeryToken` cannot resolve `AntiforgeryStateProvider`, register a test subclass returning `new AntiforgeryRequestToken("t", "__RequestVerificationToken")`.

- [x] **Step 2: Write the failing tests** (`UiDisplayComponentTests`)

```csharp
[Fact] Every_icon_is_decorative_and_stroked()   // for each IconName: one svg, aria-hidden="true", focusable="false";
                                                // Grip: fill="currentColor" viewBox "0 0 12 18"; others: stroke="currentColor", fill="none"
[Fact] Minus_and_info_icons_exist()             // Minus contains path d="M5 12h14"; Info contains circle r="9"
[Fact] Button_with_href_is_a_link()             // Href "/recipes/new", Variant Primary → a.btn.btn--primary[href], no type attr
[Fact] Button_defaults_to_a_submit_button()     // button[type=submit].btn.btn--primary
[Fact] Button_variants_and_sizes_map_to_classes() // DangerSecondary+Sm+Block → btn--danger-secondary btn--sm btn--block
[Fact] Button_merges_extra_class_and_passes_htmx()// Attributes {class:"x", hx-post:"/a"} → class has "btn" and "x"; hx-post="/a"
[Fact] IconButton_has_an_accessible_name()      // Label "Previous week" → aria-label; Primary → btn-icon--primary
[Fact] Kind_chip_shows_colour_icon_and_word()   // Kind Freezer, Icon Freezer, text "Freezer" → span.chip.chip--kind.k-freezer contains svg and "Freezer"
[Fact] Chip_as_button_is_a_tap_target()         // Element Button → button[type=submit].chip.chip--tap
[Fact] Magnet_takes_the_kind_colour()           // Kind Recipe, Size Lg → span.mag.mag--lg.k-recipe[aria-hidden=true]
[Fact] DayBlock_shows_short_day_and_date()      // 2026-12-19 → "Sat" and "19"; State Vote → dayblock--vote; Empty → dayblock--empty
[Fact] Card_variants()                          // Outline → card card--outline; Href → a.card; Tag "li" → li.card
[Fact] Avatar_initial_and_stable_colour()       // "ella" → "E"; same class rendered twice; Colour 3 → "pc"; Large → avatar--lg
[Fact] Error_alert_is_announced()               // Error → role="alert", alert--error, svg present; Info → role="status"
[Fact] EmptyState_can_be_the_page_title()       // IsPageTitle → h1.t-h1 "Nothing here"; default → h2.t-h2
[Fact] PageHeader_renders_one_h1_and_a_phone_back_link() // exactly one h1; BackHref "/more", BackLabel "Back to More" → a.only-phone[aria-label="Back to More"][href="/more"]
```

- [x] **Step 3: Run to see them fail**

Run: `dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~UiDisplayComponentTests"` → FAIL (components missing).

- [x] **Step 4: Implement the components** per the Interfaces table. No `@rendermode`, no `@onclick`.

- [x] **Step 5: Run tests and build** — filter PASS; `dotnet build Mise.slnx` clean.

- [x] **Step 6: Verdict and commit**

`scripts/test.sh unit` → VERDICT or "no verdict". `git commit -m "UI components: icons, buttons, chips, magnets, day blocks, cards, avatars, alerts, empty states"` (+ trailer).

**Builder notes (Task 3, done):**
- `UiRenderer` registers only `AddLogging()` (plus the test `AntiforgeryStateProvider`), not `AddRazorComponents()`: the latter needs `IConfiguration` and `IWebHostEnvironment` and `HtmlRenderer` does not need it. Parameters are an `IDictionary<string, object?>` (so captured attributes like `hx-post` can be passed) rather than an `object`.
- Two layout rules added to `mise.css` for the component markup: `.page-header__title` (the title/sub wrapper takes `flex: 1`, as `.toolbar > .t-h1` did) and `.empty__actions` (stacked full-width actions, as in `m-plan-empty`).
- Small additions beyond the table: `Alert` takes an optional `Icon` override (renders use the timer icon on an info alert); `Card` throws on a `Tag` outside section/div/article/li; `IconButton` throws on an empty `Label`. Extra tests: `Toast_is_a_status`, `Css_join_and_attrs_merge_classes`.
- Icon sizes follow the renders: button 18 (sm 16), icon button 18 (sm 16), chip 14, magnet 15/18/24, toast 18, alert 20. Fixed attributes (`aria-hidden`, `role`) are written after the splat so callers can't remove them; `type`/`aria-label` come before it so callers can override.

---

### Task 4: UI components: lists and form controls

**Files:**
- Create in `Web/Components/Ui/`: `ListRow.razor`, `CheckRow.razor`, `TextField.razor`, `SelectField.razor`, `Stepper.razor`, `Segmented.razor`, `Switch.razor`, `Tabs.razor`, `PersonToggle.razor`, `Table.razor`; add records to `UiEnums.cs`
- Test: `tests/Mise.UnitTests/Ui/UiControlComponentTests.cs`

**Interfaces:**
- Consumes: `Css`, `Icon`, `IconButton`, `Avatar` from Task 3.
- Produces:
  ```csharp
  public sealed record SegmentedOption(string Value, string Text, IconName? Icon = null);
  public sealed record TabItem(string Text, string Href, bool Active);
  public sealed record SelectOption(string Value, string Text);
  ```
  | Component | Parameters | Markup |
  |---|---|---|
  | `ListRow` | `string Tag = "div"` (`div`/`li`/`article`), `string? Href`, `string? Title`, `string? Sub`, `RenderFragment? Lead`, `RenderFragment? Trail`, `RenderFragment? ChildContent` (body instead of Title/Sub), `bool Chevron`, `bool Selected`, `bool Done`, `bool Dense` | `.row [row--selected][row--done][row--dense]`, `<a>` when Href; body `.row__body > .row__title + .row__sub`; chevron `span.row__chev > Icon ChevronRight` |
  | `CheckRow` | `bool Checked`, `bool Auto` (ticked because it's on hand), `string Title`, `string? Sub`, `string? CheckedLabel`, `string? UncheckedLabel`, `RenderFragment? Trail`, `bool Dense` | `<button type="submit" class="row check-row [row--done when Checked]" role="checkbox" aria-checked="true|false" aria-label=(Checked ? CheckedLabel : UncheckedLabel)>` + `span.check[.check--on|.check--auto]` (Icon Check when checked) + body + trail. Caller wraps it in its form. |
  | `TextField` | `string Id`, `string Label`, `string? Name`, `string? Value`, `string Type = "text"`, `string? Hint`, `string? Error`, `bool Multiline`, `int Rows = 4`, `bool Small`, `string? Unit`, `bool HideLabel`, `RenderFragment? ChildContent`, captured attributes → the generated control | `div.field > label.field__label[for=Id][.sr-only]` + control + `p.field__hint#Id-hint` + `p.field__error#Id-error[role=alert]`. Without ChildContent the control is `input.input[.input--sm]` / `textarea.textarea` with `id`, `name`, `value`, `aria-describedby` (hint/error ids), `aria-invalid="true"` + `input--invalid` when Error. With ChildContent (Blazor `InputText` etc.) the child is rendered instead; caller passes `class="input"`. `Unit` wraps the control in `span.input-unit` with `<span class="muted">kg</span>`. |
  | `SelectField` | `Id`, `Label`, `Name`, `IReadOnlyList<SelectOption> Options`, `string? Value`, `Hint`, `Error`, `bool HideLabel`, `RenderFragment? ChildContent` | same shell, `select.select` with the matching option `selected` |
  | `Stepper` | `string Label` (group name), `int Value`, `string? Unit`, `string Action`, `string? HxTarget`, `string HxSwap = "outerHTML"`, `int Min = 0`, `int Max = 100`, `string DecreaseLabel`, `string IncreaseLabel`, `bool Small` | `div.stepper[.stepper--sm][role=group][aria-label]` with two `<form method="post" action=Action [hx-post hx-target hx-swap]>` each holding `<AntiforgeryToken/>`, `<input type=hidden name="delta" value="-1|1">` and an `IconButton` (Minus / Plus, labels from params, `disabled` at Min / Max), and `span.stepper__value` "2" + optional unit `span.t-small muted` between them |
  | `Segmented` | `string Label`, `string Name`, `IReadOnlyList<SegmentedOption> Options`, `string Selected` | `div.segmented[role=radiogroup][aria-label]` of `<button type="submit" name=Name value role="radio" aria-checked>` (icon + text). Caller wraps it in its form. |
  | `Switch` | `bool On`, `string Label` | `span.switch-tap > button.switch[type=submit][role=switch][aria-checked][aria-label]` |
  | `Tabs` | `string Label`, `IReadOnlyList<TabItem> Items` | `nav.tabs[aria-label] > a.tab[.tab--active][aria-current=page when Active]` (links, not ARIA tabs: they navigate) |
  | `PersonToggle` | `string Name`, `bool Pressed`, `string? Sub`, `int? Colour`, `bool Alert` | `button.person-toggle[type=submit][aria-pressed]` > `Avatar Large` + `span` name + optional `span.t-small.muted` |
  | `Table` | `string Caption`, `bool ShowCaption`, `RenderFragment Head`, `RenderFragment Body` | `table.table > caption[.sr-only] + thead > tr (Head) + tbody (Body)`; callers mark a row `class="table__row--selected"` |

- [x] **Step 1: Write the failing tests** (`UiControlComponentTests`)

```csharp
[Fact] ListRow_link_with_chevron()        // Href "/pantry", Title "Pantry", Sub "What we have", Chevron → a.row[href] .row__title "Pantry", .row__sub, .row__chev svg
[Fact] ListRow_states()                   // Selected+Done+Dense → row--selected row--done row--dense; Tag "li" → li.row
[Fact] CheckRow_is_a_checkbox_button()    // Checked=false, UncheckedLabel "Already have butter" → button[type=submit][role=checkbox][aria-checked=false][aria-label="Already have butter"], .check not .check--on
[Fact] CheckRow_checked_and_auto()        // Checked → aria-checked=true, .check--on, svg; Checked+Auto → .check--auto
[Fact] TextField_labels_and_describes()   // Id "title", Label "Title", Hint "Up to 200", Error "Give it a title" → label[for=title]; input#title.input.input--invalid[aria-invalid=true][aria-describedby="title-hint title-error"]; p#title-error[role=alert]
[Fact] TextField_multiline_unit_and_hidden_label() // Multiline Rows 10 → textarea.textarea[rows=10]; Unit "kg" → .input-unit containing "kg"; HideLabel → label.sr-only
[Fact] TextField_wraps_a_bound_child()    // ChildContent "<input id='x' class='input'>" → rendered, no generated input
[Fact] SelectField_marks_the_selected_option() // Options [("1","Pantry"),("3","Garden")], Value "3" → option[value=3][selected]
[Fact] Stepper_posts_deltas()             // Action "/freezer/b1/adjust", HxTarget "#freezer-list", Value 2, Unit "portions" → two forms[action][hx-post="/freezer/b1/adjust"][hx-target="#freezer-list"]; inputs name=delta -1 and 1; buttons aria-label DecreaseLabel/IncreaseLabel; value text "2"
[Fact] Stepper_disables_at_the_bounds()   // Value 0, Min 0 → decrease button disabled; increase enabled
[Fact] Segmented_is_a_radiogroup_of_submit_buttons() // Name "theme", Selected "dark" → div[role=radiogroup][aria-label]; 3 button[type=submit][name=theme][role=radio]; only value=dark has aria-checked=true
[Fact] Switch_reports_its_state()         // On → button.switch[role=switch][aria-checked=true][aria-label="In season"]
[Fact] Tabs_mark_the_current_page()       // second item Active → a.tab--active[aria-current=page]; others no aria-current
[Fact] PersonToggle_pressed_state()       // Pressed false → button.person-toggle[aria-pressed=false] containing .avatar.avatar--lg and the name
[Fact] Table_has_a_caption_for_screen_readers() // Caption "Roast guides" → table.table caption.sr-only; Head/Body fragments inside thead/tbody
```

- [x] **Step 2: Run to see them fail** — `dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~UiControlComponentTests"` → FAIL.

- [x] **Step 3: Implement the components** per the table.

- [x] **Step 4: Run tests and build** — PASS; `dotnet build Mise.slnx` clean.

- [x] **Step 5: Verdict and commit** — `scripts/test.sh unit`; `git commit -m "UI components: rows, check rows, fields, stepper, segmented, switch, tabs, person toggle, table"` (+ trailer).

**Builder notes (Task 4, done):**
- `PersonToggle` gets an extra `string? FieldName` parameter for the button's form `name`: Blazor binds parameters case-insensitively, so a captured `name` attribute would land on the `Name` (person) parameter. Pass `value` as a captured attribute.
- `Stepper` writes `hx-post`/`hx-target`/`hx-swap` only when `HxTarget` is set; without it the forms are plain posts.
- `CheckRow` with `Checked && Auto` renders `check--auto` *instead of* `check--on` (they are alternative fills). `Dense` adds `row--dense`.
- `ListRow` throws on a `Tag` outside div/li/article (as `Card` does); the body is a `span.row__body` so it is valid inside an `<a>`.
- `TextField`/`SelectField` omit `aria-describedby` and `aria-invalid` when there is no hint/error; `SelectField` also takes captured attributes for the generated select. Shared `Field.DescribedBy` helper in `Ui/Field.cs`.
- `Table` caption gets `sr-only` unless `ShowCaption`.

---

### Task 5: UI components: overlays and menu

**Files:**
- Create in `Web/Components/Ui/`: `Overlay.razor` (shared), `BottomSheet.razor`, `Drawer.razor`, `Dialog.razor`, `Menu.razor`, `MenuItem.razor`; `OverlayKind` in `UiEnums.cs`
- Test: `tests/Mise.UnitTests/Ui/UiOverlayComponentTests.cs`

**Interfaces:**
- Consumes: `Icon`, `Css`.
- Produces:
  - `BottomSheet` / `Drawer` / `Dialog`: `string Id` (required), `string Title`, `bool Open`, `RenderFragment ChildContent`, `RenderFragment? Actions`. All render through `Overlay` with `OverlayKind { Sheet, Drawer, Dialog }`:
    `<dialog id=Id class="sheet-dialog|drawer-dialog|dialog-modal" aria-labelledby="{Id}-title" [open]>` > `div.sheet` (with `span.sheet__handle`) | `div.drawer` | `div.dialog` > header row (`h2.t-h2#{Id}-title` + `<form method="dialog"><button class="btn-icon" aria-label="Close">Icon Close</button></form>`) + body + `div.toolbar` actions.
    `<form method="dialog">` closes natively without JavaScript; with JS later phases open them with `showModal()` after an htmx swap. A page reached without JS renders the overlay with `Open = true` as its content.
  - `Menu`: `string Label` (required), `IconName Icon = Menu`, `RenderFragment ChildContent` → `<details class="menu-wrap"><summary class="btn-icon"><Icon/><span class="sr-only">Label</span></summary><div class="menu">…</div></details>`. No `role="menu"` (it is a disclosure of plain links/buttons; ARIA menus need arrow-key scripting we don't ship).
  - `MenuItem`: `string Text`, `IconName? Icon`, `string? Href`, `bool Danger`, captured attributes → `a.menu__item` or `button.menu__item[type=submit]` (+ `menu__item--danger`).

- [x] **Step 1: Write the failing tests** (`UiOverlayComponentTests`)

```csharp
[Fact] BottomSheet_is_a_labelled_dialog()   // Id "add", Title "Add dinner", Open → dialog#add.sheet-dialog[open][aria-labelledby=add-title]; h2#add-title "Add dinner"; .sheet__handle
[Fact] Closed_overlay_has_no_open_attribute()
[Fact] Overlays_close_without_javascript()  // form[method=dialog] button[aria-label=Close] in each of BottomSheet, Drawer, Dialog
[Fact] Drawer_and_dialog_classes()          // Drawer → dialog.drawer-dialog > .drawer; Dialog → dialog.dialog-modal > .dialog
[Fact] Menu_is_a_details_disclosure()       // Label "Actions for Tuesday dinner" → details.menu-wrap > summary containing .sr-only text; .menu; no [role=menu]
[Fact] MenuItem_link_or_button()            // Href → a.menu__item[href]; no Href + Danger → button[type=submit].menu__item.menu__item--danger
```

- [x] **Step 2: Run to see them fail** — filter `UiOverlayComponentTests` → FAIL.
- [x] **Step 3: Implement** per Interfaces.
- [x] **Step 4: Run tests and build** — PASS; clean build.
- [x] **Step 5: Verdict and commit** — `scripts/test.sh unit`; `git commit -m "UI components: bottom sheet, drawer, dialog and menu"` (+ trailer).

**Builder notes (Task 5, done):**
- The overlay header row is `div.overlay__head` (title left, close form right), a new rule in `mise.css` replacing the renders' inline flex styles; `.overlay__head > form` has no margin. The actions `div.toolbar` renders only when `Actions` is set.
- `Overlay` throws on an empty `Id` (it names the dialog and its title); `Menu` throws on an empty `Label`. Captured attributes (extra `class`, `hx-*`) pass through the wrappers to the `<dialog>` / `<details>`.
- Extra test: `Overlay_passes_extra_attributes_and_needs_an_id`.
- Verdict: `scripts/test.sh unit` reached Meridian (launch 2827405297526034826) but returned `RESULT: NO VERDICT` (no `mise` project to attribute the run to), so no verdict.

---

### Task 6: App shell: sidebar, phone header and tabs, More page, theme switch

**Files:**
- Create: `src/Mise.Server/Web/AppNav.cs`, `src/Mise.Server/Web/Components/Layout/ThemeSwitch.razor`, `src/Mise.Server/Web/Components/Pages/More.razor`
- Create: `tests/Mise.EndToEndTests/Nav.cs` (`internal static class Nav`)
- Modify: `src/Mise.Server/Web/Components/Layout/MainLayout.razor` (rewrite), `tests/Mise.EndToEndTests/E2eFixture.cs` (`SignInAsync` gains optional viewport and colour scheme), `tests/Mise.EndToEndTests/PlanJourneyTests.cs:139`, `tests/Mise.EndToEndTests/KitchenJourneyTests.cs:31,38` (nav selectors)
- Test: `tests/Mise.UnitTests/AppNavTests.cs`, `tests/Mise.EndToEndTests/ShellJourneyTests.cs`

**Interfaces:**
- Consumes: `Theme`, `ThemeChoice` (Task 2); `Icon`, `IconName`, `Avatar`, `Segmented`, `SegmentedOption`, `ListRow`, `Card`, `Button`, `PageHeader` (Tasks 3–4).
- Produces:
  ```csharp
  namespace Mise.Server.Web;
  public sealed record NavItem(string Text, string Href, IconName Icon, string[] Covers); // Covers: path prefixes that make it active
  public static class AppNav
  {
      public static IReadOnlyList<NavItem> Sidebar(bool isParent); // Plan /plan, Recipes /recipes, What can we make /cook, Shopping /shopping,
                                                                   // Pantry /pantry, Freezer /freezer, Roast guides /roasts (parents only)
      public static IReadOnlyList<NavItem> Tabs { get; }           // Plan /plan, Recipes /recipes, Cook /cook, Shopping /shopping,
                                                                   // More /more (Covers /more, /settings, /pantry, /freezer, /roasts)
      public static IReadOnlyList<NavItem> More(bool isParent);    // Pantry, Freezer, Roast guides (parents)
      public static bool IsActive(NavItem item, string path);      // path = "/" + base-relative path without query/fragment;
                                                                   // true when path equals a Covers entry or starts with entry + "/"
  }
  public static class SignedIn { public static bool IsMember(ClaimsPrincipal user); } // parent or child claim (put in AppNav.cs)
  ```
  `SignInAsync(string username, bool javaScript = true, int width = 1280, int height = 800, ColorScheme? colorScheme = null)` in `E2eFixture`.
  `ThemeSwitch` parameters: `ThemeChoice Current`, `string ReturnUrl`, `string Label = "Theme"`.

- [x] **Step 1: Write the failing unit tests** (`AppNavTests`)

```csharp
[Fact] Tabs_are_plan_recipes_cook_shopping_more()   // Texts in order; icons Calendar, Book, Flame, Cart, Menu
[Fact] Roast_guides_are_for_parents_only()         // Sidebar(true) contains "Roast guides"; Sidebar(false) doesn't; same for More()
[Theory]
[InlineData("Plan", "/plan/2026-12-19", true)] [InlineData("Recipes", "/recipes/abc/prep", true)]
[InlineData("Recipes", "/recipesx", false)] [InlineData("More", "/freezer", true)] [InlineData("Plan", "/", false)]
public void IsActive_matches_whole_path_segments(string tab, string path, bool expected);
```

- [x] **Step 2: Write the failing e2e tests** (`ShellJourneyTests`, `[Collection(E2eCollection.Name)]`)

```csharp
[Fact] Desktop_has_a_sidebar_and_no_tab_bar()
// 1280×800 parent on /shopping: GetByRole(Navigation, "Main") visible with links Plan, Recipes, What can we make, Shopping,
// Pantry, Freezer, Roast guides; the Shopping link has aria-current="page"; locator(".tabbar") hidden; exactly one h1 on the page.
[Fact] Phone_has_a_tab_bar_and_a_more_page()
// 390×844: ".tabbar a" visible, texts Plan, Recipes, Cook, Shopping, More; ".sidebar" hidden; click More → URL /more,
// h1 visible text "More", rows Pantry and Freezer; Pantry row navigates to /pantry and the More tab has aria-current="page".
[Fact] Phone_header_links_to_the_account()       // 390×844: a.avatar-link[aria-label="Signed in as <username>"] → /more
[Fact] A_child_sees_no_roast_guides()            // child-…: sidebar and /more have no "Roast guides"
[Fact] Shopping_count_shows_whats_left_to_buy()
// read the count on the sidebar Shopping item (0 if absent); create a recipe with two unique ingredients; plan it for today
// (POST via the plan page's add form for today's dinner, as PlanJourneyTests.AddAsync does); back on /plan the count is +2.
[Fact] Theme_choice_persists_and_renders_server_side()        // JS on
[Fact] Theme_choice_works_without_javascript()                // JS off
// both: on /more choose "Dark" in the Appearance radiogroup → URL ends /more, html[data-theme=dark],
// the Dark radio aria-checked=true; context cookie mise-theme=dark; goto /recipes → html[data-theme=dark];
// choose "Auto" → data-theme=auto. Also from the desktop sidebar switch on /recipes?q=pie → back at /recipes?q=pie.
[Fact] Auto_follows_a_dark_device()
// colorScheme Dark, no cookie: computed background-color of body == "rgb(15, 18, 32)"; html[data-theme=auto].
[Fact] An_anonymous_page_renders_without_the_app_chrome()
// fresh context (not signed in) → /not-found: h1 "Nothing here"; no nav named "Main"; no theme radiogroup; no .count.
[Fact] The_shell_fits_a_320px_phone()
// 320×640 on /more and /plan: document.documentElement.scrollWidth <= 320; every visible ".tabbar a" has height ≥ 44.
```

- [x] **Step 3: Run to see them fail**

`dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~AppNavTests"` → FAIL; `dotnet test tests/Mise.EndToEndTests --filter "FullyQualifiedName~ShellJourneyTests"` → FAIL.

- [x] **Step 4: Implement `AppNav` and `ThemeSwitch`**

`ThemeSwitch` = `<form method="post" action="/theme" class="theme-switch"><AntiforgeryToken/><input type="hidden" name="returnUrl" value=ReturnUrl/><Segmented Label Name="theme" Selected=Theme.ToAttribute(Current) Options=[auto "Auto", light "Light" (Sun), dark "Dark" (Moon)]/></form>`.

- [x] **Step 5: Rewrite `MainLayout.razor`**

Inject `MiseApiClient`, `NavigationManager`, `TimeProvider`, `IConfiguration`; `[CascadingParameter] HttpContext`. In `OnInitializedAsync`: `member = SignedIn.IsMember(user)`; `path` and `returnUrl` (path + query) from `Nav`; `theme = Theme.FromRequest(...)`; when `member`, `toBuy = (await Api.GetShoppingListAsync(Weeks.ToText(Weeks.StartOf(Weeks.Today(Clock, Configuration))))).Items.Count(i => !i.Checked)` inside `try { } catch (Exception e) when (e is not OperationCanceledException) { toBuy = null; }`. Markup (the `@Body` must render even before the count loads; guard only the count):
```html
<a class="sr-only sr-only--focusable" href="#main">Skip to content</a>
<div class="app">
  @if (member) {
  <aside class="sidebar only-desktop">
    <a class="wordmark" href="/plan">mise</a>
    <nav class="nav" aria-label="Main"> per AppNav.Sidebar: <a class="nav-item [nav-item--active]" href [aria-current=page]><Icon/>Text [<span class="count"><span class="sr-only">, </span>23<span class="sr-only"> to buy</span></span>]</a> </nav>
    <div class="sidebar__foot"> <ThemeSwitch/> <span class="t-small muted"><a href="/more">Name</a> · <form method="post" action="/signout" class="inline-form"><AntiforgeryToken/><button class="link-btn">Sign out</button></form></span> </div>
  </aside>
  <header class="m-header only-phone"><a class="wordmark" href="/plan">mise</a><a class="avatar-link" href="/more" aria-label="Signed in as Name"><Avatar Name/></a></header>
  } else { <header class="m-header"><span class="wordmark">mise</span></header> }
  <main id="main" class="app__main">@Body</main>
  @if (member) { <nav class="tabbar only-phone" aria-label="Main"> per AppNav.Tabs: <a href [aria-current=page]><Icon Size=22/>Text [count on Shopping]</a> </nav> }
</div>
```
Add to mise.css: `.sidebar__foot { margin-top: auto; display: flex; flex-direction: column; gap: 10px; }`, `.link-btn` (button reset, font-weight 700, underline, ink colour), `.inline-form { display: inline; margin: 0; }`, `.tabbar .count { position: absolute; … }` only if needed to keep the tab ≥ 44 px without wrapping.
Name = `User.Identity?.Name`, falling back to "You". The `wordmark` is a link, never an `h1`.

- [x] **Step 6: Add `More.razor`** (`@page "/more"`, `@page "/settings"`)

```html
<PageHeader><TitleContent><span class="only-phone">More</span><span class="only-desktop">Settings</span></TitleContent></PageHeader>
<section class="list" aria-label="Household"> AppNav.More(isParent) as <ListRow Href Title Sub Chevron Lead=<Magnet Icon [Kind Freezer for Freezer]/>/> </section>
<Card Variant="Plain" aria-labelledby="appearance"><h2 class="t-h3" id="appearance">Appearance</h2><ThemeSwitch Label="Appearance"/>
  <p class="t-small muted">Auto follows this device's light or dark setting. Each device remembers its own choice.</p></Card>
<Card Variant="Plain" aria-label="Your account"> <Avatar Large/> "Signed in as {Name}" + "Parent: can change the plan and the recipes" | "Child: can see the plan and vote" ;
  <form method="post" action="/signout"><AntiforgeryToken/><Button Variant="Secondary" Block>Sign out</Button></form></Card>
```
Row subtitles: Pantry "What we have at home", Freezer "Meals we've made ahead", Roast guides "Times and temperatures for roasts". On desktop lay the three sections in `div.settings-grid` (2 columns ≥ 64rem, add the class to mise.css).

- [x] **Step 7: Update existing e2e selectors and the fixture**

`E2eFixture.SignInAsync` passes `ViewportSize = new() { Width = width, Height = height }` and `ColorScheme = colorScheme` to `NewContextAsync`. Add `Nav.MainNav(IPage page, string link) : ILocator` in `Nav.cs` = `page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByRole(AriaRole.Link, new() { Name = link })` (hidden navs are excluded by role locators, so the phone tab bar never collides with the sidebar) and replace `nav a:has-text('Freezer')` (PlanJourneyTests:139), `nav a:has-text('Pantry')` and `nav a:has-text('What can we make')` (KitchenJourneyTests:31, 38) with `MainNav(page, …).ClickAsync()`.

- [x] **Step 8: Run tests and build**

`dotnet build Mise.slnx` clean; `AppNavTests` PASS; `dotnet test tests/Mise.EndToEndTests` (whole project: shell + every existing journey) PASS.

- [x] **Step 9: Verdicts and commit**

`scripts/test.sh unit`, `scripts/test.sh e2e` → VERDICT blocks or "no verdict".
`git commit -m "App shell: desktop sidebar, phone header and tab bar, More page with the theme switch"` (+ trailer).

**Notes from the build (Task 6):**
- `SignedIn` also has `IsParent(user)` and `Name(user)` (falls back to "You"), shared by the layout and More.
- Icons follow the renders: What can we make uses `Search`, Roast guides `Timer`.
- `html.mise body { background: var(--bg); color: var(--ink); }` added to mise.css: `site.css` still styles `body` until Task 9, and `Auto_follows_a_dark_device` needs the mise background. Old pages that still use `tokens.css` colours may look mixed in dark until Tasks 7–9 restyle them.
- The shopping count is hidden when nothing is left to buy (0), not shown as "0".
- `scripts/test.sh` gave `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 7: Restyle recipes and roast guides

**Files:**
- Modify: `Web/Components/Pages/RecipeList.razor`, `RecipeView.razor`, `RecipeEdit.razor`, `RecipePrep.razor`, `Roasts.razor`, `RoastEdit.razor`; `Web/Components/Partials/RecipeResults.razor`, `IngredientList.razor`, `IngredientPreview.razor`, `StartPrepping.razor`
- Modify tests: `tests/Mise.EndToEndTests/RecipeJourneyTests.cs:56-57,73`
- Test: `tests/Mise.UnitTests/Design/StylesheetTests.cs` (+ `Recipe_pages_use_no_legacy_classes`)

**Interfaces:**
- Consumes: Ui components (Tasks 3–5); `PageHeader` with `BackHref` for Roasts/RoastEdit (`/more`, "Back to More") and RecipeView/Edit/Prep (`/recipes`, "Back to recipes").

**Restyle rules (apply to every file in this task and in Task 8):**
| Old | New |
|---|---|
| `div.page-head` + `h1` + actions | `PageHeader Title Sub Actions` |
| `a/button.button[.primary][.danger][.small]` | `Button Variant=Secondary|Primary|Danger Size=Sm` (Delete actions: `DangerSecondary`, except the final confirm which is `Danger`); icon-only → `IconButton` |
| `button.link` | `Button Variant=Ghost Size=Sm` |
| `.card`, `.panel`, `.card-link` | `Card` (`Plain` for form panels) or `ListRow` for list entries |
| `.error`, `.form-error`, `.success`, `role=alert` paragraphs | `Alert Tone=Error|Success` |
| `.badge` | `Chip` (`Variant=Success` for "Cooked", `Kind=Freezer Icon=Freezer` "Freezer") |
| `section.empty` | `EmptyState` (`IsPageTitle` when it carries the page's `h1`) |
| `.visually-hidden` | `.sr-only` |
| `<label>`+`<input>` pairs, `InputText`/`InputNumber`/`InputTextArea`/`InputSelect` | `TextField`/`SelectField`; bound Blazor inputs go in `ChildContent` with `class="input"` / `"textarea"` / `"select"`, keeping their `id`s |
| `<table>` | `Table` |
| `.muted small`, `.hint` | `t-small muted` / `TextField Hint` |
Keep every route, form `action`/`method`, `name`, `id`, htmx attribute, visible button text, `data-*` attribute (roast-timer.js reads `data-roast-timer`, `data-offset`, `data-left`, `data-start`, `data-reset`, `data-status`) and the hook classes listed in "Calls made" #9. Match the structure and copy of the renders: `m-recipes`/`d-recipes`, `m-recipe`/`d-recipe`, `m-recipe-edit`/`d-recipe-edit`, `m-import`, `m-recipe-roast`, `m-roast-timeline`/`m-start-roast`, `m-roast-guides`, `m-roast-guide-edit`/`d-roast-guide-edit`, but do not add features they show that don't exist yet (tag filters, step timing rules, people, cook sessions).

Specifics:
- RecipeList: search is `div.search` + `Icon Search` + `TextField HideLabel Label="Search recipes" Type="search"` (keep `name=q`, its `hx-get`/`hx-target="#results"`); "Add recipe" is `Button Href="/recipes/new" Icon=Plus` (parents only, as now).
- RecipeResults: `div#results > div.list` of `ListRow Href Title=recipe.Title` with a `meta` sub line (time, serves) and tag `Chip`s; keep the "no matches" text as `EmptyState`.
- RecipeView: title `PageHeader` (one `h1` = the recipe title), `div.meta`, ingredients `ul#ingredients` of `li.ing` (`span.ing__qty` + text) inside `IngredientList`; method `ol.method.steps` of `li.method__step` with `span.method__num`; the scale form keeps `#servings` and the "Scale" button.
- RecipeEdit: two `Card Variant=Plain` forms (import, recipe); fields via `TextField` wrapping the bound inputs; `#ingredient-preview` holds `IngredientPreview` rendered as `Table Caption="How the lines read"`; delete form keeps "Delete this recipe" as `Button Variant=DangerSecondary`.
- RecipePrep / StartPrepping: `.prep-card` is a `Card Variant=Outline`; `.roast-summary` a `Card`; `.timeline` an `ol.steplist.timeline` of `li.steplist__item` with `span.time.steplist__time t-num` (keep the classes roast-timer.js toggles: `upcoming`/`current`/`done` are added on the `li`; add `.timeline li.current` → `steplist__item--current` look and `.timeline li.done` → `steplist__item--done` look in mise.css).
- Roasts: each guide a `Card Variant=Plain class="match"` with its figures in `Table`; RoastEdit fields via `TextField Unit="min"`/`"°C"` and the doneness grid as `div.field-row`.

- [x] **Step 1: Add the failing guard test**

```csharp
[Fact] public void Recipe_pages_use_no_legacy_classes()
// For the ten files above: take every literal class="…" value (regex class="([^"@]*)"), split on whitespace; no token is in
// {button, primary, small, danger, link, badge, page-head, panel, card-link, error, success, form-error, visually-hidden, hint};
// and no file contains "style=".
```
- [x] **Step 2: Run it** — `dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~Recipe_pages_use_no_legacy_classes"` → FAIL.
- [x] **Step 3: Update the e2e selectors that this markup changes**

`RecipeJourneyTests.cs:56` `#results .card` → `#results .row`; `:57` `#results .card h2` → `#results .row .row__title`; `:73` `#results .card` → `#results .row`. Nothing else in `RecipeJourneyTests` or `KitchenJourneyTests` changes (ids, `.steps li`, `#ingredients li`, `.match`, `.prep-card`, `.roast-summary`, `.timeline li .time`, `tbody tr` all survive).
- [x] **Step 4: Restyle the ten files** per the rules above.
- [x] **Step 5: Run tests and build** — `dotnet build Mise.slnx` clean; guard PASS; `dotnet test tests/Mise.EndToEndTests --filter "FullyQualifiedName~RecipeJourneyTests|FullyQualifiedName~KitchenJourneyTests"` PASS (covers the htmx search and parse paths and the no-JS recipe flow).
- [x] **Step 6: Verdicts and commit** — `scripts/test.sh unit`, `scripts/test.sh e2e`; `git commit -m "Restyle recipes and roast guides onto the UI components"` (+ trailer).

**Notes (Task 7, as built):**
- RecipePrep's back link goes to the recipe (`/recipes/{id}`, "Back to the recipe"), not `/recipes`: that is where the page came from and the old visible "Back to the recipe" button is kept (desktop only; the phone gets the `PageHeader` chevron).
- The roast timer root (`data-roast-timer`, `data-key`, `data-oven-in`) moved from the old `section.card` to `section.roast-timeline`; `[data-status]` is now a `p.t-h3`. roast-timer.js only queries attributes, so nothing changed there.
- RoastEdit's doneness grid is one `div.doneness-row` per doneness (name + `field-row` of two `TextField HideLabel` with `Unit="min / kg"` / `"°C"`) instead of a `Table`, keeping the `MinutesPerKg[i]`/`TargetCoreC[i]` names and the aria labels.
- Layout helpers added to mise.css's Recipes section (`.tags`, `.recipe-row`, `.recipe__body` two columns on desktop, `.form-stack`, `.form-actions`, `.field-inline`, `.card__head`, `.card-list`, `.roast-summary`/`.stat`, `.doneness-row`, timeline `current`/`done` looks). One shim, `.timeline > .steplist__item`, cancels site.css's left border until Task 9 deletes site.css.
- The search field's visible label is sr-only ("Search recipes"); the source field reads "Source link" with a hint, as in the renders.
- `scripts/test.sh unit` (launch 763014223571385996) and `scripts/test.sh e2e` (launch 524964776929914203), `meridian.git.sut-sha` 6c367cba…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 8: Restyle plan, shopping, freezer, pantry and what can we make

**Files:**
- Modify: `Web/Components/Pages/Plan.razor`, `Shopping.razor`, `Freezer.razor`, `Pantry.razor`, `Cook.razor`; `Web/Components/Partials/DayCard.razor`, `ShoppingListView.razor`, `FreezerList.razor`, `PantryList.razor`
- Modify tests: `tests/Mise.EndToEndTests/PlanJourneyTests.cs:64,146,154,170`
- Test: `StylesheetTests` (+ `Plan_and_kitchen_pages_use_no_legacy_classes`, same rule as Task 7 over these nine files)

**Interfaces:**
- Consumes: Ui components; the restyle rules table from Task 7 (apply it verbatim).

Specifics (the plan *redesign*, Tonight card, add sheet and kinds are phase 2; here the existing seven day cards and per-slot forms are restyled, not restructured):
- Plan: `PageHeader Title="Week of 19 December"` with actions `IconButton ChevronLeft "Previous week"`, `Button Variant=Secondary Size=Sm "This week"`, `IconButton ChevronRight "Next week"`, `Button Href=/shopping/{week} Icon=Cart "Shopping list"`; error → `Alert Error`.
- DayCard: `section.day.card` (`Card Variant=Outline` when today, keeping `id="d-<date>"` and the `day`, `day-name` hooks); heading row = `DayBlock Date State=(any planned ? Filled : Empty) Kind=(first planned dinner: Freezer if FreezerBatchId set, else Recipe)` + `h2.t-h3.day-name` + `span.day-date`; each slot `div.slot.slot-<name>` with `span.section-title`; each entry `div.entry.planned|candidate` laid out as a `ListRow`-style `.row` (candidates use `tile--vote` dashed outline) holding `Magnet` (kind) + title + sub ("serves 8", "+4 to freeze") + chips (`Chip Kind=Freezer Icon=Freezer` "Freezer"; `Chip Variant=Success Icon=Check` "Cooked"; `span.vote-count`) + action buttons (`Button Size=Sm`: Vote = `Primary` when it's my vote else `Secondary`; Pick `Accent`; Cooked / Cooked & froze `Secondary`; Remove `DangerSecondary`). The add form keeps `form.add-entry`, `select[name=meal]` (now `SelectField HideLabel`), `input[name=servings]`, `input[name=extraToFreeze]` (`TextField Small`), and its two buttons' text. Keep `hx-target="closest .day"`.
- Shopping / ShoppingListView: week sub line "Sat 19 – Fri 25 December"; `h2.section-title` "To buy (n)" / "Already have (n)"; lists `ul.shopping-items[.have].list.list--divided` of `li.shopping-item` each containing its existing form (hidden `key`, `checked`, hx attributes) whose submit is now a `CheckRow Dense Checked Auto=(OnHand != "") Title=item.Name Sub=sources CheckedLabel="Need {name} after all" UncheckedLabel="Already have {name}"`; amounts in `span.item-amount.t-num` (Trail), sources in `span.item-sources`; "in the garden"/on-hand text stays.
- Freezer / FreezerList: add form in `Card Variant=Plain` (`#fz-name`, `#fz-portions` via `TextField`, "Add to freezer" `Button Icon=Plus`); each batch `ListRow Tag="li" class="freezer-item"` with `Magnet Kind=Freezer Icon=Freezer`, title, sub "Frozen 3 October", `Chip Variant=Warn` "4 months old" when stale, `span.item-amount` "4 portions", and for parents `Stepper Small Action="/freezer/{id}/adjust" HxTarget="#freezer-list" DecreaseLabel="One fewer portion of {name}" IncreaseLabel="One more portion of {name}"` plus delete `IconButton Trash "Delete {name}"` in its existing form. Children see no buttons (as now).
- Pantry / PantryList: add form in `Card Variant=Plain` (`#pt-name` TextField, `#pt-where` SelectField Pantry/Fridge/Garden with values 1/2/3, "Add" `Button`); items grouped as now, each `ListRow Tag="li" class="pantry-item"` with the season toggle as `Switch On=item.InSeason Label="{name} in season"` inside its existing form (garden items) and "Ready to pick" `Chip Variant=Success Icon=Leaf`; delete `IconButton Trash`.
- Cook (What can we make): the `form.match-form` in a `Card`; each have-item a `Chip Element=Label` wrapping its checkbox in the `.check-label` pattern (keep the `input` inside `.chip` and its `name`/`checked`); "Find recipes" `Button`; each result `Card Variant=Plain class="match"` with missing items as `Chip`s and "Plan for tonight" `Button` in its existing form.

- [x] **Step 1: Add the failing guard test** `Plan_and_kitchen_pages_use_no_legacy_classes` → run → FAIL.
- [x] **Step 2: Update the e2e selectors this markup changes**

`PlanJourneyTests.cs:64` `butter.Locator("button.tick")` → `butter.GetByRole(AriaRole.Checkbox)`; `:146` `.entry.planned .badge.freezer` → `.entry.planned .chip.k-freezer` (text still "Freezer"); `:154` `.form-error` → `.alert--error`; `:170` `button:has-text('−1')` → `row.GetByRole(AriaRole.Button, new() { Name = $"One fewer portion of {name}" })`. Everything else stays.
- [x] **Step 3: Restyle the nine files.**
- [x] **Step 4: Run tests and build** — clean build; guard PASS; `dotnet test tests/Mise.EndToEndTests --filter "FullyQualifiedName~PlanJourneyTests|FullyQualifiedName~KitchenJourneyTests"` PASS (covers htmx day/shopping/freezer/pantry swaps and the no-JS planning and freezer flows).
- [x] **Step 5: Verdicts and commit** — `scripts/test.sh unit`, `scripts/test.sh e2e`; `git commit -m "Restyle plan, shopping, freezer, pantry and what can we make onto the UI components"` (+ trailer).

**Notes (Task 8, as built):**
- Small additions to the UI layer: `CheckRow SubClass` (puts the `item-sources` hook on the sub line) and `PlanView.WeekRange` / `Age` / `Frozen` (pure text helpers, unit-tested in `PlanViewTests`). `FreezerList` injects the clock for the age chip ("4 months old"), which replaces the old "Eat soon" badge.
- Entries and freezer/pantry rows are hand-written `li.row` markup rather than `ListRow`: they hold forms, and `ListRow`'s body is a `span`. Candidates get a dashed outline via `.entry.candidate` (not `tile--vote`, whose column layout would stack the magnet over the text). Slot headings stay `h3.section-title` (not `span`) to keep the heading outline.
- Shopping's `h1` is now "Shopping" with the week as its sub line ("Sat 19 – Fri 25 December"), as in `m-shopping`. Pantry's season toggle is a `Switch`; "Ran out"/"Finished" became a trash `IconButton` keeping the aria label "We've run out of {name}". The freezer's "Remove" became `IconButton Trash` "Delete {name}".
- mise.css gains a "Plan, shopping, freezer, pantry, what can we make" section, plus a marked shim block cancelling site.css's rules on hook classes (`.day`, `.shopping-item(s)`, `.freezer-item`, `.pantry-item`, `.check`, `.chip`, `.match-form`, `.add-entry`) until Task 9 deletes site.css. `.week` uses `minmax(min(19rem, 100%), 1fr)` so the plan fits a 320 px phone; `.page-header__title` gets `flex-basis: 12rem` so page actions wrap under the title on phones instead of squeezing it.
- `scripts/test.sh unit` (launch 1790738927162950599) and `scripts/test.sh e2e` (launch 1174703381248110465), `meridian.git.sut-sha` 5135ec5d…: both `RESULT: NO VERDICT` (no Meridian project `mise` for the key), so there is no verdict for this task.

---

### Task 9: Last pages, remove the old stylesheets, whole-app sweep

**Files:**
- Modify: `Web/Components/Pages/Home.razor` (unchanged redirect; no markup), `Denied.razor`, `NotFound.razor`, `Web/Components/App.razor` (drop `tokens.css`, `site.css` links)
- Delete: `src/Mise.Server/wwwroot/css/tokens.css`, `src/Mise.Server/wwwroot/css/site.css`
- Modify: `tests/Mise.UnitTests/Design/StylesheetTests.cs` (remove the `LegacyFiles` exemption; widen the legacy-class guard to all of `Web/Components/**/*.razor`)
- Test: `tests/Mise.EndToEndTests/LayoutSweepTests.cs`

**Interfaces:**
- Consumes: everything above.

- Denied (`m-denied`): `EmptyState IsPageTitle Icon=Warning Title="You can't do that"` + existing text + `Button Href="/plan" Variant=Secondary` "Back to the plan" — keep the h1 text (RecipeJourneyTests:127 asserts it). NotFound (`d-notfound`): `EmptyState IsPageTitle Title="Nothing here"` + text + `Button Href="/plan"` "Back to the plan". (Link target changes from /recipes to /plan, matching the renders; no test depends on it.)

- [x] **Step 1: Write the failing tests**

`StylesheetTests`:
```csharp
[Fact] public void Only_mise_css_remains()          // wwwroot/css contains exactly mise.css; App.razor links only css/mise.css
[Fact] public void No_page_uses_legacy_classes()     // the Task 7 rule over every .razor under Web/Components
```
`LayoutSweepTests` (e2e; set up one recipe with a roast guide and plan it this week first so every page has content):
```csharp
public static TheoryData<string> Pages => ["/plan", "/recipes", "/recipes/new", "/recipes/{id}", "/recipes/{id}/edit",
    "/recipes/{id}/prep", "/cook", "/pantry", "/freezer", "/shopping", "/roasts", "/roasts/new", "/more", "/denied", "/not-found"];
[Theory, MemberData(nameof(Pages))] Every_page_fits_a_320px_phone(string path)
// 320×640 parent: scrollWidth <= 320; every visible .btn, .btn-icon, .tabbar a, .chip--tap, .switch-tap has boundingBox height >= 44.
[Theory, MemberData(nameof(Pages))] Every_page_has_one_h1_in_both_layouts(string path)
// at 390×844 and 1280×800: exactly one visible h1.
[Theory, MemberData(nameof(Pages))] Every_page_renders_dark(string path)
// cookie mise-theme=dark: html[data-theme=dark]; computed body background "rgb(15, 18, 32)".
```
- [x] **Step 2: Run to see them fail** — unit filter `StylesheetTests` → FAIL (old files exist); e2e filter `LayoutSweepTests` → FAIL wherever a page overflows or a target is small.
- [x] **Step 3: Restyle Denied and NotFound; delete `tokens.css` and `site.css`; drop their links from `App.razor`.**
- [x] **Step 4: Fix whatever the sweep finds** in `mise.css` (e.g. `overflow-wrap: anywhere` on long titles, wrapping toolbars, `.btn--sm` targets) or the page markup. No inline styles.
- [x] **Step 5: Run everything and build** — `dotnet build Mise.slnx` clean; `buf lint` clean (no proto change expected); `dotnet test tests/Mise.UnitTests`, `tests/Mise.IntegrationTests`, `tests/Mise.EndToEndTests` all PASS locally (diagnostic only).
- [x] **Step 6: Verdicts**

Run `scripts/test.sh all`. Report each tier's VERDICT block (launch id, `meridian.git.sut-sha`, `results:` line, `RESULT:`), or "no verdict" for any tier without one. Do not substitute any local reading.
- [x] **Step 7: Commit**

```bash
git add -A src/Mise.Server tests
git commit -m "Finish phase 1: restyle Denied and NotFound, remove tokens.css and site.css, whole-app layout sweep" -m "<trailer lines>"
```

**Notes (Task 9, as built):**
- Step 2's red: the unit filter failed as expected (`Only_mise_css_remains`, and the colour guard once its `LegacyFiles` exemption went). The e2e sweep was already green before the deletions (mise.css loads last and the earlier tasks had fixed overflow and targets), so it stands as a regression guard rather than a red test. `No_page_uses_legacy_classes` also passed on first run: Tasks 7–8 had already cleared every component.
- The sweep's recipe (roast guide, planned for today's dinner) lives in a class fixture, `LayoutSweepTests.SweepRecipe`, that takes it off the plan when the sweep ends. Leaving it planned put "2 to buy" on the Shopping tab and broke `ShellJourneyTests.Phone_has_a_tab_bar_and_a_more_page` (its tab labels assume an empty list).
- NotFound's text adds the render's "The link may be old, or the recipe was deleted." The h1 stays "Nothing here" (`ShellJourneyTests` asserts it); the render's "We couldn't find that page" is left for a later copy pass.
- mise.css lost the shims that only cancelled site.css (`.timeline > .steplist__item` and the hook-class block in the plan/kitchen section); nothing else needed fixing.
- `scripts/test.sh all`, `meridian.git.sut-sha` 904d03eb…: unit launch 490112456049928258, integration launch 2326716045459433008, e2e launch 2790661734366397919; each `results: none`, `RESULT: NO VERDICT` (execution unattributed: no Meridian project `mise` for the key). There is no verdict for this task, or for phase 1.

---

## Self-review notes

- Spec coverage (phase 1 slice): mise.css + review fixes + tokens.css deleted (Tasks 1, 9); Rubik self-hosted (1); theme cookie, `POST /theme`, server-rendered `data-theme`, Auto/Light/Dark control in More and sidebar (2, 6); phone header + tabs Plan/Recipes/Cook/Shopping/More and desktop sidebar on one markup at 64rem (1, 6); every Ui component named in the phase brief incl. minus and info icons (3–5); every existing page restyled with no behaviour change and e2e kept green (7–9); spec e2e item "theme switch persists and data-theme renders server-side" (6). Out of scope by design: kinds, takeaway, leftovers, move/defer/skip, people, step rules, cook sessions, BlazingStory.
- Names used across tasks: `Theme`, `ThemeChoice`, `AppNav`, `NavItem`, `SignedIn.IsMember`, `Css.Attrs`, `IconName`, `KindTone`, `ButtonVariant`, `UiSize`, `ChipVariant`, `ChipElement`, `DayBlockState`, `CardVariant`, `AlertTone`, `OverlayKind`, `SegmentedOption`, `TabItem`, `SelectOption`, `UiRenderer.RenderAsync`, `E2eFixture.SignInAsync(username, javaScript, width, height, colorScheme)`, `Nav.MainNav`.
