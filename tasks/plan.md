# Implementation Plan: logging

Source spec: [spec/SPEC-logging.md](../spec/SPEC-logging.md)
Task details: [tasks/todo.md](todo.md)
Previous plans: [archive/](archive/) (identity's I11 stack checks are still open there, for you to run)

## Overview

Build the library inside-out: first the part that turns a log entry into a safe alert (the privacy rule),
then the sender with its throttle. In parallel, EmailAPI gets the endpoint those alerts post to. Then
plug the library into each app one at a time, each with its Dockerfile, so every commit still builds in
containers. Compose, CI and docs come last.

## Dependency Graph

```
L1 CA2254 = error (.editorconfig)                      ← first: may fail existing code
L2 LoggingService: AlertLogger + Alert payload + queue (unit: levels, no PII, chains, non-blocking)
 └── L3 AlertSender: throttle + POST + failure handling (unit: Clock, stub handler)
L4 EmailAPI: POST /emails/alert + AlertEmail + Alerts:To   ← independent of L2–L3 (contract in spec)
      │
      └──┬── L5 WebAPI wiring + Dockerfile (needs L3 + L4)
         ├── L6 HealthPortal wiring + Dockerfile
         └── L7 EmailAPI wiring + Dockerfile
              └── L8 Compose env + CI (dotnet job, stack alert check)
                   └── L9 docs; mark logging implemented
```

L4 can be built alongside L1–L3. L5–L7 are independent of each other once L3 and L4 are done.

## Architecture Decisions

- **The throttle is a plain class** (`AlertThrottle`: given an alert key and the time, send or suppress, and
  how many were suppressed). It is tested without HTTP or threads. `AlertSender` only reads the channel, asks
  the throttle, and posts.
- **One singleton `Channel<Alert>`** (bounded 100, `DropWrite`, single reader) is shared by the provider
  (writer) and `AlertSender` (reader). `TryWrite` returning false counts a drop.
- **Named `HttpClient`** (`AlertsExtensions.HttpClientName`, 5 s timeout) so tests can swap its primary
  handler through `ConfigurePrimaryHttpMessageHandler` in the WebApplicationFactory.
- **`AddAlerts()` registers nothing** but a startup log when `Alerts:EmailApiBaseUrl` is unset. That's why
  test factories only have to blank one key.
- **Two options classes on one `Alerts` section in EmailAPI:** the library's (`EmailApiBaseUrl`, …) and
  EmailAPI's own `AlertRecipientsOptions` (`To`, validated on start).
- **The JSON shape is the spec's contract**, posted with `PostAsJsonAsync` (web defaults, camelCase). L4 tests
  against the same field names, so L3 and L4 can be built in either order.
- **The time faker is a small `TimeProvider` subclass**, as in `MfaTests`. No new test package.

## Task List

### Phase 1: The library
- [x] L1: CA2254 as a build error
- [ ] L2: `AlertLogger` + `Alert` payload + bounded queue
- [ ] L3: `AlertSender`: throttle, post, failures

### Phase 2: EmailAPI endpoint
- [ ] L4: `POST /emails/alert`, `AlertEmail`, `Alerts:To`

### Checkpoint A: library and endpoint
- [ ] All four solutions green; curl `POST /emails/alert` (dev loop) → email in Mailpit
- [ ] Review with you

### Phase 3: Plug into the apps
- [ ] L5: WebAPI: `AddAlerts`, exception handler, Dockerfile
- [ ] L6: HealthPortal: same
- [ ] L7: EmailAPI: same

### Checkpoint B: alerts in the dev loop
- [ ] Spec criteria 1–4 in the dev loop (stop the db / WebAPI / EmailAPI terminal instead of a container)
- [ ] Review with you

### Phase 4: Containers, CI, docs
- [ ] L8: Compose env + CI
- [ ] L9: Docs; mark logging implemented

### Checkpoint C: logging complete
- [ ] Spec criteria 1–7 in Compose; CI green on a tag (push and tag confirmed with you)
- [ ] Review with you

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| Turning CA2254 into an error breaks existing code | Low | L1 is first and on its own; a grep finds no interpolated or concatenated templates today. |
| `UseExceptionHandler` changes behaviour existing tests rely on (e.g. a test expecting an exception to reach the client) | Med | Each wiring task runs its app's whole suite. Fix or adjust in the same task, never left red. |
| In Development (the test default) the developer exception page and the handler both log, so one exception gives two alerts | Low | Tests assert "at least one alert from this app" plus the handler's category; the throttle covers real use. |
| One incident gives several alerts (EF Core + handler log separately) | Low | Accepted in the spec (criterion 2 compares counts, not "exactly one"). |
| Background-service tests are flaky (async channel, real timers) | Med | The throttle is tested as a plain class with a fake clock; sender tests await a `TaskCompletionSource` in the stub handler with a timeout, never `Task.Delay`. |
| Dockerfile restore misses the library's csproj, so container builds break | Med | Each wiring task (L5–L7) edits its Dockerfile, and checks `docker build` if this machine can (see next row). |
| Norton's TLS scanning breaks `dotnet restore` in `docker build` on this machine | Med | Container checks run when Norton's scanning is paused, or in CI; noted per task instead of silently skipped. |
| The library pins `net10.0` while the apps upgrade independently | Low | Accepted for V1; multi-target it when the first app moves on. |

## Open Questions

None.
