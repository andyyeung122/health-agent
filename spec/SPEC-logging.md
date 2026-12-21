# Spec: logging — V1

Status: IMPLEMENTED 2026-12-21 (criteria 1–6 verified in the dev loop and by tests; not yet verified: the Compose stack, including its alert check, and CI on a tag)
Module id: `logging` (see [capability-map.md](capability-map.md)) · Depends on: `identity` (EmailAPI, implemented)

## Objective

When something breaks in a running .NET app, someone hears about it by email without having to read
container logs. The main use is debugging higher environments (`cloud`). Locally the emails land in Mailpit.

A shared library, `Tools/LoggingService/`, plugs into `ILogger` in every .NET app (WebAPI,
HealthPortal, EmailAPI). Every `Error` or `Critical` log entry becomes an **alert**, and so does
every unhandled exception, because the exception handler logs those at `Error`. The app's
background queue posts each alert to a new EmailAPI template endpoint, which emails the
addresses in EmailAPI's `Alerts:To`. Alerts are **throttled**, so one failure repeated a
thousand times is one email. They carry **no personal data**, by construction: the library
never sends a rendered message, a log argument or an exception message.

Logging and alerting must never break or slow down the app. If an alert can't be queued or sent,
it is dropped and logged at `Warning`.

## Flow

```
app code / framework ──ILogger.LogError──► AlertLogger (provider; Error+ only, filters itself out)
                                              │  builds Alert: template, types, stack, trace id
                                              ▼
                                         bounded Channel (100, drop when full)
                                              │
                                   AlertSender (BackgroundService)
                                     throttle: 1 per key per 15 min, 10 per hour per process
                                              │  POST /emails/alert   (timeout 5 s)
                                              ▼
                                   EmailAPI ──SMTP──► Alerts:To (Mailpit locally)
```

Unhandled request exceptions: each app adds `AddProblemDetails()` + `UseExceptionHandler()`.
The middleware logs the exception at `Error`, which raises the alert, and returns a generic
`500` ProblemDetails with no exception details. Exceptions in hosted services are logged by the
host at `Error`/`Critical`, so they need nothing extra.

## Contracts

### Library: wiring and configuration

```csharp
builder.AddAlerts();                      // IHostApplicationBuilder extension, from LoggingService
builder.Services.AddProblemDetails();
// ...
app.UseExceptionHandler();
```

| Key (app config) | Default | Meaning |
|---|---|---|
| `Alerts:EmailApiBaseUrl` | unset | EmailAPI base URL. **Unset = alerts off**, logged once at startup (`Information`). |
| `Alerts:CooldownMinutes` | 15 | At most one alert per key in this window. |
| `Alerts:MaxPerHour` | 10 | Cap across all keys, per process. |

- **Alert key:** app + log category + message template + top-level exception type.
- **App name:** `IHostEnvironment.ApplicationName` (`WebAPI`, `HealthPortal`, `EmailAPI`). No config.
- **Suppressed count:** alerts dropped by the cooldown or the hourly cap are counted. The next alert sent for that key
  reports them (`suppressed`). Drops from the hourly cap are reported on the next alert of any key.

### What an alert contains (and never contains)

| Sent | Never sent |
|---|---|
| app, environment, instance (`Environment.MachineName`), level, category, event id | the rendered message (`formatter(state, exception)`) |
| the **message template** (`{OriginalFormat}`, e.g. `"Email could not be sent."`), cut to 1,000 chars; `"(no message template)"` if absent | log arguments / structured state values, scopes (request path, user) |
| each exception's **type name and stack trace**, inner and aggregate exceptions included, cut to 16 KB in total | `Exception.Message`, `Exception.Data`, `Exception.ToString()` |
| `Activity.Current` trace id, UTC time, `suppressed` count | headers, cookies, tokens, email addresses, request bodies |

Interpolated templates (`LogError($"... {email}")`) would put values into the template itself.
To rule that out, the repo raises **CA2254** ("Template should be a static expression") from a
suggestion to a **build error** in a root `.editorconfig`.

