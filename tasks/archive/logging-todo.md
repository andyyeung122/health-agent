# Tasks: logging

Source: [spec/SPEC-logging.md](../spec/SPEC-logging.md) · Plan: [tasks/plan.md](plan.md)

Done means: acceptance criteria met, the task's tests written first and passing, all existing
tests still pass (every `dotnet test --solution`, `npm test --prefix web`), and the work is
committed. Nothing is pushed without asking.

---

## Phase 1: The library

### - [x] L1: CA2254 as a build error

**Description:** Root `.editorconfig` with `[*.cs]` `dotnet_diagnostic.CA2254.severity = error`. Prove it bites,
then remove the probe.

**Acceptance criteria:**
- [x] A temporary `logger.LogWarning($"x {y}")` in WebAPI fails `dotnet build` with CA2254; removed again.
- [x] All three solutions build and test green.

**Verification:** `dotnet build` each `.slnx`; `dotnet test --solution` each

**Files:** `.editorconfig` · **Scope:** XS

---

### - [x] L2: `AlertLogger` + `Alert` payload + bounded queue

**Description:** New `Tools/LoggingService/` (`LoggingService.slnx`, `Directory.Build.props` → net10.0,
`LoggingService/` with `FrameworkReference Microsoft.AspNetCore.App`, `LoggingService.UnitTests/` xUnit v3).
`AlertLoggerProvider`/`AlertLogger`: `Error`+ only, skips `LoggingService*` categories, never calls the
formatter, and writes an `Alert` (only the spec's "Sent" fields) to a bounded `Channel<Alert>` (100,
`DropWrite`), counting drops. `Alert.Create` builds the exception summary: type + stack trace for each
inner/aggregate exception, cut to 16 KB; the template is cut to 1,000 chars. `AlertsExtensions.AddAlerts()`
registers the provider and channel only when `Alerts:EmailApiBaseUrl` is set (else one `Information` log).

**Acceptance criteria:**
- [x] Unit: `Information`/`Warning` → nothing queued; `Error`/`Critical` → one alert each; own-category logs → none.
- [x] Unit: a log with `{Email}` = `pat@example.com` and that address in the exception's (and inner exception's) message and `Data`
      → the alert serialized to JSON has the template and the types, and no `pat@example.com` anywhere.
- [x] Unit: chains list every type with its stack trace; oversized stack and template are cut to their limits.
- [x] Unit: 200 `LogError` calls with no reader return at once; 100 queued, 100 counted as dropped.

**Verification:** `dotnet test --solution Tools/LoggingService/LoggingService.slnx`

**Files:** `Tools/LoggingService/*` (slnx, props, csproj, `AlertLoggerProvider.cs`, `AlertLogger.cs`, `Alert.cs`, `AlertsExtensions.cs`, `AlertsOptions.cs`, UnitTests) · **Scope:** M

---

### - [x] L3: `AlertSender`: throttle, post, failures

**Description:** `AlertThrottle` (plain class, `TimeProvider`): key = app + category + template + top exception
type; one per key per `Alerts:CooldownMinutes` (15), at most `Alerts:MaxPerHour` (10) per process; tracks
suppressed counts per key, and cap/queue drops for the next alert of any key. `AlertSender` (`BackgroundService`)
reads the channel, asks the throttle, and posts `POST emails/alert` through the named client (5 s timeout). Any
failure → one `Warning` from the library's own category; never throws.

**Acceptance criteria:**
- [x] Unit (`AlertThrottle`, fake clock): same key within 15 min → second suppressed; after 15 min → sent with `suppressed: 1`; different keys → both sent; the 11th in an hour → suppressed and reported on the next send after the hour.
- [x] Unit (`AlertSender`, stub handler): one alert → one post with the spec's JSON field names; EmailAPI `500` or a timeout → `Warning`, no exception, and no new alert.
- [x] Unit: `Alerts:EmailApiBaseUrl` unset → no hosted service, no posts.

**Verification:** `dotnet test --solution Tools/LoggingService/LoggingService.slnx`

**Files:** `AlertThrottle.cs`, `AlertSender.cs`, `AlertsExtensions.cs`, UnitTests · **Scope:** S

---

## Phase 2: EmailAPI endpoint

### - [x] L4: `POST /emails/alert`, `AlertEmail`, `Alerts:To`

**Description:** `AlertRecipientsOptions` (`Alerts:To`, each a plain address, at least one, `ValidateOnStart`).
`EmailsController.Alert(AlertRequest)` validates the spec's field rules and sends one `AlertEmail` per
recipient. The request type has no recipient field. `Templates/AlertEmail.cs` builds the spec's subject and body.
Development config: `Alerts:To: ["alerts@health-agent.local"]`; the test factories set it too.

**Acceptance criteria:**
- [x] Unit (Moq `IEmailSender`): valid → `204`, one send per configured address, subject `[Health Agent alert] WebAPI Error in Production: <type>`
      (category when no exception); a `to` field in the JSON is ignored; CR/LF, over-long, bad charset or bad level → `400` and no send; sender throws → `502`.
- [x] No `Alerts:To` → the app refuses to start (clear error).
- [x] Integration (Mailpit): `POST /emails/alert` → one message to the configured address with the alert subject.

**Verification:** `dotnet test --solution ApplicationServer/EmailAPI/EmailAPI.slnx`

