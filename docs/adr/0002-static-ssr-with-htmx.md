# ADR-0002 — Blazor static SSR with htmx for the web UI

## Status

Accepted. Amended by ADR-0004
See also: ADR-0005 (the dev-only component catalogue's interactive host, outside the app)
**Date:** 2026-12-17
**Deviates from:** ARCH-070 (Blazor Server + MudBlazor by default)

## Context

ARCH-070 makes interactive Blazor Server with MudBlazor the default. Interactive Blazor Server keeps a SignalR circuit open for every user, holding that user's state on the server. Mise is a household app, mostly used on phones: in the kitchen, and at the shops. A dropped connection there stalls the page until the circuit reconnects. Most of what Mise does is forms and lists: recipes, the week's plan, the shopping list.

## Decision

### D1 — Static server-side rendering

Pages are Razor components rendered with Blazor **static SSR**. There are no interactive render modes: no `@rendermode`, no SignalR circuit and no WebAssembly. Forms post with `[SupplyParameterFromForm]` and enhanced form handling.

Amended by ADR-0004: one notify-only SignalR hub, `/hubs/cook`, may tell open cook session pages that the session changed. It carries no state and is not a circuit.

### D2 — htmx for partial updates

Interactivity comes from htmx attributes on plain HTML. Endpoints return Razor component fragments (`RazorComponentResult`) for htmx to swap in. JavaScript is written only where htmx cannot do the job.

### D3 — Pages work without JavaScript

Every action works as a full page post first, and htmx improves it. That way a flaky connection or a failed script never blocks the core flows.

### D4 — No MudBlazor

MudBlazor's components depend on an interactive render mode, so they don't fit. Mise uses its own small set of components on plain HTML and CSS. ARCH-071 (design tokens, not literals) and ARCH-072 (a design reference before implementation) still apply.

## Revisit when

- A feature needs rich client-side state that htmx makes awkward, such as drag-and-drop planning with live feedback. Interactive mode could then be used for that one page.
- The cost of building our own components outweighs what MudBlazor would have saved.

## Consequences

- **Positive.** No circuits: stateless, cheap to host, and resilient to bad mobile connections. Pages are plain HTML responses, so they are easy to test at the HTTP level.
- **Negative.** No MudBlazor component library. We design and build our own components. htmx partial endpoints are a second routing surface to keep tidy.
