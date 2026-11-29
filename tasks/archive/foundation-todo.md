> Archived 2026-11-29: foundation is implemented. All criteria were verified during the build.

# Tasks: foundation

Source: [spec/SPEC-foundation.md](../../spec/SPEC-foundation.md) · Plan: [foundation-plan.md](foundation-plan.md)

Done means: acceptance criteria met, the task's tests pass, the affected solution builds clean
(`dotnet build ApplicationServer/WebAPI/WebAPI.slnx` or the BFF's), and the work is committed.

---

## Phase 1: ApplicationServer (Web API)

### - [x] T0: Repo scaffolding (Docker prerequisite still open; needed before T2)

**Description:** Create the empty solution and repo-wide settings, so every later project
inherits the same build rules and git handles line endings and ignores consistently.

**Acceptance criteria:**
- [x] Root `Directory.Build.props` sets `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`. (Amended: the root `HealthAgent.slnx` was replaced by one solution per app, and `net10.0` moved to each app's own `Directory.Build.props`.)
- [x] `.gitignore` covers .NET (`bin/`, `obj/`), Node (`node_modules/`, `.next/`) and secrets (`.env*.local`). `.gitattributes` normalizes line endings (`* text=auto`).
- [x] Prerequisites confirmed: `dotnet --version` is 10.x, `node --version` is 26.x, `docker info` succeeds.

**Verification:**
- [x] `dotnet build` of the (then empty) solution succeeds
- [x] `git status` shows no `bin/` or `obj/` noise

**Dependencies:** None
**Files:** `Directory.Build.props`, `global.json`, `.gitignore`, `.gitattributes`
**Scope:** S

---

### - [x] T1: ApplicationServer project with `/health`

**Description:** Create the Web API project with controllers enabled and a health endpoint,
plus the integration test project using `WebApplicationFactory`.

**Acceptance criteria:**
- [x] `ApplicationServer/WebAPI/WebAPI/` web project (controllers) runs on `http://localhost:5200`; `GET /health` returns `200 Healthy`.
- [x] `ApplicationServer/WebAPI/WebAPI.IntegrationTests/` (xUnit v3, `Microsoft.AspNetCore.Mvc.Testing`) has a passing health test.
- [x] Both projects are in the solution. `Program` is reachable by the test project (.NET 10 generates `public partial class Program`; no manual declaration).

**Verification:**
- [x] `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx` passes 1 test
- [x] `dotnet run --project ApplicationServer/WebAPI/WebAPI`, then `curl http://localhost:5200/health` → `Healthy`

**Dependencies:** T0
**Files:** `ApplicationServer/WebAPI/WebAPI/WebAPI.csproj`, `ApplicationServer/WebAPI/WebAPI/Program.cs`, `ApplicationServer/WebAPI/WebAPI/Properties/launchSettings.json`, `ApplicationServer/WebAPI/WebAPI.IntegrationTests/WebAPI.IntegrationTests.csproj`, `ApplicationServer/WebAPI/WebAPI.IntegrationTests/HealthTests.cs`
**Scope:** M

---

### - [x] T2: `bills` table, seed data and constraints

**Description:** Add EF Core with Npgsql and snake_case naming, the `Bill` entity and the
`BillStatus` enum (stored as lowercase text), CHECK constraints, and 4 fictional seeded
bills (one per status) in the initial migration. Add a shared Testcontainers Postgres
fixture that applies migrations. **Highest-risk task: needs Docker.**

**Acceptance criteria:**
- [x] `dotnet ef database update` creates `bills` with the columns and types from the spec (`numeric(10,2)`, `date`, `timestamptz`, `text`), plus 4 seeded rows.
- [x] An integration test proves Postgres rejects `saved_amount > billed_amount`, a negative `billed_amount`, and an unknown `status`.
- [x] No connection string in source. Local dev reads `ConnectionStrings:Default` from user-secrets.

**Verification:**
- [x] `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx` passes (Docker running)
- [x] `docker exec -it health-pg psql -U postgres -d health_agent -c "\d bills"` matches the spec
- [x] Read the generated migration: precision and CHECK constraints present

**Dependencies:** T1
**Files:** `ApplicationServer/WebAPI/WebAPI/Models/Bill.cs`, `ApplicationServer/WebAPI/WebAPI/Data/AppDbContext.cs`, `ApplicationServer/WebAPI/WebAPI/Program.cs`, `ApplicationServer/WebAPI/WebAPI/Data/Migrations/*` (generated), `ApplicationServer/WebAPI/WebAPI.IntegrationTests/PostgresFixture.cs`, `ApplicationServer/WebAPI/WebAPI.IntegrationTests/BillConstraintTests.cs`
**Scope:** M (migration files are generated, not hand-written)

---

### - [x] T3: `GET /bills` endpoint

**Description:** A controller returning `BillDto` records, newest `serviceDate` first, with
lowercase string enum JSON. Integration-tested against the Testcontainers database.

**Acceptance criteria:**
- [x] `GET /bills` returns the 4 seeded bills ordered by `serviceDate` descending, matching the JSON shape in the spec.
- [x] `savedAmount` is `null` where no savings exist. `status` is a lowercase string.
- [x] The controller returns DTOs, never EF entities.

**Verification:**
- [x] `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx` passes
- [x] `curl http://localhost:5200/bills` shows 4 bills

**Dependencies:** T2
**Files:** `ApplicationServer/WebAPI/WebAPI/Controllers/BillsController.cs`, `ApplicationServer/WebAPI/WebAPI/Program.cs` (JSON options), `ApplicationServer/WebAPI/WebAPI.IntegrationTests/BillsEndpointTests.cs`
**Scope:** S

---

## Checkpoint A: API works on its own
- [x] `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx` all green (Checkpoint A covers WebAPI only)
- [x] `curl :5200/bills` and `curl :5200/health` behave as the spec says
- [x] Commit

---

## Phase 2: WebServer (BFF)

### - [x] T4: WebServer project with `/health` and `ApiClient`

**Description:** Create the BFF web project (controllers) on port 5100, with `IApiClient`
and a typed `HttpClient` implementation whose base address comes from `Api:BaseUrl`. The
BFF has its own `BillDto` record.

**Acceptance criteria:**
- [x] `GET http://localhost:5100/health` returns `200 Healthy`.
- [x] `IApiClient.GetBillsAsync(CancellationToken)` is registered in DI with `AddHttpClient<IApiClient, ApiClient>`. The base URL is read from config and is not hard-coded.
- [x] No EF Core or Npgsql reference in this project.

**Verification:**
- [x] `dotnet build WebServer/HealthPortal/HealthPortal.slnx` clean
- [x] `curl http://localhost:5100/health` → `Healthy`

**Dependencies:** T0 (the contract comes from the spec; the running API isn't needed yet)
**Files** (same shape as `ApplicationServer/WebAPI/`): `WebServer/HealthPortal/HealthPortal.slnx`, `WebServer/HealthPortal/Directory.Build.props`, `WebServer/HealthPortal/HealthPortal/HealthPortal.csproj`, `.../Program.cs`, `.../Properties/launchSettings.json`, `.../appsettings.Development.json`, `.../ApiClient.cs`
**Scope:** M

---

### - [x] T5: `GET /api/bills` with 502 handling

**Description:** `BillsController` in WebServer calls `IApiClient` and returns the bills. When
the API is unreachable (`HttpRequestException`) it returns `502` ProblemDetails and logs a
warning. Unit-tested with Moq.

**Acceptance criteria:**
- [x] Unit test (Moq): the controller returns exactly what the mocked `IApiClient` returns.
- [x] Unit test (Moq): a mocked `HttpRequestException` gives a 502 `ProblemDetails`, with no exception details in the body.
- [x] With both services running, `/api/bills` JSON is the same as `/bills` JSON.

**Verification:**
- [x] `dotnet test --solution WebServer/HealthPortal/HealthPortal.slnx` passes
- [x] `curl :5100/api/bills`; then stop ApplicationServer and curl again → 502

**Dependencies:** T4 (and T3 for the manual check)
**Files:** `WebServer/HealthPortal/HealthPortal/Controllers/BillsController.cs`, `WebServer/HealthPortal/HealthPortal.UnitTests/HealthPortal.UnitTests.csproj`, `WebServer/HealthPortal/HealthPortal.UnitTests/BillsControllerTests.cs`
**Scope:** S

---

## Checkpoint B: BFF works
- [x] All .NET tests green
- [x] Spec success criteria 6 (502 part) and 7 pass
- [x] Commit

---

## Phase 3: Next.js

### - [x] T6: Next.js app and the static `/about` page

**Description:** Scaffold `web/` with create-next-app (TypeScript, Tailwind, ESLint, App
Router, npm). Add a simple nav in the layout (Dashboard, About) and the static `/about`
page with the 4 "How it works" steps, written in our own words.

**Acceptance criteria:**
- [x] `npm run dev --prefix web` serves `/about` with the 4 steps.
- [x] The `npm run build --prefix web` output lists `/about` as static.
- [x] The nav links to `/` and `/about`. `/` can be a placeholder until T8.

**Verification:**
- [x] `npm run lint --prefix web` and `npm run build --prefix web` pass
- [x] Manual: open `http://localhost:3000/about`

**Dependencies:** T0
**Files:** `web/*` (generated), `web/app/layout.tsx`, `web/app/about/page.tsx`
**Scope:** S (generated files excluded)

---

### - [x] T7: `BillTable` component and Vitest

**Description:** Set up Vitest + React Testing Library + jsdom, the way the current Next.js
testing guide describes. Build `BillTable`: one row per bill, USD money formatting, `—` for
null savings, and a 4-step progress indicator derived from `status`. It has an accessible
label, and it does not rely on colour alone.

**Acceptance criteria:**
- [x] `npm test --prefix web` runs Vitest. Tests cover money formatting, `—` for null, and the progress step for each of the 4 statuses.
- [x] `BillTable` is a plain component that takes `bills` as props, with no data fetching.
- [x] A shared `Bill` TypeScript type matches the spec JSON.

**Verification:**
- [x] `npm test --prefix web` passes
- [x] `npm run lint --prefix web` passes

**Dependencies:** T6
**Files:** `web/vitest.config.mts`, `web/package.json`, `web/components/BillTable.tsx`, `web/components/BillTable.test.tsx`, `web/lib/types.ts`
**Scope:** M

---

### - [x] T8: Dashboard page wired to the BFF

**Description:** `lib/bff.ts` is a server-only fetch of `${BFF_URL}/api/bills` that throws on
a non-OK response. `app/page.tsx` renders `BillTable` per request. `app/error.tsx` shows a
friendly message when the BFF fails. `.env.example` documents `BFF_URL`.

**Acceptance criteria:**
- [x] `/` shows the 4 seeded bills, and view-source contains the provider names.
- [x] An `UPDATE bills ...` in Postgres shows on the next refresh, and the build output lists `/` as dynamic.
- [x] With the API stopped, `/` shows the error page while `/about` still works. The browser makes no requests to :5100 or :5200.

**Verification:**
- [x] `npm run build --prefix web` and `npm test --prefix web` pass
- [x] Manual: run all three services and walk through spec success criteria 3, 4, 5, 6 and 8

**Dependencies:** T5, T7
**Files:** `web/lib/bff.ts`, `web/app/page.tsx`, `web/app/error.tsx`, `web/.env.example`
**Scope:** S

---

## Checkpoint C: Foundation complete
- [x] All 8 spec success criteria pass
- [x] `dotnet test` and `npm test` green; both builds clean
- [x] Commit; mark `SPEC-foundation.md` as implemented
- [x] Review with you before starting the `delivery` spec
