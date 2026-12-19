# ADR-0005 — An interactive host for the component catalogue only

## Status

Accepted
**Date:** 2026-12-19
**Amends:** ADR-0002 (scope only: D1 still holds for everything under `src/`)

## Context

Goal 7 of the fridge-door redesign asks for a component library in the repository: a `ui/Mise.Stories`
BlazingStory project with one story per component state, rendering the same Razor components the app uses
(`Web/Components/Ui/*`).

ADR-0002 D1 rules out interactive rendering: no `@rendermode`, no SignalR circuit, no WebAssembly. BlazingStory
has no static-SSR host. Its explorer, args panel and preview iframe are an interactive Blazor app, so the
catalogue cannot exist under D1 as written.

The Ui components themselves are static. They have no event handlers and render the same markup whatever hosts
them, so the catalogue can show them exactly as the app does even though its own shell is interactive.

## Decision

### D1 — Interactive server rendering, in `ui/Mise.Stories` only

`ui/Mise.Stories` may run BlazingStory's interactive server host
(`BlazingStoryServerComponent<IndexPage, IFramePage>`, `AddInteractiveServerComponents`). The render mode is set
once, on the host pages. Nothing under `src/` gains `@rendermode`, `AddInteractive*`, a circuit or WebAssembly.

### D2 — Dev-only, never deployed

The catalogue is a development tool. It is not copied into the `Dockerfile`, not composed by `Mise.AppHost`, and
never runs in production. Its project sets `IsPublishable` and `IsPackable` to false. `Mise.Server` never
references BlazingStory. Run it with `dotnet run --project ui/Mise.Stories` (http://localhost:5610).

### D3 — Stories render the real, static components

Stories render `Web/Components/Ui/*` and the screens built from them, with SCREENS-SPEC sample data. A story never
sets a render mode or a theme, and never adds `@onclick` or another event handler to a Mise component. The
`ThemePair` layout renders each story twice, light and dark (screen stories add `ThemeStack`, which stacks the
two), with the real `mise.css` (embedded from `src/Mise.Server/wwwroot` on every build, so it never drifts).

## Consequences

- **Positive.** Every component state is visible in both themes in one place, rendered by the same Razor
  components and stylesheet as the app, which makes visual review and design-reference checks quick.
- **Negative.** The catalogue shows how things look, not how they behave. In the catalogue, htmx swaps,
  `panel.js`, `board.js`, the roast and cook timers, and form posts do not run: `stories.js` cancels every form
  submit and in-story link click, and logs "Story: would go to …" instead. The app's e2e suite keeps covering that
  behaviour.
- **Negative.** Each story's markup appears twice in the preview document, so ids repeat once per pane. Stories
  are not interactive, so this does no harm, and the e2e tests scope their queries to a pane.
- **Guards.** `StoriesProjectTests` (unit) fails if the catalogue leaves the solution, reaches the `Dockerfile` or
  Aspire, loses `IsPublishable=false`, if anything under `src/` mentions BlazingStory or renders interactively, or
  if a story file sets a render mode or a theme. `StoriesHostTests` (e2e) pins the stylesheet, the two panes and
  the click guard.

## Revisit when

- BlazingStory offers a static-SSR host. Then the catalogue drops its interactive host and this ADR is superseded.
- A Ui component needs its own interactivity. That is a change to ADR-0002 for the app, not something to try out
  in the catalogue first.
- The catalogue is wanted on the server (for example, for review from a phone). Deploying an interactive host is
  a new decision, with its own auth and its own reason.
