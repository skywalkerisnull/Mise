# ADR-0003 — Single household, no tenant isolation

## Status

Accepted
**Date:** 2026-12-17
**Deviates from:** ARCH-023 (tenant column + `FORCE ROW LEVEL SECURITY`), IDN-033 (tenant from the token)

## Context

ARCH-023 isolates tenants inside the database, and IDN-033 derives the tenant from the token. Both assume several customers share one deployment. Mise serves exactly one household, on a server that household owns.

## Decision

### D1 — One deployment, one household

There is no tenant column, no row-level security policy and no tenant claim. Every row belongs to the household that runs the deployment.

### D2 — Authorisation still applies

Single-tenant is not the same as unauthenticated. Users still sign in via OIDC, and every mutation is still checked server-side against the user's role (IDN-032, IDN-034). Only the tenant dimension is dropped.

## Revisit when

- A second household (for example, extended family) wants to share one deployment instead of running its own.

Adding tenancy later means a tenant column on every table, row-level security policies, and a data migration. That cost is accepted.

## Consequences

- **Positive.** Simpler schema, queries and tests. No row-level security to set up in integration tests.
- **Negative.** Becoming multi-household is a migration, not configuration.
