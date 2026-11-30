> Archived 2026-11-30: delivery is implemented (CI green on v0.1.1).

# Tasks: delivery

Source: [spec/SPEC-delivery.md](../../spec/SPEC-delivery.md) · Plan: [delivery-plan.md](delivery-plan.md)

Done means: acceptance criteria met, the task's verification passes, the existing tests still
pass (`dotnet test` for both solutions, `npm test --prefix web`), and the work is committed.
Nothing is pushed to GitHub without asking first.

---

## Phase 1: Images and Compose

### - [x] D0: Local tool manifest for dotnet-ef, and `.dockerignore`

**Description:** Pin `dotnet-ef` 10.0.15 in a repo-local tool manifest, so CI and Docker use the
same version as you, and remove the global install. Add a root `.dockerignore`.

**Acceptance criteria:**
- [x] `.config/dotnet-tools.json` pins `dotnet-ef` 10.0.15. `dotnet tool restore` then `dotnet ef --version` works from the repo root, and the global tool is uninstalled.
- [x] `.dockerignore` excludes `**/bin`, `**/obj`, `**/node_modules`, `**/.next`, `.git`, `**/.env*` (except `.env.example`), `.playwright-mcp`, `**/TestResults`.

**Verification:**
- [x] `dotnet ef migrations list --project ApplicationServer/WebAPI/WebAPI` shows `InitialCreate`

**Dependencies:** None
**Files:** `.config/dotnet-tools.json`, `.dockerignore`
**Scope:** XS

---

### - [x] D1: WebAPI Dockerfile (runtime + migration bundle)

**Description:** Multi-stage `ApplicationServer/WebAPI/Dockerfile`. A `build` stage restores
(cached layer) and publishes. A `runtime` target runs the API as the non-root `app` user on
port 8080. A `migrator` target contains only the EF migration bundle (`efbundle`), built with
`dotnet ef migrations bundle --self-contained`.

**Acceptance criteria:**
- [x] `docker build -f ApplicationServer/WebAPI/Dockerfile --target runtime .` and `--target migrator .` both succeed from the repo root.
- [x] The runtime image runs as `app`, and its file listing contains no `.env*`, `bin/`/`obj/` source folders or test projects.
- [x] Changing only a `.cs` file and rebuilding reuses the cached `dotnet restore` layer.

**Verification:**
- [x] `docker run --rm --entrypoint whoami <runtime image>` → `app`
- [x] Rebuild output after touching `Program.cs` shows `CACHED` for the restore step

**Dependencies:** D0
**Files:** `ApplicationServer/WebAPI/Dockerfile`
**Scope:** S

---

### - [x] D2: Compose `db` + `migrate` + `api`; retire `health-pg`

**Description:** Create `compose.yaml` with `db` (`postgres:18.7`, named volume
`health-db-data`, `pg_isready` healthcheck, published on host port 5433), `migrate` (the `migrator`
target, runs once after `db` is healthy), and `api` (the `runtime` target, starts after
`migrate` completes, not published). Remove the old `health-pg` container first.

**Acceptance criteria:**
- [x] From an empty volume, `docker compose up -d --build api` runs `migrate`, which exits 0, and the `bills` table has 4 rows.
- [x] `api` serves `GET /bills` on the Compose network (checked with a throwaway curl container); port 5200/8080 is not published to the host.
- [x] `docker compose down` + `up` keeps a changed row; `down -v` resets to the seed.