### EmailAPI: `POST /emails/alert`

```json
{ "app": "WebAPI", "environment": "Production", "instance": "3f2a9c1b7d4e", "level": "Error",
  "category": "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", "eventId": 1,
  "template": "An unhandled exception has occurred while executing the request.",
  "exceptions": "Npgsql.NpgsqlException\n   at Npgsql...\n--- inner: System.Net.Sockets.SocketException\n   at ...",
  "traceId": "4bf92f3577b34da6a3ce929d0e0e4736", "occurredAt": "2026-12-19T15:04:05Z", "suppressed": 12 }
```

- `204`: one email per address in EmailAPI's `Alerts:To`. The request has **no recipient field**.
- `400` ValidationProblem: `level` not `Error`/`Critical`; `app`, `environment`, `instance` or `category` empty, over 200 chars, or containing anything but letters, digits and `. _ - +`;
  `template` over 1,000 chars; `exceptions` over 16 KB; CR/LF in any field that goes into the subject.
- `502`: SMTP failure, same as the other endpoints.
- EmailAPI refuses to start without at least one valid `Alerts:To` address (like `Smtp:Host`).

Email, plain text, same style as the other templates:

```
Subject: [Health Agent alert] WebAPI Error in Production: Npgsql.NpgsqlException

WebAPI (Production, instance 3f2a9c1b7d4e) logged an Error at 2026-12-19 15:04:05 UTC.
12 similar alerts were suppressed since the last email.

Category: Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware (event 1)
Message template: An unhandled exception has occurred while executing the request.
Trace id: 4bf92f3577b34da6a3ce929d0e0e4736

Npgsql.NpgsqlException
   at ...

This email has no message text or values, by design. Find the details in the app's logs at that time.
```

The subject's last part is the top exception type, or the category if there is no exception.

## Tech Stack

| Where | Additions |
|---|---|
| `Tools/LoggingService/` (new) | Class library, `net10.0`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />` (logging, hosting, options, `IHttpClientFactory`: **no NuGet packages**); `System.Threading.Channels` (in the BCL); `TimeProvider` for the throttle clock |
| WebAPI, HealthPortal, EmailAPI | `ProjectReference` to the library; `AddAlerts()`, `AddProblemDetails()`, `UseExceptionHandler()` |
| EmailAPI | `POST /emails/alert` + `Templates/AlertEmail.cs`; `AlertsOptions` with `To` |
| Repo root | `.editorconfig`: `dotnet_diagnostic.CA2254.severity = error` |

## Commands

```bash
# build / test the library
dotnet build Tools/LoggingService/LoggingService.slnx
dotnet test --solution Tools/LoggingService/LoggingService.slnx

# dev loop: unchanged (four terminals, Postgres and `mailpit-dev`; see SPEC-foundation.md). Development config turns
# alerts on (Alerts:EmailApiBaseUrl = http://localhost:5300); alerts arrive in Mailpit, http://localhost:8025
```

## Project Structure

```
.editorconfig                               (new) → CA2254 = error
Tools/LoggingService/                       (new, the layout the capability map gives shared libraries)
  LoggingService.slnx
  Directory.Build.props                     → net10.0, imports the root props
  LoggingService/
    AlertsExtensions.cs                     → builder.AddAlerts()
    AlertLoggerProvider.cs, AlertLogger.cs  → Error+ → Alert, onto the channel
    Alert.cs                                → the payload (what may be sent, and nothing else)
    AlertSender.cs                          → BackgroundService: throttle + POST /emails/alert
    AlertsOptions.cs                        → Alerts:EmailApiBaseUrl, CooldownMinutes, MaxPerHour
  LoggingService.UnitTests/                 → stub HttpMessageHandler, Clock : TimeProvider
ApplicationServer/EmailAPI/EmailAPI/
  Controllers/EmailsController.cs           → + POST /emails/alert
  Templates/AlertEmail.cs                   → subject + body
  AlertsOptions.cs                          → Alerts:To (validated on start)
