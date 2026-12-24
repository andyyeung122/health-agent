> Parked 2026-12-24: `payments` is skipped for now (see spec/capability-map.md). Not started; no code was written.

# Tasks: payments

Source: [spec/SPEC-payments.md](../../spec/SPEC-payments.md) · Plan: [payments-plan-parked.md](payments-plan-parked.md)

Done means: acceptance criteria met, new logic tested first, the suites of every app the task touches pass (`dotnet test` per solution;
in `web/`: `npm test`, `npx tsc --noEmit`, `npm run lint`, `npm run build`), and the work is committed. Nothing is pushed without asking.
Stripe's and EF Core's current docs are read before writing code that uses them.

---

## Phase 1: The fee

### - [ ] P1: The fee on the bill page

**Description:** `Fee.For(savedAmount)`; `GET /bills/{id}` gains `fee` and `paymentsEnabled` (false for now); the page's "Our fee" section shows the no-fee and
"payments aren't set up" states, with how the fee was worked out and what the user keeps.

**Acceptance criteria:**
- [ ] The fee is right at $0, $2.49, $2.50, $612.50, $1,499.99, $1,500 and the largest amount; `fee` is `null` before `resolved`.
- [ ] The page shows the amount, the 20% or the cap, and "You keep"; no savings and tiny savings each get their own sentence.
- [ ] The Now block and the dashboard are unchanged.

**Verify:** WebAPI and web suites; look at it in the browser, light, dark and 360px.
**Files:** `WebAPI/Fee.cs`, `Controllers/BillsController.cs`, `web/components/FeeSection.tsx`, `web/app/bills/[id]/page.tsx`, `web/lib/types.ts`, tests · **Dependencies:** none · **Scope:** M

---

## Checkpoint A
- [ ] Review the fee section with you

---

## Phase 2: Taking the payment

### - [ ] P2: Stripe client and settings

**Description:** `Stripe.net` behind `IPaymentProvider`; `Payments:StripeSecretKey` and `Payments:WebBaseUrl`.

**Acceptance criteria:**
- [ ] WebAPI starts without a key; refuses to start with one that isn't `sk_test_…` or `rk_test_…`, or with a key but no `WebBaseUrl`. The message never contains the key.
- [ ] The request sent to Stripe holds only what the spec lists, is limited to cards, and carries the attempt id as its idempotency key (checked against a stub HTTP handler, not Stripe).
- [ ] Each Stripe answer maps to open, paid, complete but unpaid, or expired; a timeout or Stripe error becomes one "unavailable" exception with no key or session id in it.

**Verify:** WebAPI suites; the migration bundle's design-time start still works with only a connection string.
**Files:** `WebAPI/PaymentProvider.cs`, `Program.cs`, `WebAPI.csproj`, tests · **Dependencies:** none · **Scope:** S

---

### - [ ] P3: Start a payment, at most once per bill

**Description:** The `payments` table and `POST /bills/{id}/payment`, following "Paying at most once" in the spec.

**Acceptance criteria:**
- [ ] `200 { url }`, `400`, `404`, `409` and `503` as in the contract; someone else's bill is `404` and nothing changes.
- [ ] Two concurrent requests leave one row and use one attempt id; an open session is reused; an expired one is replaced; a paid one is recorded, then refused; nothing is started while Stripe is unreachable or a session is complete but unpaid.
- [ ] A failure after the row is saved, or after Stripe answers, is repaired by pressing Pay again, with the same attempt id.

**Verify:** WebAPI integration suite, including the migration on a database that already has bills, and the table's constraints.
**Files:** `Controllers/PaymentsController.cs`, `Models/Payment.cs`, `Data/AppDbContext.cs`, migration, tests · **Dependencies:** P1, P2 · **Scope:** M

---

### - [ ] P4: Find out whether it was paid

**Description:** `GET /bills/{id}` asks Stripe while a payment is unfinished, and records it when paid. `paymentsEnabled` becomes real.

**Acceptance criteria:**
- [ ] `due`, `checking` and `paid` as in the contract; `paid_at` is set once, even when `GET` and `POST` find out together.
- [ ] Stripe down or slow: the bill still loads within the 5 second limit, as `checking`.
- [ ] Stripe isn't asked for bills with no payment started or already paid, nor by the dashboard.

**Verify:** WebAPI integration suite.
**Files:** `Controllers/BillsController.cs`, the shared "record it" code from P3, tests · **Dependencies:** P3 · **Scope:** S

---

### - [ ] P5: Agree and pay on the page

**Description:** The checkbox and **Pay $122.50** button, the `checking` and `paid` states, the `payFee` action, and HealthPortal's route.

**Acceptance criteria:**
- [ ] Pay needs the checkbox; success sends the browser to Stripe's address; an error is announced and focus stays put.
- [ ] HealthPortal: no cookie `401`, no CSRF token `403`, body and answers passed through.
- [ ] axe clean in every state, light and dark; works by keyboard; no sideways scroll at 360px.

**Verify:** HealthPortal and web suites; browser run up to the point of leaving for Stripe.
**Files:** `HealthPortal/Controllers/BillsController.cs`, `web/components/FeeSection.tsx`, `web/app/actions/bills.ts`, `web/app/bills/[id]/page.tsx`, tests · **Dependencies:** P4 · **Scope:** M

---

## Phase 3: Finish

### - [ ] P6: Compose, all criteria, docs

**Description:** Compose passes `STRIPE_SECRET_KEY` through (empty by default). Every success criterion is run, those that need Stripe against real test mode.
Then `SPEC-bills.md` and `SPEC-payments.md` are updated.

**Needs you first:** a free Stripe account and its test key, saved with a command I'll give you.

**Acceptance criteria:**
- [ ] With the test key: success, declined card then retry, going back, closing the tab after paying, two tabs.
- [ ] Without it: the app and the CI smoke test still work.
- [ ] Every criterion ticked, or listed as not verified; no key, session id or amount in the logs.

**Files:** `compose.yaml`, `spec/*.md`, fixes the checks turn up · **Dependencies:** P5 · **Scope:** S

---

## Checkpoint B: payments complete
- [ ] Spec criteria 1–11
- [ ] Review with you
