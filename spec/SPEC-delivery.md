# Spec: delivery — V1

Status: IMPLEMENTED 2026-11-30 (all 8 success criteria verified; CI green on tag `v0.1.1`)
Module id: `delivery` (see [capability-map.md](capability-map.md)) · Depends on: `foundation` (implemented)

## Objective

Package the three apps as container images, run the whole stack locally with one command,
and add a GitHub Actions workflow that builds, tests and smoke-tests everything. The
workflow runs only when you push a `v*` tag or start it by hand.

Learning goals: writing Dockerfiles (multi-stage builds, non-root users, `.dockerignore`),
Docker Compose (service networking, named volumes, startup order), running EF Core
migrations outside the app, and a first CI pipeline.

User stories:
- As a developer, I run `docker compose up --build` on a clean machine, open
  `http://localhost:3000`, and see the dashboard. I don't need .NET, Node or Postgres installed.
- As a developer, I still run the apps from Visual Studio / `dotnet run` / `npm run dev`,
  using only the database from Compose (`docker compose up -d db`).
- As a developer, I push tag `v0.1.0` (or click **Run workflow**) and GitHub tells me whether
  everything builds, every test passes, and the containerized stack serves the dashboard.

```
docker compose
  ┌──────────┐   ┌──────────────┐   ┌─────────────────┐   ┌───────────┐
  │ web :3000│──►│ portal :8080 │──►│ api :8080       │──►│ db :5432  │
  │ (Next.js)│   │ (HealthPortal│   │ (WebAPI)        │   │ (postgres)│
  └──────────┘   └──────────────┘   └─────────────────┘   └───────────┘
   published                          ▲ starts after          ▲ named volume
   to host                            │ migrate finishes      │ health-db-data
                                  ┌───┴──────┐                 │
                                  │ migrate  │─────────────────┘
                                  │ (EF bundle, runs once and exits)
                                  └──────────┘
```

## Tech Stack (additions)

| Piece | Choice |
|---|---|
| .NET images | Build `mcr.microsoft.com/dotnet/sdk:10.0` → run `mcr.microsoft.com/dotnet/aspnet:10.0`, as the built-in non-root `app` user, on port 8080 (the .NET container default) |
| Web image | `node:26-alpine`, with Next.js `output: "standalone"` so the image ships only what `next start` needs |
| Database | `postgres:18.7` (exact version, not `18`), named volume `health-db-data` |
| Migrations | An EF Core **migration bundle** (`dotnet ef migrations bundle`): a self-contained executable, run by a one-shot `migrate` service. The same bundle runs against Azure in `cloud`. |
| dotnet-ef | Moves from a global tool to a **local tool manifest** (`.config/dotnet-tools.json`, pinned 10.0.15), so CI and Docker use the same version as you |
| CI | GitHub Actions, `.github/workflows/ci.yml`, on `ubuntu-latest` (Docker is preinstalled, so Testcontainers works) |

## Commands

```bash
# Whole stack in containers
docker compose up --build            # build images, migrate, start everything → http://localhost:3000
docker compose up --build --wait -d  # same, in the background; returns when everything is healthy
docker compose down                  # stop; keeps the database volume
docker compose down -v               # stop and delete the database and stored bill files (next `up` migrates an empty database)
docker compose logs -f api           # follow one service's logs

# Just the database, for running the apps from Visual Studio / dotnet run / npm run dev
docker compose up -d db

# Tools (once per clone)
dotnet tool restore                  # installs dotnet-ef from .config/dotnet-tools.json

# Build one image by hand (build context is always the repo root)
docker build -f ApplicationServer/WebAPI/Dockerfile -t health-agent/webapi .

# CI
git tag v0.1.0 && git push origin v0.1.0      # runs the workflow
# or GitHub → Actions → CI → Run workflow
```

## Project Structure (new files)