**Verification:**
- [x] `docker compose ps -a` shows `migrate` "Exited (0)"
- [x] `docker run --rm --network health-agent_default curlimages/curl -s http://api:8080/bills`
- [x] Foundation dev loop with Compose's db: `dotnet run --project ApplicationServer/WebAPI/WebAPI` (user-secrets point at localhost:5433) → `curl localhost:5200/bills`
- [x] Note whether `docker compose up --wait` tolerates the exited `migrate` container (plan risk #1)

**Dependencies:** D1
**Files:** `compose.yaml`
**Scope:** S

---

### - [x] D3: HealthPortal Dockerfile + Compose `portal`

**Description:** Multi-stage `WebServer/HealthPortal/Dockerfile` (same pattern as WebAPI, no
bundle). Add a `portal` service with `Api__BaseUrl=http://api:8080`, `Production` environment,
not published.

**Acceptance criteria:**
- [x] `portal` returns the same JSON for `/api/bills` as `api` returns for `/bills` (on the Compose network).
- [x] With `api` stopped, `portal` returns 502.
- [x] Runs as `app`.

**Verification:**
- [x] Throwaway curl container: `http://portal:8080/api/bills` vs `http://api:8080/bills`
- [x] `docker compose stop api` → curl portal → 502; `docker compose start api`

**Dependencies:** D2
**Files:** `WebServer/HealthPortal/Dockerfile`, `compose.yaml`
**Scope:** S

---

### - [x] D4: Next.js standalone Dockerfile + Compose `web`

**Description:** Set `output: "standalone"` in `web/next.config.ts`. Write a multi-stage
`web/Dockerfile` (`node:26-alpine`: deps → build → runtime with `.next/standalone`,
`.next/static` and `public/`), running as the image's non-root `node` user. Add a `web` service
(`BFF_URL=http://portal:8080`, published on 3000, healthcheck `wget -qO- localhost:3000/about`).

**Acceptance criteria:**
- [x] `docker compose up --build --wait` from an empty volume → `http://localhost:3000` shows the 4 bills, styled; `/about` works.
- [x] Only ports 3000 and 5433 are published (`docker compose ps`).
- [x] `npm run dev --prefix web` and `npm run build --prefix web` still work outside Docker.

**Verification:**
- [x] Spec success criteria 1–5 walked through
- [x] Browser screenshot of the containerized dashboard

**Dependencies:** D3
**Files:** `web/next.config.ts`, `web/Dockerfile`, `compose.yaml`
**Scope:** S

---

## Checkpoint A: Full stack runs in containers
- [x] Spec success criteria 1–6 pass locally
- [x] All existing tests still green
- [x] Commit (local only), then review with you before anything is pushed

---

## Phase 2: CI

### - [x] D5: GitHub Actions workflow

**Description:** `.github/workflows/ci.yml`, triggered by `push: tags: ['v*']` and
`workflow_dispatch`. Jobs: `dotnet` (setup .NET 10, `dotnet tool restore`, test both
solutions), `web` (setup Node 26, `npm ci`, lint, test, build), `stack` (needs both:
`docker compose up --build --wait`, curl `localhost:3000` for "Northgate Imaging", always
`docker compose down -v`).

**Acceptance criteria:**
- [x] A push to `main` does not start the workflow. **Run workflow** does, and so does pushing tag `v0.1.0`. All 3 jobs pass.
- [x] A deliberately failing test on a throwaway branch (workflow run by hand on that branch) makes the workflow fail. The branch is then deleted.

**Verification:**
- [x] GitHub → Actions run history shows the three runs above
- [x] (Each push and tag confirmed with you first)

**Dependencies:** D4 (and Checkpoint A review)
**Files:** `.github/workflows/ci.yml`
**Scope:** S

---

### - [x] D6: Fold changes into SPEC-foundation; mark delivery implemented

**Description:** Apply the spec's "Changes to foundation" section to `SPEC-foundation.md`:
`dotnet tool restore`, `docker compose up -d db`, standalone output. Mark `SPEC-delivery.md`
implemented.

**Acceptance criteria:**
- [x] SPEC-foundation's Commands section has no `health-pg` and no global-tool install.
- [x] SPEC-delivery status reads implemented.

**Verification:**
- [x] `git grep -n "health-pg\|tool install --global" spec/` returns only historical mentions

**Dependencies:** D5
**Files:** `spec/SPEC-foundation.md`, `spec/SPEC-delivery.md`
**Scope:** XS

---

## Checkpoint B: Delivery complete
- [x] Spec success criteria 7–8 pass on GitHub
- [x] Review with you before the `cloud` spec
