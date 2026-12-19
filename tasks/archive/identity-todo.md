# Tasks: identity

Source: [spec/SPEC-identity.md](../../spec/SPEC-identity.md) · Plan: [identity-plan.md](identity-plan.md)

Done means: acceptance criteria met, the task's tests written first and passing, all existing
tests still pass (every `dotnet test --solution`, `npm test --prefix web`), and the work is
committed. Nothing is pushed without asking.

---

## Phase 1: Accounts and tokens in WebAPI

### - [x] I1: Identity schema + `AddIdentity` migration

**Description:** Add `Microsoft.AspNetCore.Identity.EntityFrameworkCore` (10.x). `AppUser : IdentityUser<Guid>`;
`AppDbContext` becomes `IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`. Register `AddIdentityCore<AppUser>`
with: password min length 12, no digit/upper/lower/symbol requirements; unique email; lockout 5 attempts / 5 minutes.
Generate the `AddIdentity` migration.

**Acceptance criteria:**
- [x] The migration creates snake_case Identity tables (`asp_net_users`, …) and doesn't touch `bills`.
- [x] Integration test: a user created through `UserManager` is stored with a salted hash, never the plain password; two users with the same password get different hashes.

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`; read the migration; `dotnet ef database update` on the local db.

**Files:** `WebAPI.csproj`, `Models/AppUser.cs`, `Data/AppDbContext.cs`, `Program.cs`, `Data/Migrations/*`, `IntegrationTests/UserStoreTests.cs` · **Scope:** S

---

### - [x] I2: Register + token endpoints, `TokenService`

**Description:** `AuthController`: `POST /auth/register` (`201` / `400` ValidationProblem / `409`), and
`POST /auth/token` (`200 { accessToken, expiresAt }`; one generic `401` for an unknown email, a wrong
password or a lockout; failed attempts counted). `TokenService` (`ITokenService`) issues HMAC-SHA256 JWTs
(`sub`, `email`, issuer and audience `health-agent-api`, lifetime from `Jwt:LifetimeMinutes`, default 60).
The signing key comes from `Jwt:SigningKey`. A successful token request also inserts a `user_sessions` row (new `UserSession` entity + `AddUserSessions` migration) and puts its id in the `sid` claim. New `WebAPI.UnitTests` project (xUnit v3, Moq).

**Acceptance criteria:**
- [x] Unit: the token has the right claims (incl. `sid`), issuer, audience and expiry.
- [x] Integration: a token creates one `user_sessions` row (`signed_in_at`, `expires_at` = token expiry, `signed_out_at` null); a failed sign-in creates none.
- [x] Integration: 12-character password → `201`; 11 → `400`; duplicate email (other case) → `409`; wrong password → `401`; after 5 failures the right password → `401`.
- [x] The app refuses to start without `Jwt:SigningKey` (clear error).

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`

**Files:** `Controllers/AuthController.cs`, `Auth/TokenService.cs`, `Models/UserSession.cs`, `Data/AppDbContext.cs` + migration, `Program.cs`, `WebAPI.UnitTests/*` (new, + slnx), `IntegrationTests/AuthTests.cs` · **Scope:** M

---

### - [x] I3: JWT validation; `/me`; `/bills` requires a token

**Description:** Add `Microsoft.AspNetCore.Authentication.JwtBearer` (10.x), validating issuer, audience,
lifetime and signature, with `ClockSkew` 30 s, plus an `OnTokenValidated` check that the `sid` session exists, belongs to `sub` and isn't signed out. `POST /auth/sign-out` (Bearer) sets `signed_out_at` (idempotent). `GET /me` → `{ id, email }`. `[Authorize]` on
`BillsController`; `/health`, register and token stay anonymous. Update `BillsEndpointTests` to authenticate.

**Acceptance criteria:**
- [x] `/bills` and `/me`: no token, expired, wrong key, or wrong audience → `401`; a valid token → `200`.
- [x] After `/auth/sign-out` the same token → `401`; `signed_out_at` is set; a second sign-out → `401` with `signed_out_at` unchanged (the session check refuses the dead token first); a `sid` belonging to another user → `401`.
- [x] Existing bills tests pass with a token.

**Verification:** `dotnet test ...WebAPI.slnx`; curl register → token → `/bills` against `dotnet run`

**Files:** `WebAPI.csproj`, `Program.cs`, `Controllers/MeController.cs`, `Controllers/BillsController.cs`, `IntegrationTests/MeTests.cs` (+ `BillsEndpointTests.cs`) · **Scope:** S

---

### - [x] I3b: OpenAPI document for WebAPI (Development only)

**Description:** Add `Microsoft.AspNetCore.OpenApi` (10.x, the built-in generator, not Swashbuckle). `AddOpenApi()` with a
document transformer that declares the `Bearer` (JWT) security scheme; `MapOpenApi()` only when
`app.Environment.IsDevelopment()`. No UI package: the JSON at `/openapi/v1.json` is enough to import into a client tool.

**Acceptance criteria:**
- [x] Development: `GET /openapi/v1.json` → `200`, lists `/bills`, `/me`, `/auth/*`, and declares the `Bearer` scheme.
- [x] Production: `GET /openapi/v1.json` → `404`.

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`; open `/openapi/v1.json` under `dotnet run`

**Files:** `WebAPI.csproj`, `Program.cs`, `IntegrationTests/OpenApiTests.cs` · **Scope:** XS

---

## Checkpoint A: API auth works with curl
- [x] Register → token → `/me` + `/bills` via curl; all WebAPI tests green
- [x] Review with you

---

## Phase 2: EmailAPI

### - [x] I4: EmailAPI app: endpoint, template, unit tests

**Description:** New `ApplicationServer/EmailAPI/` (same layout as WebAPI): `EmailAPI.slnx`,
`Directory.Build.props`, the web project (controllers, `/health`, port 5300), and `EmailAPI.UnitTests`.
`POST /emails/welcome { to }` validates the address, builds `WelcomeEmail`, and calls `IEmailSender`.
An `SmtpException`-type failure becomes `502` ProblemDetails with no server details.

**Acceptance criteria:**
- [x] Unit (Moq `IEmailSender`): valid → `204` and one send with the right recipient and subject; invalid address → `400` and no send; sender throws → `502`, body without exception text.
- [x] `dotnet run` → `curl localhost:5300/health` → `Healthy`.

**Files:** `ApplicationServer/EmailAPI/*` (slnx, props, project, `Controllers/EmailsController.cs`, `IEmailSender.cs`, `Templates/WelcomeEmail.cs`, UnitTests) · **Scope:** M

---

### - [x] I5: MailKit sender + Mailpit integration tests

**Description:** `SmtpEmailSender` with MailKit (latest stable; versions pinned) and `Smtp:Host/Port/UseTls/Username/Password`.
`EmailAPI.IntegrationTests`: a Mailpit container (pinned `axllent/mailpit` tag) via Testcontainers, plus
WebApplicationFactory pointing `Smtp:*` at it.

**Acceptance criteria:**
- [x] `POST /emails/welcome` → Mailpit's API lists exactly one message to that address with the welcome subject.
- [x] Mailpit stopped → `502`.

**Files:** `EmailAPI.csproj`, `SmtpEmailSender.cs`, `Program.cs`, `EmailAPI.IntegrationTests/*` (new, + slnx) · **Scope:** S

---

### - [x] I6: WebAPI sends the welcome email (best-effort)

**Description:** `IEmailClient` (typed `HttpClient`, base URL `EmailApi:BaseUrl`, short timeout) in WebAPI.
After a successful register, call `SendWelcomeAsync`; on `HttpRequestException` or a timeout, log a warning
without the address and still return `201`. Integration tests replace `IEmailClient` with a Moq double.

**Acceptance criteria:**
- [x] Unit: register → exactly one `SendWelcomeAsync(email)`; the client throws → still `201`, warning logged.
- [x] Manual: both apps running + Mailpit (`docker compose up -d mail`, after I11's service exists; until then `docker run` Mailpit) → curl register → email in the inbox.

**Files:** `EmailClient.cs`, `Controllers/AuthController.cs`, `Program.cs`, `appsettings.Development.json`, `WebAPI.UnitTests/RegisterTests.cs` · **Scope:** S

---

### - [x] I6b: Email MFA in WebAPI (+ EmailAPI code template)

**Description:** EmailAPI: `POST /emails/mfa-code { to, code }` with its template (unit tested; the code is never logged).
WebAPI: `MfaChallenge` and `TrustedDevice` entities + `AddMfa` migration; `/auth/token` now returns
`mfa_required` + `challengeId` for an untrusted device (and emails an 8-character code via `IEmailClient`);
`POST /auth/mfa/verify` and `POST /auth/mfa/resend`; `deviceToken` on `/auth/token` skips MFA when a valid
`trusted_devices` row matches. Codes are salted-hashed; device secrets are stored as SHA-256 hashes; the
clock comes from `TimeProvider` so tests can move time. Existing tests that need a signed-in user switch
to a test helper that completes MFA.

**Acceptance criteria:**
- [x] All MFA cases in the spec's Testing Strategy pass (challenge, right/wrong/expired code, 5 attempts, resend limits, trusted device, no plain text).
- [x] Email can't be sent → `/auth/token` returns `503`, and no session is created.
- [x] Manual: curl token → code in Mailpit → verify → `/me`.

**Files:** `Models/MfaChallenge.cs`, `Models/TrustedDevice.cs`, `Data/AppDbContext.cs` + migration, `Auth/MfaService.cs`, `Controllers/AuthController.cs`, `EmailClient.cs`, EmailAPI `EmailsController.cs` + `Templates/MfaCodeEmail.cs`, tests · **Scope:** L (split into WebAPI and EmailAPI commits)

---

## Checkpoint B: sign-up sends a welcome email
- [x] curl register → welcome email in Mailpit; EmailAPI stopped → register still `201`; curl sign-in → MFA code in Mailpit → verify → `/me`
- [x] Review with you

---

## Phase 3: BFF session

### - [x] I7: Cookie auth, `/api/auth/*`, `/api/me`

**Description:** Cookie authentication (`ha_session`, HttpOnly, SameSite=Lax, Secure outside Development,
1-hour absolute expiry, `401` instead of redirects). `AuthController`: sign-up (register, then sign in),
sign-in (stores the JWT in the auth properties, per the spec's code snippet), sign-out (calls WebAPI
`/auth/sign-out` with the stored JWT, then clears the cookie even if that call fails), me. `ApiClient`
gains `RegisterAsync`, `GetTokenAsync` and `SignOutAsync`.

**Acceptance criteria:**
- [x] Unit (Moq `IApiClient`): sign-in success signs in with the token stored; a WebAPI `401` → generic `401`; sign-up `409` passes through.
- [x] Cookie lifetime equals the token's `expiresAt`.
- [x] Unit: sign-out calls `SignOutAsync` with the stored token and clears the cookie; if WebAPI throws, the cookie is still cleared.
- [x] Sign-in stores a random CSRF token in the session; `/api/me` returns it.

**Files:** `Program.cs`, `Controllers/AuthController.cs`, `ApiClient.cs`, `UnitTests/AuthControllerTests.cs`, `UnitTests/ApiClientTests.cs` · **Scope:** M

---

### - [x] I8: Bearer forwarding; `/api/bills` protected; HealthPortal.IntegrationTests

**Description:** `BearerTokenHandler` (a `DelegatingHandler`) reads the stored `access_token` from the
current session and adds `Authorization: Bearer`. `[Authorize]` on `/api/bills` and `/api/me`. New
`HealthPortal.IntegrationTests` (WebApplicationFactory, `IApiClient` mocked, or a stub handler for the
forwarding test).

**Acceptance criteria:**
- [x] `/api/bills` without a cookie → `401` (not `302`).
- [x] sign-in → `/api/me` `200` → sign-out → `/api/me` `401`.
- [x] With a session, the request to WebAPI carries the session's token (stub handler asserts the header).
- [x] With the lifetime shortened to 1 minute, `/api/me` returns `401` after it passes (criterion 5).
- [x] CSRF filter on signed-in mutations: missing or wrong `X-CSRF-Token` → `403` (session still active); correct → allowed.

**Files:** `BearerTokenHandler.cs`, `Program.cs`, `Controllers/BillsController.cs`, `HealthPortal.IntegrationTests/*` (new, + slnx) · **Scope:** M

---

## Phase 4: Next.js

### - [x] I9: Cookie relay, Server Actions, sign-in/sign-up pages

**Description:** First prove the relay: a `signIn` Server Action calls the BFF, copies `ha_session` from
`Set-Cookie` via `cookies().set()` (same attributes), and `redirect("/")`. Then `signUp` and `signOut`
(the latter calls the BFF and deletes the cookie). Pages `/sign-in` and `/sign-up`: labelled fields,
`useActionState` errors with `role="alert"`, a link between the two, client-side `minLength=12`.

**Acceptance criteria:**
- [x] After signing in, the browser holds `ha_session` (HttpOnly) and no JWT anywhere.
- [x] Vitest: both forms render labelled inputs and show a server error message.
- [x] `npm run build` still shows `○ /about`.

**Files:** `web/app/actions/auth.ts`, `web/app/sign-in/page.tsx`, `web/app/sign-up/page.tsx`, `web/components/AuthForm.tsx` (+ `.test.tsx`), `web/lib/bff.ts` · **Scope:** M

---

### - [x] I9b: MFA step in the BFF and Next.js

**Description:** BFF: `/api/auth/sign-in` handles `mfa_required` (sets the encrypted `ha_mfa` cookie, 10 min),
`/api/auth/mfa/verify` (sets `ha_session` and, when trusted, `ha_device` for 30 days; clears `ha_mfa`),
`/api/auth/mfa/resend`; sign-in sends the `ha_device` secret to WebAPI. Next.js: `/sign-in/verify` page
(labelled code field, "Trust this device for 30 days" checkbox ticked by default, Resend button, errors
with `role="alert"`); Server Actions relay all three cookies like `ha_session`.

**Acceptance criteria:**
- [x] BFF integration: MFA-required sign-in sets only `ha_mfa`; verify sets `ha_session` (+ `ha_device`); a trusted device signs in without MFA.
- [x] Vitest: the verify form renders its labels, the checkbox defaults to checked, and errors show.
- [x] Manual (dev loop): spec criterion 12.

**Files:** HealthPortal `Controllers/AuthController.cs`, `ApiClient.cs`, tests; `web/app/sign-in/verify/page.tsx`, `web/app/actions/auth.ts`, `web/components/VerifyCodeForm.tsx` (+ test) · **Scope:** M

---

### - [x] I10: `proxy.ts`, `getCurrentUser()`, header, bills with session

**Description:** `proxy.ts`: no cookie on `/` → redirect `/sign-in`; a cookie on `/sign-in` or `/sign-up` →
redirect `/`. The decision is a pure function, unit-tested. `lib/session.ts` `getCurrentUser()` forwards the
cookie to `/api/me` and redirects on `401`. The header shows the email + a sign-out button inside `<Suspense>`.
`getBills()` forwards the cookie. The sign-out form carries the CSRF token from `getCurrentUser()` in a hidden field, and the `signOut` action sends it as `X-CSRF-Token`.

**Acceptance criteria:**
- [x] Vitest: the redirect decision covers every path (`/`, `/about`, `/sign-in`, `/sign-up`, with and without a cookie).
- [x] `npm run build`: `◐ /`, `○ /about`; lint clean.
- [x] Manual (dev loop): spec criteria 1–4 and 8 in the browser.

**Files:** `web/proxy.ts` (+ `web/lib/redirects.ts` + test), `web/lib/session.ts`, `web/app/layout.tsx`, `web/app/page.tsx`, `web/lib/bff.ts` · **Scope:** M

---

## Checkpoint C: full flow in the dev loop
- [x] Spec criteria 1–8, 10–12 pass with the four terminals *(1–4, 8, 10 (DB row) and 12 live in a browser; 5, 6, 7, 10 (replay) and 11 by the integration tests)*
- [x] Review with you

---

## Phase 5: Containers and CI

### - [ ] I11: Compose + CI

**Description:** `ApplicationServer/EmailAPI/Dockerfile` (same pattern as WebAPI). Compose:
- `mail` (pinned Mailpit, `8025` published);
- `email` (not published, `Smtp__Host=mail`);
- `api` gets `EmailApi__BaseUrl` and `Jwt__SigningKey` with a local-only default;
- `portal` gets a named volume for its Data Protection keys.

CI:
- the `dotnet` job tests `EmailAPI.slnx`;
- the `stack` smoke test is rewritten per the spec (sign-in page, redirect, register → token → bills, Mailpit message).

**Acceptance criteria:**
- [ ] `docker compose up --build --wait` from an empty volume; spec criteria 1–12 in the browser against containers. *(you, later: on this machine Norton's TLS scanning breaks `dotnet restore` inside `docker build`)*
- [x] `docker compose ps` publishes only 3000, 5433, 8025. *(from `docker compose config`; the images still need building)*
- [ ] `actionlint` clean; the stack smoke test passes locally from a clean clone. *(actionlint 1.7.9 + shellcheck clean; smoke test: you, later)*

**Files:** `ApplicationServer/EmailAPI/Dockerfile`, `compose.yaml`, `.github/workflows/ci.yml` · **Scope:** M

---

### - [x] I12: Docs; mark identity implemented

**Description:** Fold the new commands (signing-key user-secret, EmailAPI, Mailpit, four terminals)
into `SPEC-foundation.md`'s Commands and the delivery ports. Mark `SPEC-identity.md` implemented.

**Files:** `spec/SPEC-foundation.md`, `spec/SPEC-delivery.md`, `spec/SPEC-identity.md` · **Scope:** XS

---

## Checkpoint D: identity complete
- [ ] Spec criteria 1–13 pass; CI green on a tag (push and tag confirmed with you)
- [ ] Review with you
