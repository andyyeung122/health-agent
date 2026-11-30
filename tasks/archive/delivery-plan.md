> Archived 2026-11-30: delivery is implemented (CI green on v0.1.1).

# Implementation Plan: delivery

Source spec: [spec/SPEC-delivery.md](../../spec/SPEC-delivery.md)
Task details: [delivery-todo.md](delivery-todo.md)
Previous plan: [foundation-plan.md](foundation-plan.md)

## Overview

Containerize the stack bottom-up along the same request path as foundation: database and
migrations → WebAPI → HealthPortal → Next.js. Each step adds one service to `compose.yaml`
and proves it works before the next one depends on it. CI comes last, once the stack it
smoke-tests exists locally. Every push to GitHub is confirmed with you first, because the repo is public.

## Dependency Graph

```
D0 tool manifest + .dockerignore
 └── D1 WebAPI Dockerfile (runtime + migration bundle)
      └── D2 compose: db + migrate + api   (retires health-pg)
           └── D3 HealthPortal Dockerfile + compose portal
                └── D4 web Dockerfile (standalone) + compose web
                     └── D5 CI workflow (dotnet, web, stack jobs)
                          └── D6 docs: fold changes into SPEC-foundation, mark delivery implemented
```

Strictly sequential: each compose service depends on the one before it, and CI's `stack`
job depends on the whole compose file.

## Architecture Decisions

- **Build context = repo root, Dockerfile next to each app.** The root `Directory.Build.props`
  and `global.json` must be inside the context. `.dockerignore` keeps the context small and secret-free.
- **Layer order for .NET:** copy the props files and `.csproj`/`.slnx` first → `dotnet restore` →
  copy source → `publish`. Code changes then reuse the cached restore layer.
- **One WebAPI Dockerfile, two final targets:** `runtime` (the API) and `migrator` (the EF
  bundle on a small runtime-deps base). Compose picks the target per service, so they share
  the build stage.
- **Compose service names are the hostnames** (`db`, `api`, `portal`), so config is
  `Host=db`, `http://api:8080`, `http://portal:8080`. Only `web:3000` and `db` (host 5433 → 5432) are published.
- **Startup order:** `db` healthcheck (`pg_isready`) → `migrate` (`service_completed_successfully`)
  → `api` → `portal` → `web` (healthcheck with `wget`, which busybox provides in alpine).
- **Verification of internal services** (not published to the host) uses a throwaway
  `curlimages/curl` container on the Compose network. It's for checking only and is never in `compose.yaml`.

## Task List

### Phase 1: Images and Compose
- [x] D0: Local tool manifest for dotnet-ef, and `.dockerignore`
- [x] D1: WebAPI Dockerfile (runtime + migration bundle targets)
- [x] D2: Compose `db` + `migrate` + `api`; retire `health-pg`
- [x] D3: HealthPortal Dockerfile + Compose `portal`
- [x] D4: Next.js standalone Dockerfile + Compose `web`

### Checkpoint A: Full stack runs in containers
- [x] Spec success criteria 1–6 pass locally
- [x] Review with you before anything is pushed to GitHub

### Phase 2: CI
- [x] D5: GitHub Actions workflow (`dotnet`, `web`, `stack` jobs)
- [x] D6: Fold the "Changes to foundation" into SPEC-foundation; mark delivery implemented

### Checkpoint B: Delivery complete
- [x] Spec success criteria 7–8 pass on GitHub
- [x] Review with you before the `cloud` spec

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| `docker compose up --wait` treats the one-shot `migrate` container exiting as a failure (behaviour has varied across Compose versions) | Resolved | Checked in D2 on Compose v5.7.1: `up --wait` exits 0 with `migrate` exited (0). |
| Next.js `next/font/google` downloads fonts at build time | Med: Docker build needs internet | Fine locally and on GitHub runners. Note it; switch to `next/font/local` only if a build environment is offline. |
| Testcontainers inside GitHub Actions | Low | `ubuntu-latest` ships Docker; Testcontainers detects it automatically. |
| Port 5432 held by another local Postgres | Happened | `db` publishes on host port 5433; user-secrets updated to match. |
| `postgres:18.7` tag doesn't exist or gets yanked | Low | Check with `docker pull` in D2; fall back to the exact tag Docker Hub lists. |
| Standalone output misses `public/` or `.next/static` | Low | Copy both explicitly, as the Next.js Dockerfile guide does; D4 checks the dashboard renders with styles. |
| Pushing to a public repo | High if secrets slip in | `.dockerignore` and `.gitignore` reviewed in D0; `git status` and diff checked before every push; every push confirmed with you. |

## Open Questions

None.