**Files:** `Controllers/EmailsController.cs`, `Templates/AlertEmail.cs`, `AlertRecipientsOptions.cs`, `Program.cs`, `appsettings.Development.json`, tests; also `compose.yaml` (`Alerts__To__0` on `email`: without it EmailAPI no longer starts) · **Scope:** M

---

## Checkpoint A: library and endpoint
- [x] All four solutions green; curl `POST localhost:5300/emails/alert` → email in Mailpit
- [x] Review with you

---

## Phase 3: Plug into the apps

### - [x] L5: WebAPI: `AddAlerts`, exception handler, Dockerfile

**Description:** `ProjectReference` to the library; `builder.AddAlerts()`, `AddProblemDetails()`,
`app.UseExceptionHandler()` (before auth). `appsettings.Development.json`: `Alerts:EmailApiBaseUrl` =
`http://localhost:5300`. Test factories blank it. One new integration test uses a dead database (a real failure, instead of a test-only throwing endpoint) and swaps
the alert client's handler for a stub. The Dockerfile copies the library's props and csproj before restore, and its source before publish.

**Acceptance criteria:**
- [x] Integration: the throwing endpoint → `500` ProblemDetails without the exception message; the stub gets an alert from `WebAPI` with the handler's category.
- [x] All existing WebAPI tests pass, and none post to `localhost:5300`.
- [x] `docker build -f ApplicationServer/WebAPI/Dockerfile .` succeeds (or noted as blocked by Norton, for you or CI). *(blocked by Norton; the build stage's COPY/restore/publish steps replayed on the host for all three apps)*

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`; dev loop: stop Postgres, call `/bills` → alert in Mailpit

**Files:** `WebAPI.csproj`, `Program.cs`, `appsettings.Development.json`, `Dockerfile`, `IntegrationTests/AlertTests.cs` (+ factory tweak) · **Scope:** S

---

### - [x] L6: HealthPortal: `AddAlerts`, exception handler, Dockerfile

**Description:** Same as L5 for HealthPortal (its `HealthPortal.IntegrationTests` factory, its Dockerfile).

**Acceptance criteria:**
- [x] Integration: a throwing endpoint → `500` ProblemDetails without the exception message; one alert from `HealthPortal` reaches the stub.
- [x] All existing HealthPortal tests pass; `docker build` as in L5.

**Verification:** `dotnet test --solution WebServer/HealthPortal/HealthPortal.slnx`; dev loop: stop WebAPI, load `/` → alert in Mailpit

**Files:** `HealthPortal.csproj`, `Program.cs`, `appsettings.Development.json`, `Dockerfile`, `IntegrationTests/AlertTests.cs` · **Scope:** S

---

### - [x] L7: EmailAPI: `AddAlerts`, exception handler, Dockerfile

**Description:** Same for EmailAPI. Its base URL points at itself (`http://localhost:5300` in Development).

**Acceptance criteria:**
- [x] Integration (Mailpit): a throwing endpoint → `500`, and an alert from `EmailAPI` lands in Mailpit, sent through its own endpoint.
- [x] Mailpit stopped: a failed welcome email gives at most one alert attempt per cooldown (logs show one `Warning`, no loop).
- [x] All existing EmailAPI tests pass; `docker build` as in L5.

**Verification:** `dotnet test --solution ApplicationServer/EmailAPI/EmailAPI.slnx`

**Files:** `EmailAPI.csproj`, `Program.cs`, `appsettings.Development.json`, `Dockerfile`, tests · **Scope:** S

---

## Checkpoint B: alerts in the dev loop
- [x] Spec criteria 1–4 in the dev loop (stop the db / WebAPI / EmailAPI terminal instead of a container)
- [ ] Review with you

---

## Phase 4: Containers, CI, docs

### - [ ] L8: Compose env + CI

**Description:** `compose.yaml`: `Alerts__EmailApiBaseUrl: http://email:8080` on `api`, `portal`, `email`;
(`Alerts__To__0` on `email` landed with L4.) CI: the `dotnet` job tests `Tools/LoggingService/LoggingService.slnx`.
The `stack` job, after the existing smoke test: stop `db`, run `scripts/stack-alert.sh` in the curl container (it registers, which needs no token), and
poll Mailpit's API until an alert from WebAPI to `alerts@health-agent.local` shows (time-limited).

**Acceptance criteria:**
- [x] `docker compose config` shows the new env; nothing new is published.
- [x] `actionlint` clean.
- [ ] The stack job's alert check passes (locally if Norton allows, otherwise in CI on a tag you confirm). *(open: `scripts/stack-alert.sh` passes in the curl container against Production-mode apps on the host, not yet against the Compose stack)*

**Files:** `compose.yaml`, `.github/workflows/ci.yml`, `scripts/stack-smoke.sh` (or a new `scripts/stack-alert.sh`) · **Scope:** S

---

### - [x] L9: Docs; mark logging implemented

**Description:** `SPEC-foundation.md` Commands gain the library's build/test lines; `SPEC-delivery.md`'s layout and
CI job lists include `Tools/LoggingService/`. Mark `SPEC-logging.md` implemented, naming anything still unverified.

**Files:** `spec/SPEC-foundation.md`, `spec/SPEC-delivery.md`, `spec/SPEC-logging.md` · **Scope:** XS

---

## Checkpoint C: logging complete
- [ ] Spec criteria 1–7 in Compose; CI green on a tag (push and tag confirmed with you)
- [ ] Review with you