ApplicationServer/WebAPI/WebAPI/Program.cs, WebServer/HealthPortal/HealthPortal/Program.cs,
ApplicationServer/EmailAPI/EmailAPI/Program.cs → AddAlerts, ProblemDetails, UseExceptionHandler
```

## Code Style

Same conventions as foundation and identity. The privacy rule lives in one place, where the alert is built:

```csharp
public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
    Func<TState, Exception?, string> formatter)
{
    // Never call formatter: the rendered message carries the log arguments (emails, ids).
    if (level < LogLevel.Error || category.StartsWith("LoggingService", StringComparison.Ordinal)) return;
    var template = (state as IReadOnlyList<KeyValuePair<string, object?>>)?
        .FirstOrDefault(p => p.Key == "{OriginalFormat}").Value as string ?? "(no message template)";
    if (!queue.TryWrite(Alert.Create(category, level, eventId, template, exception, time.GetUtcNow())))
        Interlocked.Increment(ref dropped); // reported as suppressed on the next alert
}
```

## Testing Strategy

- **LoggingService unit tests** (xUnit v3; a stub `HttpMessageHandler` records the posts; a `Clock : TimeProvider`
  subclass moves time, like `MfaTests`):
  - `Information`/`Warning` send nothing; `Error` and `Critical` send one alert each;
  - **no personal data:** `LogError(new InvalidOperationException("pat@example.com"), "Failed for {Email}", "pat@example.com")`
    → the posted JSON contains the template `"Failed for {Email}"` and the exception type, and nowhere contains
    `pat@example.com`. The same holds for an inner exception's message and for `Exception.Data`;
  - inner and `AggregateException` chains list every type with its stack trace; the total is cut to 16 KB;
  - throttle: the same key twice within 15 minutes → one post; after 15 minutes → a second post with `suppressed: 1`;
    different keys → separate posts; the 11th alert in an hour → not sent, then reported on the next post after the hour;
  - EmailAPI answers `500` or times out → a `Warning` is logged, nothing is thrown to the caller, and no alert is raised
    about the failure. Logs from the library's own categories never alert;
  - `Log()` doesn't wait for the network: with the handler blocked, 200 `LogError` calls return at once and the
    queue keeps at most 100 (the rest are counted as suppressed);
  - `Alerts:EmailApiBaseUrl` unset → no posts, one startup `Information` log.
- **EmailAPI unit tests** (Moq `IEmailSender`, options with two `Alerts:To` addresses): a valid alert → `204`
  and two sends, with the subject from the template; a recipient field in the request is ignored; each invalid field (CR/LF, oversized,
  bad level) → `400` and no send; the sender throws → `502`; no `Alerts:To` → the app refuses to start.
- **EmailAPI integration test** (Mailpit container): `POST /emails/alert` → Mailpit lists one message to the configured address.
- **WebAPI and HealthPortal integration tests**, one each: with the database (or WebAPI) unreachable and
  `Alerts:EmailApiBaseUrl` pointed at a stub handler, a request returns a `500` ProblemDetails without the exception message,
  and the stub receives one alert from that app. The other test factories set `Alerts:EmailApiBaseUrl` to empty, so
  tests never post to `localhost:5300` (Development config turns alerts on).
- **CI `stack` job:** stop `db`, then `scripts/stack-alert.sh` registers a user and expects a `500`. Mailpit lists an alert from WebAPI to `alerts@health-agent.local`.

## Boundaries

- **Always:** build alerts only from the fields in the "Sent" column; keep `Log()` non-blocking and never
  throwing; keep recipients in EmailAPI's config only; keep the alert endpoint internal like the rest of
  EmailAPI; keep production `500` responses free of exception details.
- **Ask first:** changing the throttle defaults or the levels that alert; sending exception messages, rendered
  messages or any log arguments; adding a package to the library; alerting from Next.js; letting the endpoint
  accept a recipient.
- **Never:** put personal data, tokens, cookies, request paths or bodies in an alert; let a failed alert
  raise another alert; let alerting fail or delay a request; email real addresses from local or CI
  (`alerts@health-agent.local` only); turn CA2254 back down to make a build pass.

## Success Criteria

1. In the Compose stack, with `db` stopped, a signed-in request that reaches WebAPI returns a generic `500`.
   Within a minute Mailpit shows an alert from WebAPI to `alerts@health-agent.local`, naming the exception type.
   It contains no email address, token, cookie or exception message.
2. Repeating that request 20 times within 15 minutes sends at most one email per kind of error (alert key), not one per request.
   (A stopped database gives about five: EF Core, the JWT handler and the exception handler each log their own error.)
   The first alert after the cooldown says how many were suppressed.
3. With `api` stopped, a dashboard load makes HealthPortal raise its own alert, and the browser gets the
   app's error page, not exception text.
4. EmailAPI stopped → requests that log errors still answer as before, without added delay; the apps log a
   `Warning` per failed alert and no alert storm follows when EmailAPI comes back.
5. `LogError($"... {x}")` anywhere in the repo fails the build (CA2254).
6. `/emails/alert` has no recipient field; changing who gets alerts is an EmailAPI config change only.
7. All tests pass locally and in CI (tag run), including the new `stack` alert check.

## Changes to delivery

- Dockerfiles (WebAPI, HealthPortal, EmailAPI): copy `Tools/LoggingService/Directory.Build.props` and
  `LoggingService.csproj` before `dotnet restore`, and its source before `publish`. The build context is already the repo root.
- `compose.yaml`: `api`, `portal` and `email` get `Alerts__EmailApiBaseUrl: http://email:8080`. The `email`
  service calls itself, which is fine: it stays internal. `email` gets `Alerts__To__0: alerts@health-agent.local`.
