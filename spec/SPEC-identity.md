# Spec: identity — V1

Status: DRAFT (awaiting approval)
Module id: `identity` (see [capability-map.md](capability-map.md)) · Depends on: `foundation` (implemented)

## Objective

Let people create an account, sign in and sign out, and protect the dashboard. The browser
holds only an encrypted session cookie issued by the BFF. The API accepts only requests that
carry a JWT it issued itself, which the BFF forwards on the user's behalf.

User stories:
- As a visitor, I sign up with my email and a password, and land on my dashboard signed in.
- As a user, I sign in, see my email in the header, and sign out from any page.
- As a visitor who isn't signed in, opening `/` sends me to `/sign-in`; `/about` stays open.
- As a user, after an hour my session ends and I sign in again.
- As a new user, I get a welcome email after signing up (locally it lands in Mailpit's web inbox).

Bills don't get owners yet: every signed-in user sees the 4 seeded bills until `bills`.

## Flow

```
Sign in
 Browser ──form──► Next.js Server Action ──POST /api/auth/sign-in──► HealthPortal (BFF)
                                                                   │ POST /auth/token {email, password}
                                                                   ▼
                                                                 WebAPI: checks password (ASP.NET Core
                                                                 Identity), lockout, returns JWT (1 h)
                                                                   │
 Browser ◄── Set-Cookie ha_session ◄── Next.js relays it ◄── BFF: cookie sign-in; the JWT is stored
             (HttpOnly, encrypted)                               INSIDE the encrypted cookie (1 h)

Every page load
 Browser ──cookie──► Next.js (SSR) ──Cookie──► BFF: decrypts cookie, takes the JWT
                                                   ──Authorization: Bearer <JWT>──► WebAPI validates it
```

- **The JWT never reaches the browser or JavaScript.** It lives only inside the BFF's encrypted cookie.
- **One clock for both:** the cookie and the JWT expire together, 1 hour after sign-in, with no
  sliding renewal. Refresh tokens are deferred.
- **Only the API holds the JWT signing key.** It both issues and validates tokens, so the BFF
  never needs it.

## Contracts

WebAPI (internal, called only by the BFF):

| Endpoint | Auth | Request → Response |
|---|---|---|
| `POST /auth/register` | none | `{ email, password }` → `201` · `400` ValidationProblem (password rules) · `409` email already registered |
| `POST /auth/token` | none | `{ email, password }` → `200 { accessToken, expiresAt }` · `401` (wrong email, wrong password, or locked out: one generic response) |
| `GET /me` | Bearer | → `200 { id, email }` |
| `GET /bills` | **Bearer (new)** | unchanged response; `401` without a valid token |
| `GET /health` | none | unchanged |

HealthPortal (called only by the Next.js server):

| Endpoint | Auth | Behavior |
|---|---|---|
| `POST /api/auth/sign-up` | none | Register via API, then sign in as below. Errors pass through as ProblemDetails (`400`/`409`). |
| `POST /api/auth/sign-in` | none | Get a token from the API; on success `Set-Cookie: ha_session=…`; on failure `401` "Email or password is incorrect." |
| `POST /api/auth/sign-out` | cookie | Clears the cookie (`204`). |
| `GET /api/me` | cookie | `200 { email }` · `401` |
| `GET /api/bills` | **cookie (new)** | Forwards the stored JWT; `401` without a valid session (never a redirect: the BFF is an API). |

JWT: HMAC-SHA256, issuer `health-agent-api`, audience `health-agent-api`, claims `sub` (user id)
and `email`, lifetime 1 hour (configurable, so tests can shorten it). The signing key comes from
config `Jwt:SigningKey` (user-secrets locally, a Compose default for local containers, Key Vault in `cloud`).

Accounts: ASP.NET Core Identity on the existing `AppDbContext` (snake_case tables via the
naming convention), added by one migration. Password rules: **minimum 12 characters, no
composition rules** (NIST SP 800-63B). Lockout: 5 failed attempts → locked 5 minutes. Emails
are unique and case-insensitive.

## Tech Stack

| Layer | Additions |
|---|---|
| WebAPI | `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.x, `Microsoft.AspNetCore.Authentication.JwtBearer` 10.x |
| WebAPI email | **MailKit** (SMTP; Microsoft recommends it over `System.Net.Mail.SmtpClient` for new code) behind `IEmailSender`. Locally and in CI it sends to **Mailpit**; the real provider is chosen in the `cloud` delta |
| HealthPortal | Built-in cookie authentication (no new package); Data Protection keys persisted to a Compose volume |
| Next.js | `proxy.ts` (this version's renamed middleware) for the quick cookie check; a data-access-layer `getCurrentUser()` behind `<Suspense>` for the real check; Server Actions + `useActionState` for the forms |

## Commands

```bash
# new: one-time JWT signing key for local dotnet run (any 32+ byte random string)
dotnet user-secrets set "Jwt:SigningKey" "<random-64-chars>" --project ApplicationServer/WebAPI/WebAPI
dotnet ef migrations add AddIdentity --project ApplicationServer/WebAPI/WebAPI --output-dir Data/Migrations
dotnet ef database update --project ApplicationServer/WebAPI/WebAPI
# everything else unchanged (see SPEC-foundation / SPEC-delivery)
```

## Project Structure

```
ApplicationServer/WebAPI/WebAPI/
  Controllers/AuthController.cs        → register, token
  Controllers/MeController.cs          → GET /me
  Auth/TokenService.cs                 → creates JWTs (ITokenService for tests)
  Email/IEmailSender.cs                → the email service seam (Moq in unit tests)
  Email/SmtpEmailSender.cs             → MailKit; host/port/TLS/credentials from config Email:*`n  Email/WelcomeEmail.cs                → subject + plain-text body
  Data/AppDbContext.cs                 → becomes IdentityDbContext<AppUser>
ApplicationServer/WebAPI/WebAPI.IntegrationTests/
  AuthTests.cs, MeTests.cs             → real Postgres via the existing PostgresFixture
WebServer/HealthPortal/HealthPortal/
  Controllers/AuthController.cs        → sign-up, sign-in, sign-out, me
  BearerTokenHandler.cs                → adds the stored JWT to calls to the API
WebServer/HealthPortal/HealthPortal.IntegrationTests/   (new) → WebApplicationFactory, mocked IApiClient
web/proxy.ts                           → redirect when the cookie is missing
web/lib/session.ts                     → getCurrentUser() (DAL)
web/app/sign-in/, web/app/sign-up/     → pages + Server Actions
web/app/actions/auth.ts                → signIn, signUp, signOut actions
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

- **WebAPI integration tests** (Testcontainers + WebApplicationFactory):
  - register → token → `/me` round trip;
  - a 12-character password is accepted and an 11-character one gets `400`; a duplicate email gets `409`, case-insensitively;
  - a wrong password gets `401`; after 5 failures even the right password gets `401` until the lockout ends;
  - `/bills` gets `401` with no token, an expired token, a token signed with another key, or the wrong audience;
  - the stored password is a hash, never the plain text.
- **WebAPI unit tests:** TokenService claims, expiry, issuer and audience. Registration sends exactly one welcome email (Moq on IEmailSender); a send failure is logged and **does not** fail the sign-up.
- **Email integration test:** SmtpEmailSender sends to a Mailpit container (Testcontainers); Mailpit's API shows the message with the right recipient and subject.
- **HealthPortal:**
  - unit tests (Moq on `IApiClient`): a successful sign-in sets the cookie; an API `401` becomes the generic `401`; `BearerTokenHandler` adds the header;
  - new integration tests (WebApplicationFactory): `/api/bills` without a cookie gets `401`, not a redirect; sign-in → `/api/me` → sign-out → `/api/me` gets `401`.
- **web (Vitest):** the sign-in and sign-up forms show field labels and server errors; the decision logic in `proxy.ts` (which paths redirect where) is tested as a pure function.
- **CI `stack` job (changed, see below):** the smoke test signs up and reads bills through the whole stack.

## Boundaries

- **Always:** keep the JWT server-side (inside the encrypted cookie, never in JS, localStorage
  or a non-HttpOnly cookie); use one generic sign-in error; validate issuer, audience, lifetime
  and signature on every API request; keep `/health` anonymous.
- **Ask first:** new auth packages beyond the two listed; changing token lifetime, lockout or
  password rules; adding roles or claims beyond `sub`/`email`.
- **Never:** log passwords or tokens; commit the signing key (the Compose default is local-only,
  like the DB password); return different sign-in errors for "no such email" vs "wrong password";
  let the API accept a request without a valid token (except register, token and health).

## Success Criteria

1. In the browser (Compose stack): sign up with a new email + 12-character password → land on
   `/` signed in; the header shows the email and the 4 bills show.
2. Sign out → the header email disappears; opening `/` redirects to `/sign-in`; `/about` still works.
3. A wrong password shows "Email or password is incorrect."; after 5 wrong attempts the right
   password is refused for 5 minutes (same message).
4. DevTools shows one cookie, `ha_session`: `HttpOnly`, `SameSite=Lax`, with an unreadable value.
   No JWT is visible in the browser (storage, JS-readable cookies, or response bodies).
5. The session ends after its lifetime: with the lifetime set to 1 minute in a test, `/api/me`
   returns `401` afterwards.
6. Straight to the API without a valid Bearer token, `/bills` returns `401`; through the BFF without a session, `/api/bills` returns `401`.
7. `asp_net_users.password_hash` holds hashes, not passwords.
9. After signing up in the Compose stack, the welcome email for that address appears in Mailpit at `http://localhost:8025`.
8. All tests pass locally and in CI (tag run), including the updated `stack` smoke test.

## Changes to delivery

- `compose.yaml`: new `mail` service (`axllent/mailpit`, pinned version) with its web inbox published on **8025** (SMTP 1025 stays internal); `api` gets `Email__Host=mail`, `Email__Port=1025` and `Jwt__SigningKey: ${JWT_SIGNING_KEY:-<local-dev-only default>}`;
  `portal` gets a named volume for its Data Protection keys.
- CI `stack` job: `/` now redirects, so the smoke test becomes:
  - `web`: `/sign-in` returns `200`, and `/` without a cookie redirects to `/sign-in`;
  - API, from a throwaway curl container on the Compose network: register → token → `GET /bills`
    with the token contains "Northgate Imaging".

## Out of Scope (Deferred)

- Email verification and password reset: a later delta, now that the email service exists.
- A real email provider (e.g. Azure Communication Services Email, or Outlook via OAuth2) → the `cloud` delta. Personal Outlook.com requires OAuth2 for SMTP since September 2024.
- Sliding sessions / refresh tokens: one fixed hour for V1.
- Multi-factor authentication; passkeys.
- External sign-in (Google, Microsoft Entra ID / External ID).
- Breached-password checks (e.g. Have I Been Pwned range API).
- Rate limiting beyond lockout; CAPTCHA.
- Roles and authorization rules (e.g. an advocate/admin role): with `bills` or later.
- Account deletion and changing email or password.

## Decisions

1. **Email service now:** `IEmailSender` + MailKit inside WebAPI (`ApplicationServer/WebAPI/WebAPI/Email/`,
   the only app that sends mail), Mailpit locally and in CI, and a welcome email on sign-up as its first
   real use. Verification and reset come later on top of it.
2. **Sign-up may reveal an existing email** (`409 "An account with this email already exists"`);
   sign-in never does.

## Open Questions

None.