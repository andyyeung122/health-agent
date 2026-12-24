# Capability Map: health-agent

Status: APPROVED 2026-11-27

Decisions:
- The .NET "app" project is a BFF. Next.js talks only to the BFF; the BFF calls the Web API; only the API touches PostgreSQL.
- CI/CD: GitHub Actions first. Azure DevOps Pipelines comes later as a delta spec, for practice.
- AI provider: Azure OpenAI through Azure AI Foundry.
- Local dev: Docker Desktop (Postgres container, and Testcontainers in tests).

A learning project modeled on Granted Health's flow: a user uploads a medical bill, the
bill gets reviewed for errors and savings, and the user follows the case's progress.
It uses only fake data. It is not a real HIPAA product.

| Module id  | Responsibility | Depends on |
|------------|----------------|------------|
| foundation | Walking skeleton: Next.js (SSR) → .NET Web App (BFF) → .NET Web API → PostgreSQL. Home page is a read-only dashboard of seeded demo bills (progress + savings per row); static `/about` page with the 4 steps. EF Core migrations. Local dev commands. | — |
| delivery   | Dockerfile per service, docker-compose for local (web, bff, api, postgres), CI workflow yml that builds and tests only when a `v*` tag is pushed or when run by hand (`workflow_dispatch`). Nothing runs on ordinary pushes. | foundation |
| cloud      | Deploy to Azure: Container Apps for the 3 services, Azure Database for PostgreSQL Flexible Server (the shared staging DB; devs can also point a local run at it via connection string, firewall-allowed IP, `sslmode=require`), secrets in Key Vault, the same workflow deploys after a tagged build passes, or when run by hand. | delivery |
| identity   | Sign up, sign in, sign out. The BFF owns the session cookie; the API trusts only the BFF. | foundation |
| logging    | Error alerting: a shared .NET library in `Tools/LoggingService/` that every .NET app plugs into `ILogger`. Error/Critical logs and unhandled exceptions send a throttled alert email (no personal data) through a new EmailAPI template endpoint to the addresses in config (`Alerts:To`). Locally they land in Mailpit; mainly for debugging higher environments. | identity (EmailAPI) |
| bills      | Upload a bill (PDF/image) to blob storage, give bills an owner, record line items, change status (`uploaded → reviewing → negotiating → resolved`). The dashboard shows only your own bills. | identity |
| payments   | Payment workflow on resolved bills: show the fee (20% of savings, capped at $300), get the user's consent, pay it (provider TBD in its spec, test mode only). | bills |
| savings-finder | Search for ways to lower a cost. First medical bills: financial-assistance programmes, published prices, typical prices for a charge. Then medicines and OTC items: generics, delivered prices (Cost Plus Drugs) and store and sale prices (Kroger). Official data and sellers' own APIs, no scraping; no coupons in V1. The user approves each search; it never contains their name, email or bill. Every result shows its source and date. Suggestions only: it never changes a bill's savings and gives no medical advice. Web content is data, never instructions. Works without AI, from the facts and line items the user typed in. | bills |
| agent      | In-app AI agent: chat about your bills, extract line items from an uploaded bill, flag likely errors, explain charges, draft a dispute letter, and use `savings-finder` as a tool (same approval per search). Tool calls run against the user's own data only. Built locally against an AI resource set up by hand for development; tests use a fake. `cloud` later puts that resource in Bicep. | bills, savings-finder |

Build order: foundation → delivery → identity → logging → bills → savings-finder → agent → cloud (`payments` is parked)
(Amended 2026-11-27: added `payments` last and the dashboard home page. Approved.)
(Amended 2026-11-30: `cloud` moved after `payments`, and `agent` after `cloud`. Every
app module is built and tested locally (Docker Compose + CI) first, then deployed to Azure
once. Local stand-ins for cloud services, e.g. Azurite for blob storage in `bills`.)
(Amended 2026-11-30: added `logging` after `identity`: shared library, alerts via EmailAPI,
recipients listed in config. Approved. Azure's own alerting (Application Insights + action group) can
be added alongside it in `cloud`.)

`cloud`'s spec was approved before the reorder (spec/SPEC-cloud.md, plan in
tasks/archive/cloud-plan-parked.md). Before it is built, a delta adds whatever identity,
bills, payments, savings-finder and agent need in Azure (e.g. a storage account, the AI resource, their secrets).

(Amended 2026-12-23: added `savings-finder`; `cloud` moved to the end, so `agent` no longer waits for it. This replaces the
2026-11-30 order above. Everything is built and tested locally first, then deployed once.)
(Amended 2026-12-24: `savings-finder` moved before `agent`, so its first version uses no AI and `agent` builds on it.)
(Amended 2026-12-24: `payments` parked before any code was written. Nothing else depends on it; spec/SPEC-payments.md is approved and can be picked up at any time.)

## Cross-cutting rules (apply to every module spec)
- Every backend feature ships with unit tests. A feature is not done until its tests pass.
- .NET tests: xUnit v3, with Moq for test doubles (pin Moq >= 4.20.2, which removed SponsorLink).
- Mock only the seams you own: interfaces for external services (blob storage, AI client, clock).
- Do not mock EF Core `DbContext`. Code that talks to the database gets integration tests
  against real PostgreSQL via `Testcontainers.PostgreSql` (needs Docker).
- API endpoints get integration tests via `WebApplicationFactory`.
- Layout: each .NET app is one folder holding its solution, its app project and its tests:
  `<Server>/<App>/<App>.slnx`, `<App>/`, `<App>.UnitTests/`, `<App>.IntegrationTests/`
  (`ApplicationServer/WebAPI/` = Web API, `ApplicationServer/EmailAPI/` = email sender (from
  `identity`), `WebServer/HealthPortal/` = BFF). Shared libraries live under `Tools/<Name>/`
  with the same shape (`<Name>.slnx`, `<Name>/`, `<Name>.UnitTests/`); e.g. `Tools/LoggingService/`.
- Each app folder sets its own .NET version in `<Server>/<App>/Directory.Build.props`.

## Deferred (not in any module)
- Azure DevOps Pipelines version of the CI/CD workflow: practise after GitHub Actions works.
- .NET Aspire for local orchestration: it would hide the docker-compose learning in `delivery`.
- Insurance or patient-portal integration: needs real vendor APIs and real PHI.
- Human advocate / admin console: add later as a role inside `bills`.
- Family members and HIPAA authorization forms: needs real compliance work.