- CI: the `dotnet` job also tests `Tools/LoggingService/LoggingService.slnx`; the `stack` job adds the db-stop alert check.
- `SPEC-foundation.md` Commands gain the library's build/test lines; the parked `cloud` delta sets
  `Alerts:To` from Key Vault/config and points `Alerts:EmailApiBaseUrl` at EmailAPI's internal URL.

## Out of Scope (Deferred)

- Alerting from Next.js (server errors in `web`): a later delta, through the BFF.
- Crashes before the host starts (e.g. missing `Jwt:SigningKey`) and process-killing exceptions
  (`AppDomain.UnhandledException`): no reliable way to send over HTTP then. Container restarts show them.
- Draining the queue on shutdown; a durable outbox for alerts.
- Throttling shared across replicas (it's per process, so N replicas can send N times as many).
- Digest emails (one summary every N minutes) instead of one email per key.
- Structured log shipping/search (Seq, Loki, Application Insights): `cloud` can add Application Insights + an action group alongside this.
- Per-environment recipients or routing by severity (e.g. Critical to a pager).

## Decisions

1. **Templates, types and stack traces only.** Leaving out exception messages loses some detail, but it means no
   personal data can leak, whatever any library puts in its messages. The trace id and the timestamp lead to the full log.
2. **Recipients live in EmailAPI**, not in each app. The new endpoint takes free-form text (a template and a stack
   trace), but it can only reach the configured addresses, so it can't relay email to anyone else (identity's "ask
   first" on free-form endpoints, answered here).
3. **EmailAPI alerts about itself over HTTP** like the other apps, rather than through a special in-process path.
   If SMTP is down its alerts fail too; the throttle bounds that to one attempt per key per cooldown.
4. **Unset base URL = off,** so tests and tools that don't configure alerts don't need to opt out. Development config turns them on.
5. **CA2254 as an error** repo-wide, since an interpolated template is the one way values could enter the template.

## Open Questions

None. The throttle defaults (15 minutes per key, 10 per hour) and leaving out exception messages are the main calls
to confirm.
