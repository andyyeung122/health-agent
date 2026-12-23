# Spec: identity — V1

Status: IMPLEMENTED 2026-12-19 (criteria verified in the dev loop and by tests; the Compose stack from an empty volume, the stack smoke test and CI verified on tag `v0.1.3`)
Module id: `identity` (see [capability-map.md](capability-map.md)) · Depends on: `foundation` (implemented)

## Objective

Let people create an account, sign in and sign out, and protect the dashboard. The browser
holds only an encrypted session cookie issued by the BFF. The API accepts only requests that
carry a JWT it issued itself, which the BFF forwards on the user's behalf. A new **EmailAPI**
service sends the app's emails, starting with a welcome email.

User stories:
- As a visitor, I sign up with my email and a password, and land on my dashboard signed in.
- As a user, I sign in, see my email in the header, and sign out from any page.
- As a visitor who isn't signed in, opening `/` sends me to `/sign-in`; `/about` stays open.
- As a user, after an hour my session ends and I sign in again.
- As the owner, I can query `user_sessions` to see when each user signed in and signed out.
- As a user, once I sign out, my old session cookie is useless, even if someone copied it.
- As a user signing in on a new browser, I'm emailed an 8-character code and must enter it
  before I'm signed in. If I tick "Trust this device for 30 days", that browser skips the code
  until the 30 days are up.
