# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What Mise is

A .NET system for a family's kitchen:

1. **Recipes**: store and manage the family's recipes.
2. **Meal planning**: plan meals for the week from those recipes.
3. **Shopping**: turn the week's plan into items added to a Coles shopping cart.

The repository is greenfield: no solution, projects or tooling exist yet. Update this file with real build, test and run commands as they land; do not document commands that do not exist.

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

Per ARCH-063, whether tests passed is answered by Meridian, the system of record, not by a local TRX, console line or exit code. A run that didn't report to Meridian has no verdict. No Meridian reporting wrapper exists for Mise yet. Until one does, say that tiers ran without a verdict rather than claiming a pass.

## API-first: gRPC + PostgreSQL

These are the platform defaults, adopted as-is with no deviation. The API comes first, and every client is a consumer of it:

- **The contract is the `.proto`**. Design and review a feature's proto before writing its handler or UI. Boundary types, routes and clients are generated; only handlers are hand-written, behind the generated service bases (ARCH-001–005). Write field and method descriptions in the proto (ARCH-006).
- **Proto is the IDL; clients speak HTTP/JSON.** The proto defines the services and messages. Every RPC carries a `google.api.http` annotation, and the API serves those routes through gRPC-JSON transcoding (ARCH-003). The web front end and the Coles extension both call these REST/JSON routes, never gRPC. Do not hand-write controllers alongside the transcoded routes. A shape transcoding can't express gets a documented carve-out (ARCH-010).
- **Contract evolution** is additive within a versioned package. `buf lint` and `buf breaking` gate CI (ARCH-007, ARCH-008).
- **Storage** is PostgreSQL with EF Core native tables: no JSONB-as-schema. Migrations are in code, applied at boot, forward-only, and never edited once applied (ARCH-020–022).

## Web UI: static SSR + htmx

Decided in `docs/adr/0002-static-ssr-with-htmx.md`. Razor components render with Blazor **static SSR** only: never add `@rendermode`, a SignalR circuit or WebAssembly. Partial updates are htmx attributes hitting endpoints that return component fragments (`RazorComponentResult`). Every action must also work as a plain form post without JavaScript. No MudBlazor: it needs interactivity.

## Coles trolley integration

Decided in `docs/adr/0001-coles-trolley-integration.md`. Mise produces the shopping list as stockcodes and quantities. A browser extension in the family's logged-in coles.com.au tab applies it through the undocumented `PATCH /api/bff/trolley/store/{storeId}` endpoint. The quantity **sets** the line total, so read the trolley first and re-read it to confirm. Mise never stores Coles credentials. Product links are the fallback.

## Household, identity and hosting

- **Single household** (`docs/adr/0003-single-household.md`): no tenant column, no row-level security and no tenant claim. This deviates from ARCH-023 and IDN-033. Authorisation still applies.
- **Sign-in**: OIDC with Entra ID, following the `platform-identity-oidc` standard (IDN-nnn) with no deviation. Authorization Code + PKCE, using the platform ASP.NET Core OIDC/JWT libraries only. No local passwords.
- **Coles extension auth**: the extension signs in through the same Entra ID app with PKCE (`chrome.identity.launchWebAuthFlow`) and sends the token in the `Authorization` header (IDN-022). No API keys or personal tokens.
- **Roles**: two app-owned roles, `parent` and `child`, mapped from claims by configuration, never hard-coded group ids (IDN-030). Parents manage recipes and the meal plan, and push the list to Coles. Children can view and make suggestions. Deny by default; every mutating RPC re-checks the role server-side, whatever the UI shows (IDN-032, IDN-034).
- **Hosting**: a home server/NAS with Docker Compose. One all-in-one container plus PostgreSQL, with Wolverine on the PostgreSQL transport (ARCH-031, ARCH-040, ARCH-082). Aspire for local development (ARCH-045).
- **Remote access**: a self-hosted reverse proxy (Caddy or Traefik) with Let's Encrypt on our own domain, port-forwarded from the router. Mise is **internet-facing**, so deny-by-default auth (IDN-032) is the real perimeter. Never add an anonymous endpoint without deliberately marking it public. Readiness and health endpoints must not leak internals.

## Open decisions

- Coles terms of service: not yet checked. Check them before shipping the extension (ADR-0001).
