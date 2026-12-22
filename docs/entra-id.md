# Signing in with Microsoft Entra ID

Mise has no passwords of its own. People sign in through an OpenID Connect provider (the `platform-identity-oidc`
standard, IDN-001..IDN-051), and Entra ID is the one it is built for. Changing provider is configuration, never code
(IDN-003): local development and the tests use a mock OIDC server with the same settings.

This page sets up **one app registration** that is both Mise's web sign-in and Mise's API. That is what Mise's design
needs: the pages call Mise's own `/v1` API over loopback, forwarding the signed-in person's **access token** as a
bearer (IDN-022), so that token must be issued *for Mise's API*, not for Microsoft Graph. [ADR-0009](adr/0009-self-hosting-and-entra-id.md)
records why.

Throughout, `mise.example.com` is your Mise address and `<client-id>` / `<tenant-id>` are the GUIDs Entra gives you.

## What you'll end up with

| Setting | Value |
| --- | --- |
| Authority | `https://login.microsoftonline.com/<tenant-id>/v2.0` |
| Client ID | the app's Application (client) ID |
| Audience | the same client ID (v2 access tokens carry it as `aud`) |
| API scope asked for at sign-in | `api://<client-id>/access_as_user` |
| Credential | a certificate (preferred) or a client secret |
| Role claim | `roles`, with app role values `parent` and `child` |

## 1. Register the app

Entra admin centre → **Identity → Applications → App registrations → New registration**.

- **Name:** `Mise`.
- **Supported account types:** *Accounts in this organizational directory only* (single tenant).
- **Redirect URI:** platform **Web**, `https://mise.example.com/signin-oidc`.

Note the **Application (client) ID** and **Directory (tenant) ID** on the Overview page.

## 2. Authentication

**Authentication** blade, under the Web platform:

- Redirect URIs: keep `https://mise.example.com/signin-oidc` and add `https://mise.example.com/signout-callback-oidc`
  (where Entra returns after signing out). Both are matched exactly (IDN-012).
- **Front-channel logout URL:** `https://mise.example.com/signout-oidc`. Signing out elsewhere ends the Mise session too.
- **Implicit grant and hybrid flows:** leave *Access tokens* and *ID tokens* **unticked**. Mise uses the authorization
  code flow with PKCE only (IDN-010).
- **Allow public client flows:** No.

Signing out of Mise (More → Sign out) clears Mise's cookie and ends the Entra session too (IDN-013).

## 3. A credential

Mise is a confidential client: it proves who it is when it exchanges the code for tokens. Pick one, and keep it out of
the repository (IDN-042).

**Certificate (preferred).** No shared secret leaves the server. Make one (or use your PKI):

```bash
openssl req -x509 -newkey rsa:3072 -sha256 -days 730 -nodes -subj "/CN=mise" -keyout mise.key -out mise.crt
openssl pkcs12 -export -inkey mise.key -in mise.crt -out mise.pfx -passout pass:   # empty password, or set one
```

Upload `mise.crt` under **Certificates & secrets → Certificates**. Give Mise the `.pfx` (with its private key) through
`Auth:ClientCertificatePath` (and `Auth:ClientCertificatePassword` if it has one). Mise signs a short-lived PS256
assertion with it (`private_key_jwt`) using the platform identity libraries (IDN-002). Rotating it is uploading the new
certificate, swapping the file and restarting Mise; no code changes.

**Client secret.** **Certificates & secrets → Client secrets → New client secret.** Copy the *Value* (not the Secret
ID) into `Auth:ClientSecret`. Secrets expire: put the expiry in your calendar and rotate before it.

If both are set, the certificate wins.

## 4. Expose an API

**Expose an API** blade:

1. **Application ID URI → Add**, and accept the default `api://<client-id>`.
2. **Add a scope:**
   - Scope name: `access_as_user`
   - Who can consent: *Admins only*
   - Admin consent display name: `Use Mise as the signed-in person`
   - Admin consent description: `Lets Mise's pages and the household's AI assistants call Mise on behalf of the signed-in person.`
   - State: Enabled

Then **API permissions → Add a permission → My APIs → Mise → Delegated → `access_as_user`**, and **Grant admin consent
for <your tenant>**. Microsoft Graph's `User.Read` (added by default) can stay or go: Mise doesn't call Graph.

## 5. v2 access tokens

**Manifest** blade: set `"requestedAccessTokenVersion": 2` (in the newer manifest view it is under
`api.requestedAccessTokenVersion`). Without it, Entra issues v1 tokens whose issuer
(`https://sts.windows.net/<tenant-id>/`) doesn't match the v2 authority, and the API rejects every call (IDN-020).

