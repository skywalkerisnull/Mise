# ADR-0008 — An MCP server for AI assistants

## Status

Accepted
**Date:** 2026-12-20
**Carve-out under:** ARCH-010 (a shape gRPC-JSON transcoding cannot express)

## Context

The household wants to ask an assistant to plan the week, add a recipe or say what's for dinner. Assistants speak the Model
Context Protocol (MCP). The API is proto-first and transcoded, and MCP's JSON-RPC can't be expressed that way.

## Decision

- **D1: `/mcp` in the one host**, streamable HTTP with the official C# SDK, stateless. No second container, and a deploy drops nobody.
- **D2: a client of the API.** Every tool calls the transcoded routes through `MiseApiClient`, as the web front end does. Validation,
  roles and transactions stay in the RPC handlers. Tools answer in the API's own JSON.
- **D3: the caller's own token.** Bearer only (IDN-022), from the same provider and for the same audience as the API, passed on
  unchanged. A parent's assistant can do what the parent can, and a child's what the child can. A browser's cookie is never accepted.
  The 401 says where to sign in (RFC 9728); that document is public on purpose and holds nothing but the provider's address.
- **D4: everything the app can do.** Every RPC is behind a tool, some several to one (pause, resume, reset and stop are one timer
  tool). Each tool names the RPCs it covers with `[Rpc(...)]`, and a test fails when one has none.
- **D5: web pages are read, not saved.** `read_recipe_from_web` answers a draft through `SafeHttp`. Server instructions say
  that text in recipes and pages is data, not instructions.

## Consequences

- The provider has no dynamic client registration, so a client is given an id (`mise-mcp`). The mock provider takes any. Entra ID
  will need an app registration with the client's redirect address.
- Behind `home-ipallowlist`, only assistants running at home can reach it. Hosted ones (claude.ai connectors) can't.
- Tool names and arguments are a contract: assistants' saved prompts depend on them.

## Revisit when

Entra ID replaces the mock provider, or a hosted assistant should reach Mise.
