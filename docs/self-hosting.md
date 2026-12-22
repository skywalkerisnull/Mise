# Self-hosting Mise

Mise runs as one container (API, web pages and MCP server in a single ASP.NET Core host) beside PostgreSQL 17. The kit in
[`deploy/selfhost/`](../deploy/selfhost) runs both with Docker Compose, plus Caddy for HTTPS if you want it.

(`deploy/docker-compose.yml` one level up is the original family's own install, with a mock sign-in; use `selfhost/`.)

## What you need

- A machine with **Docker** and the Compose plugin: a small x86 server, a NAS, or an **arm64** board such as a
  Raspberry Pi 5 (4 GB or more). The image `ghcr.io/skywalkerisnull/mise` is multi-arch; Docker pulls the right one.
- A **domain name** pointing at it, with ports 80 and 443 reaching it if Caddy is to get a Let's Encrypt certificate.
  Mise is meant to be reachable from phones away from home, so it is internet-facing: sign-in is the perimeter.
- A **Microsoft Entra ID tenant** (the free tier is enough) to sign the household in. Follow
  [entra-id.md](entra-id.md) first; any other OIDC provider works the same way.

## Quick start

```bash
mkdir mise && cd mise
curl -fsSLO https://raw.githubusercontent.com/skywalkerisnull/Mise/main/deploy/selfhost/docker-compose.yml
curl -fsSLO https://raw.githubusercontent.com/skywalkerisnull/Mise/main/deploy/selfhost/Caddyfile
curl -fsSL  https://raw.githubusercontent.com/skywalkerisnull/Mise/main/deploy/selfhost/.env.example -o .env
chmod 600 .env
$EDITOR .env        # every setting is explained in the file
docker compose --profile caddy up -d
docker compose ps   # mise and postgres should become "healthy"
```

Open `https://<MISE_HOST>/` and sign in. The first parent to sign in starts the household: add people under
**More → People**, then recipes and the week's plan.

Already have a reverse proxy (Traefik, nginx, another Caddy)? Leave out `--profile caddy`: Mise listens on
`127.0.0.1:8080` (`MISE_BIND`, `MISE_PORT`). Point your proxy at it, make sure it sends `X-Forwarded-Proto` and
`X-Forwarded-Host`, and set `MISE_KNOWN_PROXY` to the address Mise sees it connect from (for a proxy on the same machine,
the compose network's gateway `172.30.0.1`). Without that, Mise thinks it is served over plain http and Entra refuses the
sign-in's redirect address.

## Settings

All of them are in [`.env.example`](../deploy/selfhost/.env.example), with what each one is for. The ones you must set:

| Variable | What |
| --- | --- |
| `MISE_PUBLIC_URL`, `MISE_HOST` | Your address (`https://mise.example.com`) and its host name |
| `POSTGRES_PASSWORD` | The database password (`openssl rand -base64 32`) |
| `MISE_AUTH_AUTHORITY`, `MISE_AUTH_CLIENT_ID`, `MISE_AUTH_API_SCOPE` | From your Entra app registration |
| `MISE_AUTH_CLIENT_CERTIFICATE` or `MISE_AUTH_CLIENT_SECRET` | The app's credential |

They become Mise's ASP.NET Core settings (`Auth__Authority`, `ConnectionStrings__mise`, …) in `docker-compose.yml`.
To set anything else, add it to the `mise` service's `environment:`.

For a certificate credential, put the `.pfx` in `./certs/` beside the compose file, make it readable by the container's
user (`sudo chown 1654 certs/mise.pfx && chmod 400 certs/mise.pfx`) and set
`MISE_AUTH_CLIENT_CERTIFICATE=/etc/mise/certs/mise.pfx`.

## Upgrades

```bash
docker compose pull && docker compose up -d
```

Database migrations run as Mise starts and only ever go forward, so there is nothing to run by hand, but there is no
going back to an older image against an upgraded database either: **back up first**. To control when upgrades happen,
pin `MISE_IMAGE` to a release (`ghcr.io/skywalkerisnull/mise:1.4.0`) or a build (`…:sha-abc1234`) instead of `latest`.

Open pages and installed phone apps reload themselves onto the new version.

## Backups

Everything that matters is in PostgreSQL. A nightly dump is enough:

```bash
docker compose exec -T postgres pg_dump -U mise -d mise -Fc > "mise-$(date +%F).dump"
```

Restore into an empty database (stop Mise first):

```bash
docker compose stop mise
docker compose exec -T postgres pg_restore -U mise -d mise --clean --if-exists < mise-2026-12-01.dump
docker compose start mise
```

Also keep the `mise-keys` volume (data-protection keys; losing it signs everyone out once) and, if you use one, the
certificate in `./certs`.

## Notifications

Mise sends phone notifications (Web Push) without any third-party account. Its VAPID key pair is made on first use and
stored in the database, so there is no key to generate or deploy, and the database backup keeps it; losing it means
every phone has to turn notifications on again. `Push__Subject` is set to `MISE_PUBLIC_URL`: it is who push services
contact about the site, so use the site's address, not a person's email. Phones need HTTPS and, on iPhone, Mise added
to the home screen.

## AI assistants (MCP)

`https://<MISE_HOST>/mcp` is Mise's MCP server: an assistant you connect can read and plan the week as the person who
signed it in, with that person's role. It needs its own Entra registration; see [entra-id.md § 8](entra-id.md#8-ai-assistants-mcp).

## Health and troubleshooting

- `GET /health/ready` (200 when the database answers) and `GET /health/live` are the only anonymous addresses; the
  container's healthcheck uses the first. They say nothing about the internals.
- `docker compose logs -f mise` shows what Mise is doing. Compose stopping with "set MISE_AUTH_AUTHORITY in .env" (or
  another required setting) means `.env` is missing that value or wasn't found: run compose from the folder it is in.
- Signed in but every page fails: see the checks at the end of [entra-id.md](entra-id.md#checking-it).
- `OTEL_EXPORTER_OTLP_ENDPOINT` sends traces, metrics and logs to an OpenTelemetry collector if you run one.