## 6. App roles: parent and child

Mise's role vocabulary is its own (IDN-030): *parent* plans, edits recipes and manages the household; *child* can look,
vote, cook and change the pantry. It maps them from a claim by configuration, never from hard-coded group ids.

**App roles → Create app role**, twice:

| Display name | Allowed member types | Value | Description |
| --- | --- | --- | --- |
| Parent | Users/Groups | `parent` | Plans meals, edits recipes, manages the household |
| Child | Users/Groups | `child` | Views, votes, cooks and updates the pantry |

Then **Enterprise applications → Mise**:

- **Properties → Assignment required? → Yes.** Only people you assign can sign in at all.
- **Users and groups → Add user/group:** assign each household member **Parent** or **Child**. (Assigning a group needs
  Entra ID P1; on the free tier assign people one by one.)

Assigned roles arrive in both the ID token and the access token as `roles`, which is Mise's default
`Auth:RoleClaimType`, and the default `Auth:RoleMap` maps `parent` → parent and `child` → child. Someone signed in with
no role assigned gets nothing: every page and API call is denied (IDN-032).

Prefer security groups? Set `Auth:RoleClaimType=groups`, add the *groups* claim under **Token configuration**, and map
each group's Object ID: `Auth:RoleMap:parent:0=<group-object-id>`, `Auth:RoleMap:child:0=<group-object-id>`.

**Optional:** under **Token configuration → Add optional claim**, add `given_name` to the access token. Mise links a
first sign-in to the person in the household with the same first name; without `given_name` it uses the first word of
`name`, which is usually the same.

## 7. Configure Mise

As environment variables (the self-host kit's `.env` sets these for you; see [self-hosting.md](self-hosting.md)):

```bash
Auth__Authority=https://login.microsoftonline.com/<tenant-id>/v2.0
Auth__ClientId=<client-id>
Auth__Audience=<client-id>
Auth__Scopes__0=api://<client-id>/access_as_user
Auth__ClientCertificatePath=/etc/mise/certs/mise.pfx     # or Auth__ClientSecret=<secret value>
Auth__RoleClaimType=roles                                 # the default
```

`Auth:Scopes` is what makes the access token Mise's: at sign-in Mise asks for `openid profile` plus these. Without it,
Entra hands back a Graph token and every page fails with 401 from the API.

How it behaves:

- Sessions last as long as the ID token (an hour by default). After that the next page goes back through Entra, which
  signs the person straight back in while their Entra session lasts (IDN-013).
- Keys come from Entra's discovery document and rotate on their own (IDN-021); nothing is pinned.

## 8. AI assistants (MCP)

Mise's MCP server is at `https://mise.example.com/mcp` (ADR-0008). It takes the same bearer tokens as `/v1`: an
assistant acts as the person who connected it, with their role. An unauthenticated call gets a 401 pointing at
`/.well-known/oauth-protected-resource/mcp` (RFC 9728), which names your Entra authority and lists the scopes, including
`api://<client-id>/access_as_user` once `Auth:Scopes` is set.

Entra ID has no dynamic client registration, so the assistant needs a registration of its own:

1. **New registration** `Mise MCP client`, single tenant. Under **Authentication**, add the redirect URI your MCP
   client documents (for a desktop client usually *Mobile and desktop applications* with `http://localhost`; for a
   hosted one, its callback address). Set **Allow public client flows: Yes** for a desktop client that has no secret.
2. **API permissions → My APIs → Mise → `access_as_user`**, and grant admin consent.
3. In the assistant, enter this registration's client ID and the scope `api://<client-id-of-Mise>/access_as_user`.

The token it gets is for Mise (its `aud` is Mise's client ID) and carries the person's `parent`/`child` role from
Mise's enterprise app, so nothing else changes. Some MCP clients also send an RFC 8707 `resource` parameter set to the
`/mcp` address; if Entra refuses the sign-in over it, use a client that lets you give the scope yourself.

## Checking it

- `https://mise.example.com/health/ready` answers 200 without signing in; nothing else does.
- `curl -i https://mise.example.com/v1/recipes` answers **401** (a bearer is required, never a redirect).
- Opening `https://mise.example.com/` sends you to Entra and back. A person with no role assigned lands on the
  "denied" page; a parent sees the plan.
- If every page fails after sign-in with an API 401, check `requestedAccessTokenVersion` is 2, `Auth:Audience` is the
  client ID and `Auth:Scopes:0` is set. To see why a token was refused (the reason, never the token, IDN-051), set
  `Logging__LogLevel__Microsoft.AspNetCore.Authentication=Information` and read `docker compose logs mise`.
