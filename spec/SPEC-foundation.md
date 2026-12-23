# Spec: foundation — V1

Status: IMPLEMENTED 2026-11-28 (all 8 success criteria verified)
Module id: `foundation` (see [capability-map.md](capability-map.md))

## Objective

Build the walking skeleton: the thinnest slice that proves every layer works together.
Every later module builds on it.

```
Browser ──► Next.js (SSR, :3000) ──► WebServer (:5100) ──► ApplicationServer (:5200) ──► PostgreSQL (:5432)
```

(Since `delivery`, local Postgres is Compose's `db`, reached from your machine on port 5433.)

Two pages:

1. **`/` Dashboard** (rendered on the server, per request). A table of bills, one row per
   bill, showing:
   - the provider and a description
   - the date of service
   - the billed amount
   - the amount saved (`—` until savings are found)
   - a progress indicator for the bill's status: `Uploaded → Reviewing → Negotiating → Resolved`

   In this module the bills are **seeded demo data with no owner**. Uploading bills, owning
   them per user, and changing status come with the `identity` and `bills` modules.
   (Since `bills`, nothing is seeded: its migration deletes the 4 rows, and each user sees only the bills they uploaded.)
2. **`/about`** (static, built once). The four "How it works" steps: Upload → Savings discovery →
   Negotiation → Payment. It is hard-coded content in the page, with no database read.

User stories:
- As a visitor, I open `http://localhost:3000` and see each bill's progress and savings.
- As a visitor, I open `/about` and read how the service works.

The dashboard proves the full stack (DB → API → BFF → SSR). The about page shows the
static-vs-dynamic rendering difference in Next.js.

## Tech Stack

| Layer | Choice |
|---|---|
| Frontend | Next.js (latest stable, App Router, TypeScript, Tailwind, ESLint) on Node 26 |
| BFF (`WebServer`) | ASP.NET Core on .NET 10, controllers, typed `HttpClient` to the API |
| API (`ApplicationServer`) | ASP.NET Core on .NET 10, controllers, EF Core + `Npgsql.EntityFrameworkCore.PostgreSQL` |
| DB | PostgreSQL 18 in Docker; snake_case names via `EFCore.NamingConventions` |
| .NET tests | xUnit v3 on Microsoft Testing Platform (opted in via `global.json`), Moq (>= 4.20.2), `Microsoft.AspNetCore.Mvc.Testing`, `Testcontainers.PostgreSql` |
| Web tests | Vitest + React Testing Library + jsdom |

## Commands

```bash
# one-time setup (updated by `delivery`: Compose db on host port 5433, local dotnet-ef manifest;
# by `identity`: JWT signing key, Mailpit)
docker compose up -d db storage   # storage (Azurite) since `bills`; add `mail` for identity's emails
dotnet tool restore
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5433;Database=health_agent;Username=postgres;Password=postgres" --project ApplicationServer/WebAPI/WebAPI
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)" --project ApplicationServer/WebAPI/WebAPI  # 32+ bytes, this machine only
dotnet ef database update --project ApplicationServer/WebAPI/WebAPI

# dev: Mailpit (catches every email; inbox at http://localhost:8025) + four terminals
docker run -d --name mailpit-dev -p 1025:1025 -p 8025:8025 axllent/mailpit:v1.34.1
dotnet run --project ApplicationServer/EmailAPI/EmailAPI # http://localhost:5300 (sends to Mailpit on 1025)
dotnet run --project ApplicationServer/WebAPI/WebAPI     # http://localhost:5200
dotnet run --project WebServer/HealthPortal/HealthPortal # http://localhost:5100
npm run dev --prefix web                                 # http://localhost:3000 (sign-in codes arrive in Mailpit)

# build, test, lint (one solution per .NET app; integration tests need Docker running)
dotnet build ApplicationServer/WebAPI/WebAPI.slnx
dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx
dotnet build ApplicationServer/EmailAPI/EmailAPI.slnx
dotnet test --solution ApplicationServer/EmailAPI/EmailAPI.slnx
dotnet build WebServer/HealthPortal/HealthPortal.slnx
dotnet test --solution WebServer/HealthPortal/HealthPortal.slnx
dotnet build Tools/LoggingService/LoggingService.slnx          # shared library (logging): Error/Critical logs → alert emails
dotnet test --solution Tools/LoggingService/LoggingService.slnx
npm run lint --prefix web
npm test --prefix web
npm run build --prefix web

# new migration
dotnet ef migrations add <MigrationName> --project ApplicationServer/WebAPI/WebAPI --output-dir Data/Migrations
```

## Project Structure

```
global.json                     → opts `dotnet test` into Microsoft Testing Platform
Directory.Build.props           → repo-wide: Nullable, ImplicitUsings, TreatWarningsAsErrors
ApplicationServer/
  WebAPI/                       → everything for the Web API, self-contained
    WebAPI.slnx                 → solution: the two projects below
    Directory.Build.props       → TargetFramework for WebAPI + its tests (upgrade here)
    WebAPI/                     → the Web API project. Owns the database; only service
                                  with a connection string.
      Controllers/BillsController.cs
      Data/AppDbContext.cs
      Data/Migrations/
      Models/Bill.cs            → entity + BillStatus enum
    WebAPI.IntegrationTests/    → WebApplicationFactory + Testcontainers Postgres
WebServer/
  HealthPortal/                 → everything for the BFF, same shape as WebAPI
    HealthPortal.slnx
    Directory.Build.props
    HealthPortal/               → the .NET web app / BFF project. The only backend the
                                  frontend calls. No database.
      Controllers/BillsController.cs → GET /api/bills
      ApiClient.cs              → IApiClient + typed HttpClient implementation
    HealthPortal.UnitTests/     → Moq'd IApiClient
web/                            → Next.js app (create-next-app output)
  app/page.tsx                  → dashboard: async server component, fetches the BFF per request
  app/about/page.tsx            → static "How it works" page
  app/error.tsx                 → shown when the BFF is unreachable
  components/BillTable.tsx      → presentational: rows, money formatting, progress
  lib/bff.ts                    → server-only fetch helper; reads BFF_URL
spec/
```

Each .NET app gets one folder holding its solution, its app project and its test project,
like Visual Studio's default layout. The `Directory.Build.props` there sets the app's .NET
version and imports the root one, so the app and its tests upgrade together, independently
of the other app. There is no repo-wide solution. Inside the app project, use folders, not
extra Domain/Infrastructure projects, until a module spec gives a real reason to split.
Namespaces follow the project names (`WebAPI.Controllers`).

Configuration:
- API: `ConnectionStrings:Default` (user-secrets locally, Key Vault in `cloud`)
- BFF: `Api:BaseUrl` = `http://localhost:5200` (appsettings.Development.json)
- Web: `BFF_URL` = `http://localhost:5100` (`web/.env.local`, server-only, no `NEXT_PUBLIC_` prefix)

## Data Model

Table `bills`:

| Column | Type | Notes |
|---|---|---|
| `id` | `int` identity PK | |
| `provider_name` | `text NOT NULL` | e.g. "Lakeside Medical Center" (fictional) |
| `description` | `text NOT NULL` | e.g. "MRI, left knee" |
| `service_date` | `date NOT NULL` | |
| `billed_amount` | `numeric(10,2) NOT NULL` | `CHECK (billed_amount >= 0)` |
| `saved_amount` | `numeric(10,2) NULL` | null = no savings found yet; `CHECK (saved_amount BETWEEN 0 AND billed_amount)` |
| `status` | `text NOT NULL` | `uploaded`, `reviewing`, `negotiating`, `resolved`; stored as a string with a CHECK constraint |
| `created_at` | `timestamptz NOT NULL DEFAULT now()` | |

Seeded through `HasData` in the initial migration: 4 fictional bills, one in each status.
(Removed by `bills`, which also adds `owner_id`, `file_name`, `file_type` and `bill_line_items`: see [SPEC-bills.md](SPEC-bills.md#data-model).
Success criteria 3 and 4 below were verified against the seed rows; today they hold for an uploaded bill.)
Money is `decimal` in C# and `numeric` in Postgres, never `float`/`double`.

## API Contracts

| Service | Route | Response |
|---|---|---|
| API | `GET /bills` | `200 [{ "id", "providerName", "description", "serviceDate": "2026-10-02", "billedAmount": 1840.00, "savedAmount": 612.50 \| null, "status": "negotiating" }]`, newest `serviceDate` first |
| API | `GET /health` | `200 Healthy` |
| BFF | `GET /api/bills` | Same JSON, passed through from the API |
| BFF | `GET /health` | `200 Healthy` |

If the API is down, the BFF returns `502` with a ProblemDetails body. Raw exceptions are not passed on.

## Code Style

```csharp
// Api/Controllers/BillsController.cs
[ApiController]
[Route("bills")]
public class BillsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BillDto>>> Get(CancellationToken ct) =>
        await db.Bills
            .OrderByDescending(b => b.ServiceDate)
            .Select(b => new BillDto(b.Id, b.ProviderName, b.Description, b.ServiceDate,
                                     b.BilledAmount, b.SavedAmount, b.Status))
            .ToListAsync(ct);
}

public record BillDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                      decimal BilledAmount, decimal? SavedAmount, BillStatus Status);
```

```tsx
// web/app/page.tsx: server component, the data never reaches client JS
import { getBills } from '@/lib/bff'
import { BillTable } from '@/components/BillTable'

export default async function Dashboard() {
  const bills = await getBills()
  return <BillTable bills={bills} />
}
```

- C#: file-scoped namespaces, primary constructors, nullable enabled, `async` all the way down with `CancellationToken`, DTOs as `record`s, enums serialized as lowercase strings. Never return EF entities from a controller.
- TS: named exports for components, `PascalCase.tsx` for components, `camelCase.ts` for helpers. Pages fetch data; components only render props. Money is formatted with `Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })`.
- Formatting: `dotnet format` and the ESLint config from create-next-app. No extra formatter.

## Testing Strategy

Rule from the capability map: every backend feature ships with automated tests.

| What | Test type | Tool |
|---|---|---|
| API `GET /bills` returns the 4 seeded bills, newest first, with null `savedAmount` where none | Integration (real Postgres) | WebApplicationFactory + Testcontainers |
| DB rejects `saved_amount > billed_amount` and an unknown `status` | Integration (real Postgres) | Testcontainers |
| API `GET /health` returns 200 | Integration | WebApplicationFactory |
| BFF `/api/bills` returns what `IApiClient` gives it | Unit | Moq on `IApiClient` |
| BFF returns 502 ProblemDetails when `IApiClient` throws `HttpRequestException` | Unit | Moq on `IApiClient` |
| `BillTable` shows formatted money, `—` for null savings, and the right progress step per status | Component | Vitest + RTL |

Moq is used where a seam exists (BFF → API). The API's data access is covered by integration
tests against real Postgres, not by mocking `DbContext`. No coverage-percentage gate yet:
each behavior listed above gets a test.

## Boundaries

- **Always:** run `dotnet test` and `npm test` before a commit. Put new schema changes in an EF migration. Validate input at the BFF and the API. Keep secrets in user-secrets or `.env.local`, both gitignored. Use only fictional data.
- **Ask first:** any new NuGet or npm dependency not listed above, schema changes outside a migration, changing ports or the service boundaries, adding a project to the solution.
- **Never:** commit secrets or `.env.local`, let the frontend call the API directly, let the BFF touch the database, mock `DbContext`, use `float`/`double` for money, use real patient data.

## Success Criteria

1. `dotnet build` of both .NET solutions and `npm run build --prefix web` all succeed. .NET projects build with `TreatWarningsAsErrors` on.
2. `dotnet test --solution` passes for both .NET solutions (WebAPI with Docker running, and the BFF). `npm test --prefix web` passes.
3. With all three services running, `/` shows the 4 seeded bills: newest first, savings formatted as USD (or `—`), and each row's progress matching its status. View-source contains the provider names (proves SSR).
4. `UPDATE bills SET status = 'resolved', saved_amount = 500 WHERE id = 1;` in Postgres shows on the next refresh with no restart (proves a per-request read).
5. `/about` shows the 4 steps. The `npm run build --prefix web` output marks `/about` as static (○) and `/` as partial prerender (◐: a static shell with the heading, bills streamed in per request). Amended: Next.js 16 with Cache Components reports per-request pages this way instead of "dynamic".
6. Stopping the API makes `/` show the `error.tsx` message instead of a crash, and the BFF logs a 502. `/about` still works.
7. `curl http://localhost:5200/health` and `curl http://localhost:5100/health` return `Healthy`.
8. The browser network tab shows no requests to `:5100` or `:5200`; only the Next.js server calls the BFF.

## Out of Scope (Deferred)

- Uploading bills, bill ownership per user, changing status, line items → `bills` module.
- Payment workflow (pay the fee on resolved bills) → `payments` module.
- A totals summary above the table (total billed, total saved): small, but not asked for yet.
- Docker images, docker-compose, CI workflow → `delivery` module.
- Auth, and the API trusting only the BFF → `identity` module.
- CORS: not needed, because the browser never calls the BFF directly in this module.
- Shared TypeScript types generated from OpenAPI: revisit once there are more than a few endpoints.
- Styling beyond Tailwind defaults: a design pass comes with `bills`, when real screens exist. (Done: [SPEC-design.md](SPEC-design.md). Colours and type are tokens in `web/app/globals.css`.)
- Logging and observability beyond the default console logger: revisit in `cloud` (Application Insights).

## Decisions (resolved 2026-11-27)

1. Both .NET projects use controllers.
2. Top-level folders `WebServer/` (BFF) and `ApplicationServer/` (Web API). Each project inside them gets its own subfolder, and its tests live next to it. Next.js stays in `web/`.
3. The repo is under git; specs are committed before implementation.
4. Each .NET app is one self-contained folder (`ApplicationServer/WebAPI/`) with its own solution, its own `Directory.Build.props` (.NET version) and its tests. No repo-wide solution.

## Open Questions

None.
