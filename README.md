# Mise

[![image](https://github.com/skywalkerisnull/Mise/actions/workflows/image.yml/badge.svg)](https://github.com/skywalkerisnull/Mise/actions/workflows/image.yml)

Mise runs a family's kitchen. It keeps the household's **recipes**, plans the week's **meals** (with votes for the
kids and leftovers that plan themselves), turns the plan into a **shopping list**, and helps everyone **cook together**:
a start sheet times a roast and its sides back from when you want to eat, and cook mode shares steps, ingredients and
timers live across everyone's phones. It works **offline** as an installed app, sends **phone notifications** when it
is time to start, and has an **MCP server** so an AI assistant can plan the week too. It is self-hosted: one container
and PostgreSQL, on an x86 server or a Raspberry Pi.

<table>
  <tr>
    <td width="33%"><img src="docs/screenshots/phone-plan-light.png" alt="Tonight's roast dinner on the phone, light"></td>
    <td width="33%"><img src="docs/screenshots/phone-plan-dark.png" alt="The same screen in dark mode"></td>
    <td width="33%"><img src="docs/screenshots/phone-day-light.png" alt="Sunday's day sheet: who's home and each meal"></td>
  </tr>
  <tr>
    <td align="center">The week (light)</td>
    <td align="center">The week (dark)</td>
    <td align="center">A day: who's home, serve times</td>
  </tr>
  <tr>
    <td width="33%"><img src="docs/screenshots/phone-start-cooking-dark.png" alt="The start sheet's timeline for a 2.9 kg rib eye roast and five dishes, ready at 6 pm"></td>
    <td width="33%"><img src="docs/screenshots/phone-cook-mode-dark.png" alt="Cook mode mid-cook, with a running timer and the next oven change"></td>
    <td width="33%"><img src="docs/screenshots/phone-shopping-light.png" alt="The week's shopping list"></td>
  </tr>
  <tr>
    <td align="center">Start cooking: six dishes ready at 6 pm</td>
    <td align="center">Cook mode, shared live, with timers</td>
    <td align="center">The shopping list</td>
  </tr>
  <tr>
    <td width="33%"><img src="docs/screenshots/phone-pantry-dark.png" alt="The pantry: pantry, fridge, freezer and garden"></td>
    <td width="33%"><img src="docs/screenshots/phone-notifications-light.png" alt="Notification settings"></td>
    <td width="33%"><img src="docs/screenshots/phone-more-light.png" alt="More: the other pages and the theme switch"></td>
  </tr>
  <tr>
    <td align="center">What we have at home</td>
    <td align="center">Phone notifications</td>
    <td align="center">More, with light/dark/auto</td>
  </tr>
</table>

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/desktop-plan-light.png" alt="The week's board: recipes, leftovers, freezer meals, a vote and a takeaway night"></td>
    <td width="50%"><img src="docs/screenshots/desktop-plan-dark.png" alt="The same board in dark mode"></td>
  </tr>
  <tr>
    <td align="center">The week's board (light)</td>
    <td align="center">The week's board (dark)</td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/desktop-recipe-light.png" alt="The Roast vegetables recipe, with its pick-some Vegetables group"></td>
    <td width="50%"><img src="docs/screenshots/desktop-freezer-dark.png" alt="The freezer: batches, their age, and what one still needs"></td>
  </tr>
  <tr>
    <td align="center">A recipe with a pick-some group</td>
    <td align="center">The freezer (dark)</td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/desktop-what-can-we-make-light.png" alt="What can we make from what's in the pantry and garden"></td>
    <td></td>
  </tr>
  <tr>
    <td align="center">What can we make?</td>
    <td></td>
  </tr>
</table>

## Run it

**Self-host** (Docker Compose, PostgreSQL, optional Caddy for HTTPS): [docs/self-hosting.md](docs/self-hosting.md).
People sign in with Microsoft Entra ID (or any OIDC provider): [docs/entra-id.md](docs/entra-id.md). The image,
`ghcr.io/skywalkerisnull/mise`, is built for both `linux/amd64` and `linux/arm64`.

**Develop** (needs the .NET 11 SDK and Docker):

```bash
dotnet build Mise.slnx                    # warnings are errors
dotnet run --project src/Mise.AppHost     # Postgres + a mock sign-in + Mise, via Aspire
dotnet run --project ui/Mise.Stories      # the component catalogue on :5610
scripts/test.sh unit|integration|e2e|all  # the test tiers
```

The mock sign-in accepts any user name; names starting `child-` or `kid-` sign in as a child, anything else as a parent.

## How it's built

- **API first.** `proto/mise/**` defines every service; ASP.NET Core serves them as gRPC and, through JSON transcoding,
  as REST under `/v1`. Everything else, the web pages and the MCP server included, is a client of those routes.
- **Server-rendered pages with htmx.** Blazor static SSR, no WebAssembly and no SignalR circuit; every action also
  works as a plain form post. A service worker keeps the week's plan, shopping list and cooking working offline.
- **PostgreSQL with EF Core**; migrations are code and apply at start-up.
- **One host, one image**: API, pages, notifications and MCP in a single container.
- **Sign-in is OIDC only** (authorization code + PKCE); `parent` and `child` roles come from the token's claims.

The decisions behind these are in [docs/adr](docs/adr), and [CLAUDE.md](CLAUDE.md) is the detailed map of the code.

## Screenshots

The pictures above come from the end-to-end test app (its own throwaway database, a made-up household) with recipes
loaded from a recipes export. To regenerate them (needs Docker, like the e2e tier):

```bash
MISE_README_SHOTS=$PWD/docs/screenshots MISE_README_DATA=/path/to/export \
  dotnet test tests/Mise.EndToEndTests --filter FullyQualifiedName~ReadmeScreenshotTests
```

## Licence

[MIT](LICENSE)
