# Tasks: design pass

Source: [spec/SPEC-design.md](../spec/SPEC-design.md) · Plan: [tasks/plan.md](plan.md)

Done means: acceptance criteria met, new logic tested first, `npm test`, `npx tsc --noEmit`, `npm run lint` and `npm run build` pass in `web/`,
and the work is committed. Only `web/` changes, so the .NET suites aren't rerun. Nothing is pushed without asking.

---

## Phase 1: The look

### - [x] D1: Tokens, typeface, header, shared styles

**Description:** The spec's colour tokens (light and dark), the type scale and one focus ring in `globals.css`; the Arial rule goes. Atkinson
Hyperlegible Next replaces Geist and Geist Mono. Header and account menu restyled. `components/styles.ts` holds the button, input and error styles.

**Acceptance criteria:**
- [x] In the browser, body text computes to Atkinson Hyperlegible Next, digits all measure the same width with `tabular-nums`, and nothing is requested from Google.
- [x] Header fits 360px without sideways scrolling, with a long email address.
- [ ] Focus ring visible on links, buttons and inputs, at least 3:1 in both modes. (Contrast calculated: 13:1 light, 8.8:1 dark. Seeing it on every control is part of D6.)

**Files:** `app/globals.css`, `app/layout.tsx`, `components/styles.ts`, `components/AccountMenu.tsx` · **Dependencies:** none · **Scope:** S

---

### - [x] D2: Dashboard

**Description:** Four-step progress track labelled `Step 2 of 4: Reviewing`; the table restyled, stacked below 640px with explicit roles; savings in green; empty state.

**Acceptance criteria:**
- [x] Unit: the four progress labels; the table keeps its roles and headers; the existing empty-state and link tests pass.
- [x] Browser: at 360px each bill is a stacked block, nothing scrolls sideways, and the accessibility tree still shows a table.

**Files:** `components/BillTable.tsx`, `components/BillTable.test.tsx`, `app/page.tsx` · **Dependencies:** D1 · **Scope:** S

---

### - [x] D3: Bill page and the Now block

**Description:** `BillAmounts` shows Now in its three states (no savings yet, savings applied, $0 savings). The page header, facts and progress restyled around it.

**Acceptance criteria:**
- [x] Unit: each state's text and screen-reader sentence; Now is exact in cents (685.10 − 0.20 shows $684.90); $0 savings strike nothing out.
- [x] Browser: applying savings with the demo controls changes Now from ink to green, with "Savings applied", without a reload; focus still lands on the progress.

**Files:** `components/BillAmounts.tsx` (+ test), `app/bills/[id]/page.tsx` · **Dependencies:** D2 · **Scope:** S

---

## Checkpoint A: the direction
- [x] Screenshots of dashboard and bill page (before and after savings), light and dark, 1280px and 360px
- [ ] Review with you before the rest is restyled

---

## Phase 2: Everything else

### - [ ] D4: Upload form, line items, demo controls

**Description:** Restyle the three with the tokens and shared styles. Demo controls keep their dashed outline. No change to behaviour or button names.

**Acceptance criteria:**
- [ ] Existing tests pass unchanged, including the focus moves and kept values.
- [ ] Browser: usable at 360px; error states readable in light and dark.

**Files:** `components/UploadBillForm.tsx`, `components/LineItems.tsx`, `components/StatusControls.tsx`, `app/bills/new/page.tsx` · **Dependencies:** D1 · **Scope:** S

---

### - [ ] D5: Sign-in, sign-up, code step, about, error, 404

**Description:** Restyle the remaining pages. New `app/not-found.tsx` with a link to the dashboard.

**Acceptance criteria:**
- [ ] Existing form tests pass unchanged.
- [ ] Browser: a made-up address and someone else's bill both show the new 404 page; `/about` stays static in the build output.

**Files:** `components/AuthForm.tsx`, `components/VerifyCodeForm.tsx`, `app/about/page.tsx`, `app/error.tsx`, `app/not-found.tsx` · **Dependencies:** D1 · **Scope:** S

---

### - [ ] D6: All criteria, screenshots, docs

**Description:** Run every success criterion, share the screenshots, then note the design in `SPEC-foundation.md` and `SPEC-bills.md` and mark the delta implemented.

**Acceptance criteria:**
- [ ] No raw palette colours or `dark:` left outside tests; axe clean on every page and state in criterion 3, light and dark; the B12 keyboard run passes.
- [ ] Screenshots shared before the last commit; every criterion ticked or listed as unverified.

**Files:** `spec/*.md`, fixes the checks turn up · **Dependencies:** D4, D5 · **Scope:** S

---

## Checkpoint B: design complete
- [ ] Spec criteria 1–8
- [ ] Review with you
