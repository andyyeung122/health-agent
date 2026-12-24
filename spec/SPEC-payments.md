# Spec: payments — V1

Status: APPROVED 2026-12-24, PARKED the same day (skipped for now; plan in tasks/archive/payments-plan-parked.md)
Module id: `payments` (see [capability-map.md](capability-map.md)) · Depends on: `bills` (implemented)

## Objective

When a bill is resolved with savings, the user sees the service's fee, agrees to that exact amount, and pays it by card on Stripe's
hosted page. The bill then shows the fee as paid. **Test mode only: no real card is ever charged.**

User stories:
- As a user, I see how the fee was worked out and what I keep after it, before I agree to anything.
- As a user, I agree to the exact amount, then pay it by card.
- As a user, I pay at most once per bill, even if I click twice, use two tabs, or close the page halfway.
- As a user whose bill had no savings, I'm told there is no fee.
- As a developer without a Stripe key, I can still run everything else.

## The fee

`fee = min(20% of savedAmount, $300.00)`, rounded to the cent, in `decimal`, worked out by WebAPI only.

| Savings | Fee | Why |
|---|---|---|
| $0.00 | none | "If nothing is saved, you pay nothing" (`/about`) |
| $2.49 | none | too small to charge; see below |
| $2.50 | $0.50 | the smallest fee charged |
| $612.50 | $122.50 | 20% |
| $1,500.00 and above | $300.00 | the cap |

Savings under $2.50 have no fee: Stripe's minimum card charge is $0.50. A resolved bill never changes (`bills` rule), so neither does its fee.

## Flow

```
Bill page ──agree + Pay──► Server Action ──► HealthPortal ──► WebAPI ──create Checkout Session──► Stripe
                                                                │ saves the payment row               │
Browser ◄───────────────── redirect to Stripe's page ◄──────────┘                                     │
   │  card details are typed on Stripe's page, never on ours                                          │
   └──► back to /bills/{id} ──► WebAPI asks Stripe "is this session paid?" ──► records it, shows Paid ─┘
```

- **Coming back proves nothing.** The return address carries no "paid" flag. WebAPI asks Stripe about the session id it saved itself.
- **Closing the tab after paying is fine.** Whenever a bill with an unfinished payment is opened, WebAPI asks Stripe again.
- **No webhook in V1** (Decision 2).

### Paying at most once

