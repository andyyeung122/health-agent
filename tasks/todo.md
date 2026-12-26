# Tasks: savings-finder

Source: [spec/SPEC-savings-finder.md](../spec/SPEC-savings-finder.md) · Plan: [tasks/plan.md](plan.md)

Done means: acceptance criteria met, new logic tested first, the suites of every app the task touches pass (`dotnet test` per solution;
in `web/`: `npm test`, `npx tsc --noEmit`, `npm run lint`, `npm run build`), and the work is committed. Nothing is pushed without asking.
Current docs are read before writing code against a library or a source. Automated tests never call a real source.

---

## Phase 1: Bills

### - [x] S1: Hospital help

**Description:** From a bill, "Look for savings" opens `/bills/[id]/savings` with the hospital lookup, all the way to CMS. Includes the shared parts: `/api/savings/*` in
HealthPortal, the rate limit, private logging, and the "We'll send" sentence.

**Acceptance criteria:**
- [x] A real nonprofit hospital shows its name, city, phone and the assistance sentence; other ownership shows the other sentence; no match and source down read differently.
- [x] The sentence follows the fields and matches the outgoing request, which holds only name and state; `%` and `_` are not wildcards; nothing is sent before Search.
- [x] No name or state in captured logs or alerts, on success and failure; the 21st lookup in a minute gets `429` and a clear message; no cookie `401`, no CSRF token `403`.

**Verify:** all three suites; one real lookup in the browser.
**Files:** `WebAPI/Savings/{ISavingsSources,CmsClient}.cs`, `WebAPI/Controllers/SavingsController.cs`, `WebAPI/Program.cs`, `HealthPortal/Controllers/SavingsController.cs`,
`web/app/bills/[id]/savings/page.tsx`, `web/app/actions/savings.ts`, `web/components/{HospitalSearch,WillSend}.tsx`, tests · **Dependencies:** none · **Scope:** L (one thin path through every layer)

---

### - [x] S2: Charge check

**Description:** Pick a line item or type an amount, enter code, state and setting; Medicare's figures appear next to the user's charge.

**Acceptance criteria:**
- [x] 73721, Illinois, office gives $1,265.69 and $129.26, "2024" and the source; national figures are shown too, and alone when the state has none.
- [x] "Hospital" shows the doctor's-part warning; both settings show that Medicare's amount isn't what the user owes.
- [x] A description is shown only for a letter-and-4-digits code, and is dropped in WebAPI, not just hidden on the page. The user's amount is never sent to WebAPI.

**Verify:** WebAPI and web suites; one real lookup in the browser.
**Files:** `CmsClient.cs`, `SavingsController.cs`, `web/components/ChargeCheck.tsx`, `web/app/bills/[id]/savings/page.tsx`, `web/app/actions/savings.ts`, tests · **Dependencies:** S1 · **Scope:** M

---

## Checkpoint A
- [ ] Try it on a bill, with you: is the wording clear?

---

## Phase 2: Medicines

### - [x] S3: Generic name and pharmacy cost

**Description:** `/medicines` in the header menu: a name becomes its generic (RxNav), then what pharmacies pay (NADAC).

**Acceptance criteria:**
- [x] "advil 200 mg tablet" gives ibuprofen 200 MG Oral Tablet, a price per tablet with its date, and the pharmacist and "not the shelf price" sentences.
- [x] A name with no strength asks for one; an unknown name says nothing was found; a generic typed directly works; pharmacy cost down still shows the generic.
- [x] The newest NADAC dataset is used, and the previous one while a new year's is empty. RxNav's credit line is on the page.

**Verify:** WebAPI, HealthPortal and web suites; real lookups in the browser.
**Files:** `WebAPI/Savings/{RxNavClient,NadacClient}.cs`, `SavingsController.cs`, `web/app/medicines/page.tsx`, `web/components/{MedicineSearch,AccountMenu}.tsx`, tests · **Dependencies:** S1 · **Scope:** M

---

### - [ ] S4: Delivered price from Cost Plus Drugs

**Needs you first:** read their terms of use in your browser, and whether they want a prescription for over-the-counter items.
Searched 2026-12-26, not settled: a search excerpt of their terms (not the page itself) licenses their apps for "personal, non-commercial use"; no terms for the API were found, nor an answer on over-the-counter items.

**Acceptance criteria:**
- [ ] The delivered total for 30 and 90 units comes first, then tablets, fee and shipping; it matches their API's own total. Matched by RxNorm id, never by name alone.
- [ ] Out of stock, not sold there, and unavailable each read differently, and none hides the other results.
- [ ] A product link to any other host is dropped.

**Verify:** WebAPI and web suites; a real lookup in the browser.
**Files:** `WebAPI/Savings/CostPlusClient.cs`, `SavingsController.cs`, `web/components/MedicineSearch.tsx`, tests · **Dependencies:** S3 · **Scope:** S

---

## Checkpoint B
- [ ] Look up a medicine, with you

---

## Phase 3: Store prices and finish

### - [ ] S5: Store and sale prices from Kroger

**Needs you first:** a free Kroger developer account, its rules read, and its id and secret saved with a command I'll give you.

**Acceptance criteria:**
- [ ] A ZIP code lists up to 5 stores; the chosen one gives up to 5 products with size, regular price and any sale price exactly as returned, cheapest per tablet first.
- [ ] No key: "Store prices aren't set up", and nothing else changes. No store chosen: nothing about the medicine goes to Kroger.
- [ ] The token is renewed when it expires; no secret, token, ZIP or term in any log.

**Verify:** WebAPI, HealthPortal and web suites; real lookups with your key.
**Files:** `WebAPI/Savings/KrogerClient.cs`, `Program.cs`, `SavingsController.cs`, `web/components/MedicineSearch.tsx`, `compose.yaml`, tests · **Dependencies:** S3 · **Scope:** M

---

### - [ ] S6: All criteria, source check script, docs

**Acceptance criteria:**
- [ ] `scripts/check-savings-sources.sh` reports each source as fine or changed. (Done for Medicare, RxNorm and NADAC; S4 and S5 add theirs.)
- [ ] Every success criterion ticked, or listed as not verified: axe in light and dark, keyboard, 360px, and logs of all apps searched for the terms used.
- [ ] `SPEC-savings-finder.md` and the capability map updated.

**Files:** `scripts/check-savings-sources.sh`, `spec/*.md`, fixes the checks turn up · **Dependencies:** S2, S4, S5 · **Scope:** S

---

## Checkpoint C: savings-finder complete
- [ ] Spec criteria 1–10
- [ ] Review with you
