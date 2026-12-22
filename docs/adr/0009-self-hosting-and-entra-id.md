# ADR-0009 — Self-hosting kit and the Entra ID pattern

## Status

Accepted
**Date:** 2026-12-22
**Applies:** IDN-002, IDN-003, IDN-010, IDN-020, IDN-022, IDN-030, IDN-042; ARCH-080 (one runtime image)

## Context

Mise should be installable by another household on their own hardware with their own Entra ID tenant, not only on the
original family's server with its mock sign-in. That needs a published image, a Compose kit, and a fixed answer to how
Entra ID is set up, because Mise's pages forward the person's access token to Mise's own API on loopback: the token has
to be for Mise, not Microsoft Graph.

## Decision

- **D1: one multi-arch image on GHCR.** GitHub Actions builds `linux/amd64` and `linux/arm64` natively on their own
  runners, pushes each by digest and publishes one manifest list, `ghcr.io/<owner>/mise`. Pull requests build both but
  push nothing.
- **D2: one app registration** is both the web client and the API. It exposes `api://<client-id>/access_as_user`,
  issues v2 access tokens (`requestedAccessTokenVersion: 2`) whose audience is the client id, and Mise asks for that scope
  at sign-in through `Auth:Scopes`. Two registrations (web + API) would add an on-behalf-of hop for no gain: there is
  one API and one front end, in one host.
- **D3: app roles, not groups,** carry `parent` and `child` in the `roles` claim, with assignment required on the
  enterprise app. They work on the free tier and need no group ids in configuration (IDN-030); groups remain possible
  through `Auth:RoleClaimType` and `Auth:RoleMap`.
- **D4: certificate credential preferred,** sent as a `private_key_jwt` assertion built with the platform identity
  libraries (IDN-002), not Microsoft.Identity.Web. A client secret still works. Either comes from configuration (IDN-042).
- **D5: Caddy is the reference proxy** in the kit (automatic Let's Encrypt, one short file), behind a Compose profile so
  a household with its own proxy leaves it out. The original family's Traefik setup stays in `deploy/traefik`.
- **D6: no secrets to generate.** Data-protection keys live in a volume and VAPID keys in the database (made on first
  use), so a fresh install needs only the database password and the Entra values.

## Consequences

- All Entra changes are configuration: the mock provider used by local development, the tests and the original
  deployment keeps working with the defaults (no extra scopes, no certificate).
- MCP clients need their own registration: Entra ID has no dynamic client registration (ADR-0008).
- The CI job runs the unit tier only; the integration and end-to-end tiers need Docker infrastructure and a remote
  browser, and their verdict comes from Meridian (ARCH-063).

## Revisit when

Entra ID gains dynamic client registration, or Mise gains a second API that would justify separate registrations.
