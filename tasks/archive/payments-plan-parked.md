> Parked 2026-12-24: `payments` is skipped for now (see spec/capability-map.md). Not started; no code was written.

# Implementation Plan: payments

Source spec: [spec/SPEC-payments.md](../../spec/SPEC-payments.md)
Task details: [payments-todo-parked.md](payments-todo-parked.md)
Previous plans: [archive/](.) (still open there, for you: the four bills reviews, and bills criterion 1 in a browser on the Compose stack)

## Overview

Show the fee first, because it needs no Stripe and is useful alone. Then the Stripe client, then the pay-once logic, which is the risky part and
gets the most tests. The page comes last. You only need a Stripe account for the final check.

## Dependency Graph

```
P1 fee shown on the bill (rule, API, page)
 └── Checkpoint A: you see the fee section
P2 Stripe client, settings, test-key guard
 └── P3 payments table + POST /bills/{id}/payment, paying at most once   (needs P1, P2)
      └── P4 GET /bills/{id} asks Stripe: paid, checking
           └── P5 agree + Pay on the page, through HealthPortal
                └── P6 Compose setting, all criteria with a real test key, docs   (needs your key)
                     └── Checkpoint B: you pay a fee
```

P2 doesn't depend on P1. Everything else is in order.

## Architecture Decisions

- **`IPaymentProvider` has two methods:** create a session (amount, attempt id, return address → session id, url) and get one (→ open with its url, paid,
  complete but unpaid, expired). Stripe's types stay inside its implementation, so tests use a Moq double and CI needs no key.
- **The Stripe call happens outside any database transaction,** so a slow Stripe never holds a row lock. The order is: save the row with its attempt id,
  call Stripe with that id as the idempotency key, then save the session id. A crash between any two steps is safe to repeat.
- **Recording a payment is one conditional update** (`paid_at IS NULL`), called by both `GET` and `POST`, so it happens once whoever gets there first.
- **No key means no provider call.** `paymentsEnabled` is false, `POST` answers `503`, and an unfinished payment shows as `checking`.
- **The fee is worked out in one place,** `Fee.For(savedAmount)`. The page only displays what the API returns.

## Task List

### Phase 1: The fee
- [ ] P1: The fee on the bill page

### Checkpoint A
- [ ] Review the fee section with you

### Phase 2: Taking the payment
- [ ] P2: Stripe client and settings
- [ ] P3: Start a payment, at most once per bill
- [ ] P4: Find out whether it was paid
- [ ] P5: Agree and pay on the page

### Phase 3: Finish
- [ ] P6: Compose, all criteria, docs

### Checkpoint B: payments complete
- [ ] Spec criteria 1–11
- [ ] Review with you

## Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| A bill gets paid twice | High | Unique index, idempotency key, look at the old session before starting a new one, nothing started while Stripe is unreachable. Each has its own test (P3), then tried by hand (P6) |
| `Stripe.net` differs from the docs I read (`allowed_payment_method_types`, statuses) | Med | P2 checks the installed package before P3 builds on it |
| The fake provider behaves differently from Stripe | Med | P6 repeats the flow against real test mode, including two tabs and a declined card |
| A real key is used by mistake | High | WebAPI refuses to start unless the key is a test key (P2) |
| Stripe is slow, so the bill page is slow | Low | 5 second limit, no retries on page load, and it is only asked while a payment is unfinished |
| Norton blocks `docker build` here | Low | Compose is checked by CI on the next tag, as for `bills` |

## Open Questions

None.