- As a new user, I get a welcome email after signing up (locally it lands in Mailpit's web inbox).

Bills don't get owners yet: every signed-in user sees the 4 seeded bills until `bills`.
(Since `bills`: the seed rows are gone and each user sees only their own bills, so a new account sees the empty state.)

## Flow

```
Sign up / sign in
 Browser ──form──► Next.js Server Action ──POST /api/auth/sign-in──► HealthPortal (BFF)
                                                                   │ POST /auth/token {email, password}
                                                                   ▼
                                                                 WebAPI: checks password (ASP.NET Core
                                                                 Identity), lockout, returns JWT (1 h)
                                                                   │  (sign-up only)
                                                                   └──POST /emails/welcome──► EmailAPI ──SMTP──► Mailpit (local)
 Browser ◄── Set-Cookie ha_session ◄── Next.js relays it ◄── BFF: cookie sign-in; the JWT is stored
             (HttpOnly, encrypted)                               INSIDE the encrypted cookie (1 h)

Every page load
 Browser ──cookie──► Next.js (SSR) ──Cookie──► BFF: decrypts cookie, takes the JWT
                                                   ──Authorization: Bearer <JWT>──► WebAPI validates it
```

- **The JWT never reaches the browser or JavaScript.** It lives only inside the BFF's encrypted cookie.
- **One clock for both:** the cookie and the JWT expire together, 1 hour after sign-in, with no
  sliding renewal. Refresh tokens are deferred.
- **Every session is a row in PostgreSQL** (`user_sessions`): created at sign-in, stamped at sign-out. The JWT carries the row's id as `sid`, and WebAPI rejects a token whose session is signed out, so sign-out takes effect immediately. The table stores **no cookie or token**, only ids and timestamps.
- **Only WebAPI holds the JWT signing key.** It both issues and validates tokens, so the BFF
  never needs it.
- **Email MFA:** after the password check, an untrusted browser gets a one-time code by email
  (via EmailAPI) and must enter it; only then are the JWT, the session row and the cookie issued.
  Passing MFA with "trust this device" saves a `trusted_devices` row and sets a second HttpOnly
  cookie, `ha_device` (30 days), holding a random device secret encrypted by the BFF. Within
  30 days that browser signs in with the password alone. The first sign-in right after sign-up
  needs the code too, which proves the user owns the email address.
- **CSRF token after sign-in:** the BFF creates a random token per session (kept inside the encrypted cookie), hands it to the Next.js server via `/api/me`, and Next.js renders it into signed-in forms. Server Actions send it back as `X-CSRF-Token`; the BFF rejects signed-in mutations without it. This sits on top of Next.js's own Server Action protection (POST-only + `Origin` must match `Host`) and `SameSite=Lax`.
- **The welcome email is best-effort:** if EmailAPI or SMTP is down, sign-up still succeeds and the failure is logged.

## Contracts

WebAPI (internal, called only by the BFF):

| Endpoint | Auth | Request → Response |
|---|---|---|
| `POST /auth/register` | none | `{ email, password }` → `201` · `400` ValidationProblem (password rules) · `409` email already registered. On `201`, asks EmailAPI for the welcome email. |
| `POST /auth/token` | none | `{ email, password, deviceToken? }` → trusted device: `200 { status: "ok", accessToken, expiresAt }` + a `user_sessions` row · otherwise: `200 { status: "mfa_required", challengeId }`, and the code is emailed · `401` (wrong email, wrong password, or locked out: one generic response) · `503` if the code email can't be sent |
| `POST /auth/mfa/verify` | none | `{ challengeId, code, trustDevice }` → `200 { accessToken, expiresAt, deviceToken?, deviceExpiresAt? }` + a `user_sessions` row (+ a `trusted_devices` row when `trustDevice`) · `401` "That code is incorrect or has expired." (5 wrong attempts or 10 minutes kill the challenge) |
| `POST /auth/mfa/resend` | none | `{ challengeId }` → `204`, a new code emailed and the old one invalidated · `429` if asked within 60 s or more than 5 codes for the challenge |
| `POST /auth/sign-out` | Bearer | → `204`; sets `signed_out_at` on the token's session (idempotent) |
| `GET /me` | Bearer | → `200 { id, email }` |
| `GET /bills` | **Bearer (new)** | unchanged response; `401` without a valid token |
| `GET /health` | none | unchanged |

EmailAPI (new, internal, called only by WebAPI):

| Endpoint | Auth | Request → Response |
|---|---|---|
| `POST /emails/welcome` | network only (see Decisions) | `{ to }` → `204` sent · `400` invalid address · `502` ProblemDetails if the SMTP server fails |
| `POST /emails/mfa-code` | network only | `{ to, code }` → `204` · `400` · `502` (same rules; the code appears only in the email body, never in logs) |
| `GET /health` | none | `200 Healthy` |

EmailAPI owns the email templates (subject + plain-text body). There is deliberately no
"send arbitrary text" endpoint, so it can't be misused as a relay.

HealthPortal (called only by the Next.js server):

| Endpoint | Auth | Behavior |
|---|---|---|
| `POST /api/auth/sign-up` | none | Register via WebAPI, then sign in as below. Errors pass through as ProblemDetails (`400`/`409`). |
| `POST /api/auth/sign-in` | none | Sends the password and the `ha_device` secret (if any) to WebAPI. Trusted → `Set-Cookie: ha_session`. MFA needed → `200 { mfaRequired: true }` + a short-lived encrypted `ha_mfa` cookie (10 min) holding the challenge id. Failure → `401` "Email or password is incorrect." |
| `POST /api/auth/mfa/verify` | `ha_mfa` | `{ code, trustDevice }` → on success sets `ha_session` (and `ha_device` if trusted), clears `ha_mfa` · `401` generic |
| `POST /api/auth/mfa/resend` | `ha_mfa` | → `204` · `429` |
| `POST /api/auth/sign-out` | cookie | Calls WebAPI `POST /auth/sign-out` with the stored JWT, then clears the cookie (`204`). The cookie is cleared even if WebAPI is unreachable. |
| `GET /api/me` | cookie | `200 { email, csrfToken }` · `401`. Called only server-side by Next.js; `csrfToken` is rendered into signed-in forms. |
| *every signed-in `POST`/`PUT`/`PATCH`/`DELETE`* | cookie + `X-CSRF-Token` | `403` unless the header matches the session's CSRF token (constant-time compare). Applies to sign-out now and to every later mutation (uploads, payments). |
| `GET /api/bills` | **cookie (new)** | Forwards the stored JWT; `401` without a valid session (never a redirect: the BFF is an API). |

JWT: HMAC-SHA256, issuer `health-agent-api`, audience `health-agent-api`, claims `sub` (user id)
and `email` and `sid` (session id), lifetime 1 hour (configurable, so tests can shorten it). The signing key comes from
config `Jwt:SigningKey` (user-secrets locally, a Compose default for local containers, Key Vault in `cloud`).

Sessions: table `user_sessions` on `AppDbContext` (same migration history):

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` PK | random; the JWT's `sid` claim |
| `user_id` | `uuid` FK → `asp_net_users.id` | indexed; cascade delete |
| `signed_in_at` | `timestamptz` | set at sign-in |
| `signed_out_at` | `timestamptz` null | set at sign-out; stays null if the session just expired |
| `expires_at` | `timestamptz` | same instant as the JWT's `exp` |

A token is accepted only if its signature, issuer, audience and lifetime are valid **and** its
`sid` row exists, belongs to `sub`, and has `signed_out_at` null (one indexed lookup per request).

MFA tables (same migration history):

| Table | Columns | Notes |
|---|---|---|
| `mfa_challenges` | `id` uuid PK, `user_id` FK, `code_hash`, `created_at`, `expires_at` (+10 min), `failed_attempts`, `codes_sent`, `last_sent_at`, `completed_at` null | Code: 8 characters from `ABCDEFGHJKMNPQRSTUVWXYZ23456789` (no 0/O/1/I/L), cryptographically random, compared case-insensitively. Stored only as a salted hash. Dead after success, 5 wrong attempts or expiry. |
| `trusted_devices` | `id` uuid PK, `user_id` FK (indexed), `token_hash` (SHA-256 of a 32-byte random secret), `created_at`, `expires_at` (+30 days), `last_used_at` | The secret itself lives only in the browser's `ha_device` cookie (encrypted by the BFF). Used only after a correct password; expired rows are ignored. |

Accounts: ASP.NET Core Identity on the existing `AppDbContext` (snake_case tables via the
naming convention), added by one migration. Password rules: **minimum 12 characters, no
composition rules** (NIST SP 800-63B). Passwords are hashed by Identity's default **IdentityV3 hasher: PBKDF2 with a unique random salt per password** (100,000 iterations by default), the salt stored inside `password_hash`; no custom or weaker hasher. Lockout: 5 failed attempts → locked 5 minutes. Emails
are unique and case-insensitive.

## Tech Stack

| App | Additions |
|---|---|
| WebAPI | `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.x, `Microsoft.AspNetCore.Authentication.JwtBearer` 10.x; typed `HttpClient` `IEmailClient` → EmailAPI (`EmailApi:BaseUrl`) |
| EmailAPI (new) | ASP.NET Core on .NET 10, controllers; **MailKit** for SMTP (Microsoft recommends it over `System.Net.Mail.SmtpClient` for new code) behind `IEmailSender`; SMTP settings from `Smtp:*`. Locally and in CI the SMTP server is **Mailpit**; the real provider is chosen in the `cloud` delta |
| HealthPortal | Built-in cookie authentication (no new package); Data Protection keys persisted to a Compose volume |
| Next.js | `proxy.ts` (this version's renamed middleware) for the quick cookie check; a data-access-layer `getCurrentUser()` behind `<Suspense>` for the real check; Server Actions + `useActionState` for the forms |

## Commands

```bash
# new: one-time JWT signing key for local dotnet run (any 32+ byte random string)
dotnet user-secrets set "Jwt:SigningKey" "<random-64-chars>" --project ApplicationServer/WebAPI/WebAPI
dotnet ef migrations add AddIdentity --project ApplicationServer/WebAPI/WebAPI --output-dir Data/Migrations
dotnet ef database update --project ApplicationServer/WebAPI/WebAPI

# dev: now four terminals (plus `docker compose up -d db mail storage`; storage since `bills`)
dotnet run --project ApplicationServer/EmailAPI/EmailAPI   # http://localhost:5300
dotnet run --project ApplicationServer/WebAPI/WebAPI       # http://localhost:5200
dotnet run --project WebServer/HealthPortal/HealthPortal   # http://localhost:5100
npm run dev --prefix web                                   # http://localhost:3000
# Mailpit inbox: http://localhost:8025

# build / test the new app
dotnet build ApplicationServer/EmailAPI/EmailAPI.slnx
dotnet test --solution ApplicationServer/EmailAPI/EmailAPI.slnx   # integration tests need Docker
```

## Project Structure

```
ApplicationServer/EmailAPI/                (new app, same layout as WebAPI)
  EmailAPI.slnx
  Directory.Build.props                    → net10.0, imports the root props
  Dockerfile
  EmailAPI/
    Controllers/EmailsController.cs        → POST /emails/welcome
    IEmailSender.cs                        → seam (Moq in unit tests)
    SmtpEmailSender.cs                     → MailKit, settings from Smtp:*
    Templates/WelcomeEmail.cs              → subject + plain-text body
  EmailAPI.UnitTests/                      → controller + template tests (Moq IEmailSender)
  EmailAPI.IntegrationTests/               → WebApplicationFactory + Mailpit container (Testcontainers)
ApplicationServer/WebAPI/WebAPI/
  Controllers/AuthController.cs            → register, token
  Controllers/MeController.cs              → GET /me
  Auth/TokenService.cs                     → creates JWTs (ITokenService for tests)
  EmailClient.cs                           → IEmailClient, typed HttpClient to EmailAPI
  Data/AppDbContext.cs                     → becomes IdentityDbContext<AppUser>
ApplicationServer/WebAPI/WebAPI.UnitTests/ (new) → TokenService, register → welcome email (Moq IEmailClient)
ApplicationServer/WebAPI/WebAPI.IntegrationTests/
  AuthTests.cs, MeTests.cs                 → real Postgres via the existing PostgresFixture
WebServer/HealthPortal/HealthPortal/
  Controllers/AuthController.cs            → sign-up, sign-in, sign-out, me
  BearerTokenHandler.cs                    → adds the stored JWT to calls to WebAPI
WebServer/HealthPortal/HealthPortal.IntegrationTests/ (new) → WebApplicationFactory, mocked IApiClient
web/proxy.ts                               → redirect when the cookie is missing
web/lib/session.ts                         → getCurrentUser() (DAL)
web/app/sign-in/, web/app/sign-up/         → pages + forms
web/app/actions/auth.ts                    → signIn, signUp, signOut Server Actions
```

## Code Style

Same conventions as foundation. The BFF keeps the JWT inside the cookie's authentication properties:

```csharp
var token = await api.GetTokenAsync(request.Email, request.Password, ct);
if (token is null) return Problem(title: "Email or password is incorrect.", statusCode: 401);

var identity = new ClaimsIdentity([new(ClaimTypes.Email, request.Email)], CookieAuthenticationDefaults.AuthenticationScheme);
var props = new AuthenticationProperties { ExpiresUtc = token.ExpiresAt, IsPersistent = true };
props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token.AccessToken }]);
await HttpContext.SignInAsync(new ClaimsPrincipal(identity), props);
```

## Testing Strategy

- **WebAPI integration tests** (Testcontainers + WebApplicationFactory, `IEmailClient` replaced by a Moq double):
  - register → token → `/me` round trip;
  - a 12-character password is accepted and an 11-character one gets `400`; a duplicate email gets `409`, case-insensitively;
  - a wrong password gets `401`; after 5 failures even the right password gets `401` until the lockout ends;
  - `/bills` gets `401` with no token, an expired token, a token signed with another key, or the wrong audience;
  - the stored password is a salted hash, never the plain text: two users with the same password get different `password_hash` values, and each starts with the IdentityV3 format marker;
  - a token creates one `user_sessions` row with `signed_in_at`/`expires_at` and a null `signed_out_at`; a failed sign-in creates none;
  - `/auth/sign-out` sets `signed_out_at`, and the same token then gets `401` on `/me` and `/bills`; signing out twice is harmless;
  - a token whose `sid` belongs to another user gets `401`;
  - MFA:
    - an untrusted sign-in returns `mfa_required` and emails exactly one code (Moq on `IEmailClient`), with no token and no session;
    - the right code (any letter case) → token + session; a wrong code → `401`; the 5th wrong attempt, or a code after 10 minutes (clock faked with `TimeProvider`), kills the challenge;
    - a resend invalidates the old code; a resend within 60 s or past 5 codes → `429`;
    - `trustDevice` creates a `trusted_devices` row holding a hash, not the secret; that secret then skips MFA; an expired, unknown or other user's device secret doesn't;
    - the code and the device secret are never stored or logged in plain text.
  - Tests that only need a signed-in user use a helper that completes the MFA step (or seeds a trusted device), so they stay short.
- **WebAPI unit tests (new project):** `TokenService` claims, expiry, issuer and audience. Registration
  asks for exactly one welcome email (Moq on `IEmailClient`); an `HttpRequestException` from it is
  logged and **does not** fail the sign-up.
- **EmailAPI unit tests:** the controller rejects an invalid address with `400`, builds the welcome
  template, and turns an SMTP failure into `502` without leaking server details (Moq on `IEmailSender`).
- **EmailAPI integration tests:** `POST /emails/welcome` through WebApplicationFactory sends to a real
  Mailpit container; Mailpit's API shows one message with the right recipient and subject.
- **HealthPortal:**
  - unit tests (Moq on `IApiClient`): a successful sign-in sets the cookie; a WebAPI `401` becomes the generic `401`; `BearerTokenHandler` adds the header;
  - new integration tests (WebApplicationFactory): `/api/bills` without a cookie gets `401`, not a redirect; sign-in → `/api/me` → sign-out → `/api/me` gets `401`;
  - CSRF: sign-out with no `X-CSRF-Token` or a wrong one gets `403` and the session stays active; the right token gets `204`; two sessions get different tokens.
- **web (Vitest):** the sign-in and sign-up forms show field labels and server errors; the sign-out form carries the CSRF token in a hidden field; the decision logic in `proxy.ts` (which paths redirect where) is tested as a pure function.
- **CI `stack` job (changed, see below):** the smoke test signs up and reads bills through the
  whole stack, and finds the welcome email in Mailpit.

## Boundaries

- **Always:** require the session's CSRF token on every signed-in BFF mutation; keep the JWT server-side (inside the encrypted cookie, never in JS, localStorage
  or a non-HttpOnly cookie); use one generic sign-in error; validate issuer, audience, lifetime
  and signature on every WebAPI request; keep `/health` anonymous; keep EmailAPI unpublished
  (internal network only).
- **Ask first:** changing MFA settings (code length or alphabet, 10-minute expiry, attempt and resend limits, 30-day trust); new auth or mail packages beyond those listed; changing token lifetime, lockout
  or password rules; adding roles or claims beyond `sub`/`email`; adding an EmailAPI endpoint
  that accepts free-form content.
- **Never:** store or log MFA codes or device secrets in plain text; store a cookie or JWT in the database (only session ids and timestamps); log passwords, tokens or email bodies; commit the signing key or SMTP credentials
  (the Compose defaults are local-only, like the DB password); return different sign-in errors
  for "no such email" vs "wrong password"; let WebAPI accept a request without a valid token
  (except register, token and health); send email to real addresses from local or CI.

## Success Criteria

1. In the browser (Compose stack): sign up with a new email + 12-character password → enter the code from the email (Mailpit) → land on
   `/` signed in; the header shows the email and the 4 bills show. (Since `bills`: the empty state, until you upload one.)
2. Sign out → the header email disappears; opening `/` redirects to `/sign-in`; `/about` still works.
3. A wrong password shows "Email or password is incorrect."; after 5 wrong attempts the right
   password is refused for 5 minutes (same message).
4. DevTools shows only `ha_session` (and `ha_device` if the device is trusted, `ha_mfa` while a code is pending), all `HttpOnly`, `SameSite=Lax`, with unreadable values.
   No JWT is visible in the browser (storage, JS-readable cookies, or response bodies).
5. The session ends after its lifetime: with the lifetime set to 1 minute in a test, `/api/me`
   returns `401` afterwards.
6. Straight to WebAPI without a valid Bearer token, `/bills` returns `401`; through the BFF without a session, `/api/bills` returns `401`.
7. `asp_net_users.password_hash` holds salted hashes: two accounts with the same password have different values.
8. After signing up in the Compose stack, the welcome email for that address appears in Mailpit
   at `http://localhost:8025`. With EmailAPI stopped, sign-up still works.
9. EmailAPI isn't reachable from the host (`docker compose ps` publishes only 3000, 5433 and 8025).
10. After signing in, `SELECT * FROM user_sessions` shows a row for that user with `signed_in_at` set; after signing out, the same row has `signed_out_at` set, and replaying the old cookie (copied before sign-out) gets `401` from `/api/me`.
11. A sign-out `POST` to the BFF with a valid cookie but no or a wrong `X-CSRF-Token` is refused (`403`) and the session stays active.
12. Signing in on a new browser emails a code (visible in Mailpit) and lands on `/` only after it's
    entered. With "trust this device" ticked, the next sign-in in that browser after signing out
    needs no code, and `trusted_devices` shows a row with `expires_at` 30 days out. An incognito
    window still needs a code. A wrong code 5 times ends the attempt.
13. All tests pass locally and in CI (tag run), including the updated `stack` smoke test.

## Changes to delivery

- `compose.yaml`:
  - new `mail` service (`axllent/mailpit`, pinned version), web inbox published on **8025**, SMTP 1025 internal;
  - new `email` service (EmailAPI, `ApplicationServer/EmailAPI/Dockerfile`, non-root, not published,
    `Smtp__Host=mail`, `Smtp__Port=1025`);
  - `api` gets `EmailApi__BaseUrl=http://email:8080` and `Jwt__SigningKey: ${JWT_SIGNING_KEY:-<local-dev-only default>}`;
  - `portal` gets a named volume for its Data Protection keys.
- CI:
  - `dotnet` job also tests `ApplicationServer/EmailAPI/EmailAPI.slnx`;
  - `stack` job: `/` now redirects, so the smoke test becomes:
    - `web`: `/sign-in` returns `200`, and `/` without a cookie redirects to `/sign-in`;
    - from a throwaway curl container on the Compose network: register → token (`mfa_required`) → read the code from Mailpit's API → verify → `GET /bills` with
      the token contains "Northgate Imaging", and Mailpit's API lists the welcome email for that address.
- Capability map: the `.NET` layout line lists `ApplicationServer/EmailAPI/`; the parked `cloud` spec's
  delta must add EmailAPI as a fourth Container App and a real email provider.

## Out of Scope (Deferred)

- Email verification and password reset: a later delta, now that EmailAPI exists.
- A real email provider (e.g. Azure Communication Services Email, or Outlook via OAuth2) → the `cloud` delta.
  Personal Outlook.com has required OAuth2 for SMTP since September 2024.
- Sending email through a queue (retries, outbox): the welcome email is best-effort for V1.
- Service-to-service authentication for WebAPI → EmailAPI (see Decisions).
- Sliding sessions / refresh tokens: one fixed hour for V1.
- "Sign out everywhere" / an admin view of sessions, and recording IP or device: the table makes these easy later; not in V1.
- Cleanup of old `user_sessions` rows (retention policy).
- Other MFA methods: authenticator apps (TOTP), passkeys, SMS. A page to list and revoke trusted devices, or "forget all devices".
- External sign-in (Google, Microsoft Entra ID / External ID).
- Breached-password checks (e.g. Have I Been Pwned range API).
- Rate limiting beyond lockout; CAPTCHA.
- Roles and authorization rules (e.g. an advocate/admin role): with `bills` or later.
- Account deletion and changing email or password.

## Decisions

1. **EmailAPI is its own app** under `ApplicationServer/EmailAPI/`, with the same layout as WebAPI.
   It uses MailKit + Mailpit locally and in CI, and the welcome email on sign-up is its first real use.
   Verification and reset come later on top of it.
2. **WebAPI → EmailAPI trust is network-only for V1:** EmailAPI is never published (Compose
   internal; internal ingress in `cloud`), and its endpoints are template-only. Token-based
   service-to-service auth (e.g. managed identity) is a `cloud` delta item.
3. **Server-side session records:** each sign-in is a `user_sessions` row (user id, signed-in, signed-out, expiry) that WebAPI checks on every request. The cookie stays the browser's credential; the database never holds it.
4. **CSRF token per session** (synchronizer token pattern) for every signed-in BFF mutation, on top of Next.js's built-in Server Action origin check.
5. **Passwords:** Identity's default salted PBKDF2 hasher (IdentityV3), proven by tests.
6. **Sign-up may reveal an existing email** (`409 "An account with this email already exists"`);
   sign-in never does.

7. **Email MFA is required for every user** on an untrusted browser, with custom `mfa_challenges` / `trusted_devices` tables (Identity's built-in email 2FA uses 6-digit codes and cookie-only device memory, which don't meet the alphanumeric + database requirements). "Trust this device for 30 days" is ticked by default.

## Open Questions

None.