```
.dockerignore                         → keeps bin/, obj/, node_modules/, .next/, .git/, .env* out of builds
.config/dotnet-tools.json             → pins dotnet-ef 10.0.16
compose.yaml                          → db, migrate, api, portal, web (+ mail, email: identity)
ApplicationServer/WebAPI/Dockerfile   → stages: build → bundle (migration bundle) → runtime
WebServer/HealthPortal/Dockerfile     → stages: build → runtime
ApplicationServer/EmailAPI/Dockerfile → stages: build → runtime (added by identity)
                                        (all three .NET images also copy Tools/LoggingService/: logging)
scripts/stack-smoke.sh, stack-alert.sh → the stack job's checks (identity, logging)
web/Dockerfile                        → stages: deps → build → runtime (standalone)
.github/workflows/ci.yml              → jobs: dotnet, web, stack (compose smoke test)
```

The build context for each image is the **repo root**, because the root `Directory.Build.props`
and `global.json` apply to every .NET build.

## Configuration in Compose

| Service | Setting | Value |
|---|---|---|
| db | `POSTGRES_PASSWORD` | `${POSTGRES_PASSWORD:-postgres}`: local-only default, never used in Azure |
| migrate, api | `ConnectionStrings__Default` | `Host=db;Port=5432;Database=health_agent;Username=postgres;Password=...` |
| portal | `Api__BaseUrl` | `http://api:8080` |
| web | `BFF_URL` | `http://portal:8080` |
| api, portal | `ASPNETCORE_ENVIRONMENT` | `Production` (containers behave like the real thing; dev settings files are not used) |
| api | `Jwt__SigningKey`, `EmailApi__BaseUrl` | `${JWT_SIGNING_KEY:-<local-only default>}`, `http://email:8080` (identity) |
| portal | `DataProtection__KeysPath` | `/keys`, on the `portal-keys` named volume, so a restart doesn't sign everyone out (identity) |
| email | `Smtp__Host`, `Smtp__Port`, `Smtp__UseTls` | `mail`, `1025`, `false` (Mailpit; identity) |
| api, portal, email | `Alerts__EmailApiBaseUrl` | `http://email:8080` (logging) |
| email | `Alerts__To__0` | `alerts@health-agent.local`; EmailAPI won't start without a recipient (logging) |
| api | `BillFiles__ConnectionString` | Azurite's well-known development account, `BlobEndpoint=http://storage:10000/devstoreaccount1` (a public constant, not a secret; bills) |
| api | `Bills__DemoControls` | `true`: the owner moves their own bill's status. Never on in a real environment (bills) |