1. One payment row per bill, enforced by a unique index on `bill_id`.
2. Each attempt has a random id, used as Stripe's idempotency key, so two clicks at once get the same Stripe page instead of two.
3. With a saved session, WebAPI looks at it first: `open` → send the user back to that same page; paid → record it and answer `409`;
   `expired` (Stripe's default is 24 hours) → start a new attempt, by an update conditional on the old attempt id.
4. If Stripe can't be reached, nothing new is started, because the old attempt might have been paid.

## Contracts

WebAPI (Bearer; owner filter as in `bills`, so someone else's bill is `404`):

| Endpoint | Request → Response |
|---|---|
| `GET /bills/{id}` | as today, plus `fee`: `null` until resolved, then `{ amount, status, paidAt }` with `status` one of `none`, `due`, `checking`, `paid`; and `paymentsEnabled` |
| `POST /bills/{id}/payment` | `{ agreedFee }` → `200 { url }` · `400` if `agreedFee` isn't exactly the fee · `404` · `409` not resolved, no fee, or already paid · `503` payments not set up, or Stripe unreachable |

- `checking`: a payment was started and Stripe can't be reached, or it says the session is complete but not yet paid. The page says so and offers no Pay button.
- An unfinished payment whose page is still open is `due`: pressing Pay again returns to it.
- HealthPortal mirrors the `POST` as `/api/bills/{id}/payment` (cookie + `X-CSRF-Token`) and passes answers through.
- Calls to Stripe time out after 5 seconds when loading a bill, so a Stripe outage delays the page but never breaks it.

**Sent to Stripe:** the amount, the label "Health Agent savings fee", our random attempt id, and the return addresses, which contain the bill's number.
Never the user's email, the provider or what the bill is for. Stripe's page asks for an email itself.

## Data Model

Migration `AddPayments`, one new table, no change to existing rows:

| `payments` | |
|---|---|
| `id` | int identity PK |
| `bill_id` | FK → `bills`, **unique**, cascade |
| `amount` | `numeric(10,2) NOT NULL CHECK (amount BETWEEN 0.50 AND 300)`: the fee the user agreed to |
| `agreed_at` | `timestamptz NOT NULL`: when they agreed |
| `attempt_id` | `uuid NOT NULL` |
| `stripe_session_id` | `text NULL` until Stripe answers |
| `paid_at` | `timestamptz NULL`; set once, never cleared |

No card data of any kind is stored: we never receive it.

## Page

Only `/bills/[id]` changes: a "Our fee" section between the progress and the download link, once the bill is resolved.

| State | Shows |
|---|---|
| no fee | "No fee: we only charge when we save you money." (under $2.50 saved: "No fee: the savings were too small to charge for.") |
| due | "20% of the $612.50 we saved you" (or "20% … capped at $300"), the fee, "You keep $490.00", a required checkbox "I agree to pay this fee of $122.50", and **Pay $122.50**. A note says this is a demo and gives Stripe's test card number |
| checking | "We're confirming your payment. Refresh in a minute." |
| paid | "Paid $122.50 on Dec 23, 2026" and "You keep $490.00" |
| payments not set up | the fee, and "Payments aren't set up in this environment." |

**The Now block doesn't change.** It is what the bill stands at with the provider; the fee is owed to us, so adding them would confuse both.
`SPEC-design.md` left this choice to this module.

## Tech Stack

| Where | Additions |
|---|---|
| WebAPI | `Stripe.net` 53.3.x behind `IPaymentProvider` (create session, get session) |
| Settings | `Payments:StripeSecretKey` (optional; user-secrets or `STRIPE_SECRET_KEY` in `.env` for Compose), `Payments:WebBaseUrl` (`http://localhost:3000`; required when the key is set) |
| Elsewhere | nothing: no Stripe script or package in `web/` |

- **A key that doesn't start with `sk_test_` or `rk_test_` stops WebAPI from starting.** That is what makes "test mode only" true.
- Cards only, through `allowed_payment_method_types`. The older `payment_method_types` is rejected by current API versions.
- One-time setup, by you: a free Stripe account, and its test secret key saved with `dotnet user-secrets`. Never paste it into the chat or a file in the repo.

## Project Structure

```
ApplicationServer/WebAPI/WebAPI/
  Fee.cs                              → the fee rule, nothing else
  PaymentProvider.cs                  → IPaymentProvider + the Stripe implementation
  Controllers/PaymentsController.cs   → POST /bills/{id}/payment
  Models/Payment.cs
WebServer/HealthPortal/…/BillsController.cs → one more forwarded route
web/  app/actions/bills.ts (payFee), components/FeeSection.tsx (+ test), app/bills/[id]/page.tsx
```

Commands are unchanged, plus `dotnet ef migrations add AddPayments --project ApplicationServer/WebAPI/WebAPI --output-dir Data/Migrations`.

## Testing Strategy

- **Unit:** the fee at $0, $2.49, $2.50, $612.50, $1,499.99, $1,500, and the largest amount; keys that aren't test keys are refused.
- **WebAPI integration** (real Postgres, fake `IPaymentProvider`): each fee status; wrong `agreedFee`; not resolved; another user's bill;
  two concurrent `POST`s give one row and one attempt id; an open session is reused; an expired one is replaced; paid is recorded once and then refused;
  Stripe down on `GET` gives `checking` and on `POST` starts nothing; what is sent to the provider holds no email, provider name or description.
- **HealthPortal:** no cookie `401`, no CSRF token `403`, body and answers passed through.
- **web:** each state of the section, the checkbox is required, errors are announced, `payFee` redirects only on `200`.
- **By hand, with a test key:** success, declined card, leaving and coming back, closing the tab after paying. Automated tests and CI never call Stripe and need no key.

## Boundaries

- **Always:** work out the fee on the server; ask Stripe before recording a payment; filter by owner; keep keys, session ids and amounts out of logs and alerts.
- **Ask first:** changing the rate, cap or minimum; sending Stripe anything beyond the list above; other payment methods; refunds; creating or changing anything in your Stripe account.
- **Never:** a live key; card fields on our pages; trusting the browser's amount or the return address; a key in the repo, a log or CI.

## Success Criteria

1. A resolved bill with $612.50 saved shows a $122.50 fee and "You keep $490.00"; paying with the test card brings the user back, still signed in, to "Paid".
2. Pay can't be used without agreeing, and a changed amount is refused.
3. A declined card can be retried on Stripe's page; going back leaves the fee due, and Pay returns to the same payment.
4. Closing the tab after paying, then opening the bill later, shows "Paid".
5. Two tabs, or two clicks, never lead to two payments for one bill.
6. No savings: no fee and no Pay button.
7. A second user gets `404`, and nothing changes.
8. Without a key the app starts and works, and the fee section says payments aren't set up. With a non-test key WebAPI refuses to start.
9. With Stripe unreachable, the bill page still loads.
10. Every state passes axe in light and dark, works with the keyboard alone, and doesn't scroll sideways at 360px.
11. All tests pass locally and in CI, and existing behaviour is unchanged.

## Out of Scope (Deferred)

- **Webhooks:** `cloud`, where Stripe can reach the app.
- Real payments, refunds, disputes, tax, invoices, saved cards, instalments.
- Our own receipt email. "Fee due" on the dashboard.
- Paying the provider's bill through the app: this module only collects our fee.

## Decisions

1. **Stripe Checkout, hosted page.** Card details never touch our code, and test mode is free. A made-up payment page would need no account, but would teach nothing about payments.
2. **Ask Stripe on return instead of a webhook.** Stripe can't reach your computer without an extra tool, and nothing is shipped or unlocked on payment,
   so finding out when the bill is next opened is enough. Stripe recommends webhooks for production, so `cloud` adds one. Until then, our database can lag behind Stripe for a user who pays and never returns.
3. **Savings under $2.50 are free** rather than rounding the fee up to Stripe's minimum.

## Open Questions

None. Settled on approval (2026-12-24): Stripe in test mode with a free account, and no webhook until `cloud` (Decision 2).
