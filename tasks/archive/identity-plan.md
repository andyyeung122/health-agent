# Implementation Plan: identity

Source spec: [spec/SPEC-identity.md](../../spec/SPEC-identity.md)
Task details: [identity-todo.md](identity-todo.md)
Previous plans: [./](./)

## Overview

Build inside-out along the request path, the same way as foundation: accounts and tokens in
WebAPI → EmailAPI → WebAPI calls EmailAPI → BFF cookie session → Next.js pages and redirects
→ containers and CI. Each layer is tested on its own (curl or tests) before the next one
depends on it. The riskiest unknown, Next.js passing the BFF's cookie on to the browser, is
tried first within its phase.

## Dependency Graph

```
I1 Identity schema + migration (WebAPI)
 └── I2 register + token + TokenService + user_sessions row (+ WebAPI.UnitTests)
      └── I3 JWT validation + session check, /auth/sign-out, /me, /bills protected
           ├── I3b OpenAPI document (Development only)
           │
I4 EmailAPI app: endpoint + template (unit)          ← independent of I1–I3
 └── I5 EmailAPI SMTP via MailKit (+ Mailpit integration tests)
      │
      └──┬── I6 WebAPI → EmailAPI welcome email (needs I2 + I5)
         │    └── I6b email MFA: challenges, codes, trusted devices (needs I3 + I6)
         │
I7 BFF cookie session: sign-up/in/out, me (needs I3)
 └── I8 BFF bearer forwarding + /api/bills protected (+ HealthPortal.IntegrationTests)
      └── I9 Next.js: cookie relay + Server Actions + sign-in/sign-up pages
           └── I9b MFA step: BFF ha_mfa/ha_device cookies + /sign-in/verify page
                └── I10 Next.js: proxy.ts + getCurrentUser + header + bills with session
                └── I11 Compose (mail, email, env, volume) + CI (3rd solution, new smoke)
                     └── I12 docs: fold changes into foundation/delivery specs; mark implemented
```

I4–I5 can be built in parallel with I1–I3; everything else is sequential.

## Architecture Decisions

- **Identity on the existing `AppDbContext`** (`IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`), so users
  and bills share one database and one migration history. The snake_case convention also renames
  Identity's tables (`asp_net_users`, …); I1 checks this.
- **`AddIdentityCore` rather than `AddIdentity`:** WebAPI never issues cookies, so only `UserManager`
  and `SignInManager`-style password checks are needed. Lockout uses `UserManager.AccessFailedAsync`.
- **Session check in `JwtBearerEvents.OnTokenValidated`:** one indexed lookup of `user_sessions` by `sid`; a signed-out or foreign session fails authentication (`401`). This is what makes sign-out immediate.
- **JWT `ClockSkew` = 30 s** (the default is 5 minutes), so the expiry tests and success criterion 5
  are meaningful.
- **Lockout tests don't wait 5 minutes:** they check that a 6th attempt with the right password fails.
  The 5-minute window comes from config, so a test override can shorten it if needed.
- **The BFF's cookie handler returns `401` instead of redirecting** (`OnRedirectToLogin`), because the BFF is an API.
- **Next.js cookie relay:** the Server Action reads the BFF's `Set-Cookie` and re-sets the same
  name, value and attributes via `cookies().set()`. SSR fetches forward the incoming `Cookie` header to the BFF.
- **Mailpit in tests** runs as a generic Testcontainers container (`ContainerBuilder`) unless a
  ready-made module exists. Its HTTP API (`/api/v1/messages`) is how tests read mail.

## Task List

### Phase 1: Accounts and tokens in WebAPI
- [x] I1: Identity schema + `AddIdentity` migration
- [x] I2: `POST /auth/register`, `POST /auth/token`, `TokenService`
- [x] I3: JWT validation; `GET /me`; `/bills` requires a token
- [x] I3b: OpenAPI document (`/openapi/v1.json`, Development only, Bearer scheme)

### Checkpoint A: API auth works with curl
- [x] Register → token → `/me` and `/bills` by curl; all WebAPI tests green
- [ ] Review with you

### Phase 2: EmailAPI
- [x] I4: EmailAPI app: `/health`, `POST /emails/welcome`, template, unit tests
- [x] I5: MailKit `SmtpEmailSender` + Mailpit integration tests
- [x] I6: WebAPI sends the welcome email via EmailAPI (best-effort)
- [x] I6b: Email MFA in WebAPI (+ EmailAPI code template)

### Checkpoint B: sign-up sends a welcome email
- [ ] curl register → message visible in Mailpit; with EmailAPI stopped, register still `201`
- [ ] Review with you

### Phase 3: BFF session
- [x] I7: Cookie auth + `/api/auth/*` + `/api/me`
- [x] I8: Bearer forwarding; `/api/bills` requires the session; HealthPortal.IntegrationTests

### Phase 4: Next.js
- [x] I9: Cookie relay + Server Actions + `/sign-in`, `/sign-up`
- [x] I9b: MFA step in the BFF and Next.js
- [x] I10: `proxy.ts`, `getCurrentUser()`, header, bills with session

### Checkpoint C: full flow in the dev loop
- [ ] Spec criteria 1–8 pass with the four `dotnet run`/`npm run dev` terminals
- [ ] Review with you

### Phase 5: Containers and CI
- [ ] I11: Compose `mail` + `email` services, env, portal key volume; CI changes
- [x] I12: Docs; mark identity implemented

### Checkpoint D: identity complete
- [ ] Spec criteria 1–10 pass in Compose; CI green on a tag (pushes confirmed with you)
- [ ] Review with you

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| Next.js can't cleanly relay the BFF's cookie from a Server Action | High | First step of I9; fallback: parse `Set-Cookie` and re-set it (planned), or have Next.js call the BFF from a Route Handler and pass the response through. |
| Session reads conflict with Cache Components (`cookies()` outside `<Suspense>`) | Med | Follow the bundled "authentication with Cache Components" guide; the build output must still show `◐ /` and `○ /about`. |
| Existing tests break once `/bills` requires a token (BillsEndpointTests, HealthPortal tests, CI smoke) | Med | Updated in the task that causes the break (I3, I8, I11), never left red. |
| Snake_case naming collides with Identity's table or column names | Low | I1 reads the generated migration before applying it. |
| Default 5-minute JWT clock skew hides expiry | Med | `ClockSkew` 30 s, plus an explicit expired-token test. |
| MailKit / Mailpit / Identity package versions | Low | Pin the latest versions compatible with .NET 10 (as with the EF packages); check on NuGet / Docker Hub in I1/I4/I5. |
| Data Protection keys change, signing out users after container restarts | Low | Named volume in I11; locally, the default user-profile key store. |
| MFA makes every test that needs a signed-in user longer | Med | One shared test helper per test project completes MFA (reads the code from the email double or seeds a trusted device). |
| MFA timing tests (10-minute expiry, 60-second resend) are slow or flaky | Med | Inject `TimeProvider` and use a fake clock in tests. |
| Four terminals make the dev loop tedious | Low | Accepted for V1; a start script is a possible later improvement. |

## Open Questions

None.