Ports published to your machine: **only `3000` (web), `5433` (db, mapped to its internal 5432), `8025` (Mailpit's inbox, added by identity)
and `10000` (storage, on 127.0.0.1 only, for the native dev loop; added by bills)**. The api, portal and email services are
reachable only inside the Compose network, which mirrors the rule that the browser never calls
them. (`docker compose exec` still gets you in for debugging.)

## CI Workflow

```yaml
on:
  push:
    tags: ['v*']
  workflow_dispatch:
```

| Job | Steps |
|---|---|
| `dotnet` | setup .NET 10 → `dotnet tool restore` → build and test all four solutions (Testcontainers uses the runner's Docker) |
| `web` | setup Node 26 → `npm ci` → lint → test → build |
| `stack` | needs `dotnet` and `web` → `docker compose up --build --wait` → `/sign-in` serves and `/` redirects to it → `scripts/stack-smoke.sh` in a curl container on the Compose network (register → MFA code from Mailpit → verify → `/bills` contains "Northgate Imaging" → welcome email listed; updated by identity) → stop `db`, then `scripts/stack-alert.sh` (a `500`, and WebAPI's alert in Mailpit; logging) → `docker compose down -v` |

No images are pushed anywhere yet. Pushing versioned images to Azure Container Registry
belongs to `cloud`.

## Code Style

```dockerfile
# Multi-stage: the SDK (~900 MB) builds; only the runtime (~220 MB) ships.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY ApplicationServer/WebAPI/ ApplicationServer/WebAPI/
RUN dotnet publish ApplicationServer/WebAPI/WebAPI/WebAPI.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "WebAPI.dll"]
```

- Copy project files and restore before copying the source, so Docker can reuse the
  restore layer when only code changes. Copying the whole folder as shown above is the
  simple starting point; layer ordering is part of the work.
- One `Dockerfile` per app, next to its solution. Comment the *why* of each non-obvious line,
  since these files are for learning.
- YAML: 2-space indentation, job and step `name:` on everything, pin actions to a major version (`actions/checkout@v5`).

## Testing Strategy

This module adds no application logic, so it adds no unit tests. Its checks are:

| What | How |
|---|---|
| Existing 18 tests still pass | CI `dotnet` and `web` jobs |
| The images build and the stack works end to end | CI `stack` job: compose up `--wait`, then curl the dashboard for a seeded provider name. Since identity and bills: `scripts/stack-smoke.sh` registers, signs in with the emailed code, then uploads, lists and downloads a bill |
| Migrations run outside the app | The `stack` job starts from an empty volume, so the dashboard only shows bills if the bundle ran |
| Containers don't run as root | Manual: `docker compose exec api whoami` → `app` |

## Boundaries

- **Always:** pin image versions (no `latest`); run app containers as non-root; keep build
  context at the repo root with a `.dockerignore`; keep the workflow's triggers to tags + manual.
  Read every new migration's SQL before merging (`dotnet ef migrations script <previous> <new>`);
  tests on an empty database can't catch a rename scaffolded as drop + add, or a data transform.
- **Ask first:** pushing images to any registry; adding repository secrets; changing the
  workflow triggers; publishing ports other than 3000, 5433 and 8025 (Mailpit, identity).
- **Never:** bake secrets or `.env*` files into an image; use the Compose dev password anywhere
  but local; let CI deploy (that's `cloud`); auto-migrate the database from the app on startup.

## Success Criteria

1. `docker compose up --build --wait` on a machine with an empty volume brings up all 5
   services; `migrate` exits with code 0; `http://localhost:3000` shows the 4 seeded bills.
2. `docker compose down` then `up` keeps a database change (named volume). `down -v` resets it.
3. `docker compose exec api whoami` and `docker compose exec portal whoami` print `app`.
4. `docker compose ps` shows only ports 3000 and 5433 published to the host.
5. `.env.local`, `node_modules`, `bin` and `obj` are not in any image (checked by listing the image's files).
6. With only `docker compose up -d db` running, the foundation dev loop still works:
   `dotnet run`/F5 for both .NET apps + `npm run dev`, dashboard at :3000.
7. Pushing tag `v0.1.0` runs the workflow and all 3 jobs pass. **Run workflow** in the
   GitHub UI also runs it. An ordinary push to `main` does not.
8. A deliberately failing test makes the workflow fail (checked once on a throwaway branch,
   then reverted).

## Changes to foundation

- `dotnet tool install --global dotnet-ef` → `dotnet tool restore` (local manifest).
- `docker run --name health-pg ...` → `docker compose up -d db`, and user-secrets `Port=5432` → `Port=5433`. The old `health-pg`
  container is removed, to avoid two local databases for one app. Its data is only the seed rows, which the
  migration recreates.
- `web/next.config.ts` gains `output: "standalone"`.

Applied to `SPEC-foundation.md` on 2026-11-30.

## Out of Scope (Deferred)

- Pushing images (GHCR or ACR), image tags per version → `cloud`.
- Deploying anything → `cloud`.
- Azure DevOps Pipelines version of the workflow → later, for practice.
- Chiseled / distroless .NET images (smaller, no shell): harder to debug while learning.
- Pinning images by digest, image vulnerability scanning (Docker Scout / Trivy), Dependabot.
- Hot reload inside containers (`docker compose watch`): the native dev loop is faster for now.
- HTTPS inside Compose: TLS is terminated by Azure in `cloud`.

## Decisions

1. Migrations ship as an EF Core migration bundle, run by a one-shot `migrate` service; `cloud`
   reuses the same bundle as a deploy step. Migrations are tested by the integration tests
   (`PostgresFixture` applies them to a fresh Postgres) and by the `stack` job.

2. The `health-pg` container is removed once Compose's `db` exists; `db` is published on host port **5433**, because 5432 is used by another local project's Postgres; local user-secrets use `Port=5433`.
3. The GitHub repo (`origin`) is **public**: Actions minutes are free, and everything committed
   is world-readable. Only fictional data and the local-only Compose password may be committed.
   Only people with write access can push tags or click **Run workflow**.

## Open Questions

None.
