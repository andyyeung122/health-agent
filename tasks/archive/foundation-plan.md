> Archived 2026-11-29: foundation is implemented. All criteria were verified during the build.

# Implementation Plan: foundation

Source spec: [spec/SPEC-foundation.md](../../spec/SPEC-foundation.md)
Task details: [foundation-todo.md](foundation-todo.md)

## Overview

Build the walking skeleton bottom-up along the request path: PostgreSQL → ApplicationServer
(Web API) → WebServer (BFF) → Next.js. Each phase ends with something you can curl or open
in a browser. The riskiest piece (Testcontainers + Docker on Windows) comes early so it
fails fast.

## Dependency Graph

```
T0 repo scaffolding
 ├── T1 ApplicationServer + /health ──► T2 bills table, seed, constraints ──► T3 GET /bills
 │                                                                              │
 ├── T4 WebServer + /health + ApiClient ──────────────────────────► T5 GET /api/bills
 │                                                                              │
 └── T6 Next.js + /about ──► T7 BillTable + Vitest ──────────────────► T8 dashboard page
```

T4 and T6–T7 do not depend on the API being finished. They only need its contract, which
is already fixed in the spec. They could run in parallel, but we'll go in order, since the
point is to learn each layer.

## Architecture Decisions

- **No shared DTO project.** WebServer declares its own `BillDto` record. The two services
  agree on JSON, not on a shared assembly, so either one can be deployed alone.
- **Enum stored lowercase.** `BillStatus` is converted to and from lowercase text in EF
  (`uploaded`, ...), with a CHECK constraint. JSON uses the same lowercase strings
  (`JsonStringEnumConverter` with camelCase policy).
- **Fixed dev ports** in each `launchSettings.json`: ApplicationServer 5200, WebServer 5100.
- **.NET settings:** the root `Directory.Build.props` sets `Nullable`, `ImplicitUsings` and
  `TreatWarningsAsErrors`. Each .NET app folder (e.g. `ApplicationServer/WebAPI/`) holds its own solution, its
  test project, and a `Directory.Build.props` that sets `TargetFramework` and imports the
  root one, so the two apps can be upgraded separately. There is no repo-wide solution.
- **Tests share one Postgres container** per test run through an xUnit fixture, so the
  container starts once and not once per test.

## Task List

### Phase 1: ApplicationServer (Web API)
- [x] T0: Repo scaffolding (solution, build props, gitignore, gitattributes)
- [x] T1: ApplicationServer project with `/health` and its integration test project
- [x] T2: `bills` table, seed data and constraints, tested against real Postgres
- [x] T3: `GET /bills` endpoint, tested

### Checkpoint A: API works on its own
- [x] `dotnet test` green; `curl :5200/bills` returns 4 bills, newest first

### Phase 2: WebServer (BFF)
- [x] T4: WebServer project with `/health` and the typed `ApiClient`
- [x] T5: `GET /api/bills` pass-through and 502 handling, unit tested with Moq

### Checkpoint B: BFF works
- [x] `curl :5100/api/bills` returns the same JSON as `:5200/bills`; stopping the API gives 502

### Phase 3: Next.js
- [x] T6: Next.js app with layout nav and the static `/about` page
- [x] T7: `BillTable` component and Vitest setup
- [x] T8: Dashboard page wired to the BFF, plus the error page

### Checkpoint C: Foundation complete
- [x] All 8 success criteria in the spec pass
- [x] Review with you before starting `delivery`

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| Docker Desktop not installed, or WSL2 backend not running | High: blocks T2 tests and local Postgres | Prerequisite check in T0. Install Docker Desktop before T2. |
| Next.js "Cache Components" (default in new App Router apps) refuses an uncached fetch outside `<Suspense>` at build time | Med | T8 wraps the table in `<Suspense>` (or uses `connection()`). Check current Next.js docs before writing T8. |
| EF `HasData` seed with `DateOnly` / `decimal` produces migration diffs or wrong precision | Low | Set `HasPrecision(10,2)` explicitly. Check the generated migration SQL in T2. |
| Ports 5100/5200/3000/5432 already in use | Low | Spot-check with `netstat -ano \| findstr :5200` if `dotnet run` fails to bind. |
| Line-ending churn (git warned on CRLF) | Low | `.gitattributes` in T0. |

## Open Questions

None. The spec's questions are resolved.
