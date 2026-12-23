# Tasks: bills

Source: [spec/SPEC-bills.md](../spec/SPEC-bills.md) · Plan: [tasks/plan.md](plan.md)

Done means: acceptance criteria met, the task's tests written first and passing, all existing
tests still pass (every `dotnet test --solution`, `npm test --prefix web`), and the work is
committed. Nothing is pushed without asking.

---

## Phase 1: My own bills, and uploads (backend)

### - [x] B1: Owners, line-item table, migration

**Description:** `Bill` gains `OwnerId`, `FileName`, `FileType`; new `BillLineItem`. Remove the `HasData` seeds. Migration
`AddBillOwnersAndLineItems` (delete the seeds, then add the columns; strip EF's placeholder defaults). `GET /bills` reads through `MyBills`.
Tests that relied on the seeds insert their own bills through one fixture helper. `stack-smoke.sh` expects `[]` for a new user until B11.

**Acceptance criteria:**
- [x] Integration: a new user gets `[]`; users A and B each see only their own bills, newest service date first, JSON unchanged.
- [x] Integration: a database at `AddMfa` with the 4 seeds migrates to zero bills; one with an extra ownerless bill fails and keeps it.
- [x] Integration: Postgres rejects a bill without an owner, an unknown `file_type`, and a line item with amount 0; deleting a user deletes their bills and line items.

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`

**Files:** `Models/Bill.cs`, `Models/BillLineItem.cs`, `Data/AppDbContext.cs`, migration, `Controllers/BillsController.cs`, `PostgresFixture.cs`, `BillsEndpointTests.cs`, `BillConstraintTests.cs`, `scripts/stack-smoke.sh` · **Scope:** M

---

### - [x] B2: File store and file type

**Description:** `BillFileType.Detect(first bytes)` → PDF, JPEG, PNG or null. `IBillFileStore` with the Azure Blob implementation
(`Azure.Storage.Blobs`), private container `bill-files`. `BillFiles:ConnectionString` required at startup: `UseDevelopmentStorage=true` in
Development. `compose.yaml`: `storage` service (Azurite, blob only, named volume, `127.0.0.1:10000`) and the setting on `api`. The test fixture starts Azurite.

**Acceptance criteria:**
- [x] Unit: each type is recognised; empty, truncated and text content are not.
- [x] Integration (Azurite): save → open returns the same bytes; delete → gone; reading the blob's address without credentials is refused.
- [x] No connection string → the app refuses to start with a clear error; `docker compose config` publishes 10000 on 127.0.0.1 only.

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`; `docker compose up -d storage`

**Files:** `BillFileType.cs`, `BillFileStore.cs`, `Program.cs`, `appsettings.Development.json`, csproj ×2, `PostgresFixture.cs`, `compose.yaml`, tests · **Scope:** M

---

### - [x] B3: WebAPI upload, detail, download

**Description:** `POST /bills`, `GET /bills/{id}`, `GET /bills/{id}/file` per the spec's contract and validation table. The file is stored first; if the insert fails, it is deleted.

**Acceptance criteria:**
- [x] Integration: upload → list → detail → download is byte-identical, with `attachment; filename="bill-{id}.pdf"` and `nosniff`; exactly 10 MB passes, one byte more → `413`.
- [x] Integration: every field rule → `400` naming the field; text renamed `.pdf` with a PDF content type → `400`; in both cases nothing is stored.
- [x] Integration: another user's bill → `404` on detail and file (start of the cross-user theory); insert fails → stored file deleted; storage down → generic `500`, with the wait measured. *(39.6 s with the SDK's default retries; now 2 retries with short pauses, asserted under 10 s)*

**Verification:** `dotnet test --solution ApplicationServer/WebAPI/WebAPI.slnx`

**Files:** `Controllers/BillsController.cs`, `BillsEndpointTests.cs`, `BillUploadTests.cs` (new) · **Scope:** M

---

### - [x] B4: HealthPortal pass-through

**Description:** `ApiClient.ForwardAsync` and the actions for `POST /api/bills`, `GET /api/bills/{id}`, `GET /api/bills/{id}/file`. Bodies are streamed, not parsed.

**Acceptance criteria:**
- [x] Integration (stub WebAPI): body and `Content-Type` (with its boundary) arrive unchanged with the Bearer token; `201`/`400`/`404`/`413` and their bodies come back unchanged.
- [x] Integration: the download keeps `Content-Type`, `Content-Disposition` and `nosniff`.
- [x] Integration: no cookie → `401`; upload without the CSRF token → `403` and WebAPI is not called; WebAPI unreachable → `502`.

**Verification:** `dotnet test --solution WebServer/HealthPortal/HealthPortal.slnx`

**Files:** `ApiClient.cs`, `Controllers/BillsController.cs`, `IntegrationTests/BillsTests.cs` (new) · **Scope:** S

---

## Checkpoint A: upload through the BFF
- [x] All suites green; curl through HealthPortal uploads a PDF and downloads the same bytes
- [ ] Review with you

---

## Phase 2: Upload in the browser

### - [x] B5: Upload form, empty state, limits

**Description:** `/bills/new` with `UploadBillForm` and the `uploadBill` action (relays the multipart form with the CSRF token, then redirects to the bill).
Size limits in `next.config.ts` (`11mb`, both). `redirectFor` and the proxy matcher cover `/bills/*`. Account menu on `/bills/*`. Dashboard: upload link and empty state.

**Acceptance criteria:**
- [x] Vitest: every field has a label; a server error shows in `role="alert"` and typed values stay; a file over 10 MB is refused before sending; the empty state links to `/bills/new`; `redirectFor("/bills/new")` without a session → `/sign-in`.
- [x] Browser: a 9 MB file goes through all four apps and is stored byte for byte.
- [x] Browser: a renamed `.txt` and an 11 MB file each show a clear message on the form.

**Verification:** `npm test --prefix web`; `npm run build --prefix web`; dev loop in the browser

**Files:** `app/bills/new/page.tsx`, `app/actions/bills.ts`, `components/UploadBillForm.tsx`, `components/BillTable.tsx`, `app/page.tsx`, `next.config.ts`, `proxy.ts`, `lib/redirects.ts`, `@account/bills/[...path]/page.tsx`, tests · **Scope:** M

---

### - [x] B6: Bill page and download

**Description:** `/bills/[id]`: facts, progress, savings, download link; `notFound()` for a `404`. `/bills/[id]/file` route handler streams the file with its headers. Dashboard rows link to the bill.
`Progress` is reused from `BillTable`.

**Acceptance criteria:**
- [x] Vitest: provider names link to `/bills/{id}`.
- [x] Browser: upload → the bill's page → download gives the original bytes; reload keeps the header's account menu.
- [x] Browser: a second user, and a made-up id, get the 404 page for both addresses; signed out → `/sign-in`.

**Verification:** `npm test --prefix web`; `npm run build --prefix web`; dev loop in the browser

**Files:** `app/bills/[id]/page.tsx`, `app/bills/[id]/file/route.ts`, `components/BillTable.tsx`, `lib/bff.ts`, `lib/types.ts`, tests · **Scope:** M

---

## Checkpoint B: first complete flow
- [x] Spec criteria 1–4 and 7 in the dev loop, in a real browser with two users
- [ ] Review with you

---

## Phase 3: Line items and status

### - [x] B7: Line items: WebAPI + HealthPortal

**Description:** `POST` and `DELETE` line-item endpoints in both apps; adding locks the bill's row. Bill detail returns the items in the order they were added.

**Acceptance criteria:**
- [x] Integration: add → in detail → remove; each field rule → `400`; past `uploaded` → `409`; the 101st → `400`, including two adds at once at 99.
- [x] Integration: both routes join the cross-user theory (`404`, nothing changed); an item id from another of my bills → `404`.
- [x] HealthPortal: both routes forward, and need the cookie and the CSRF token.

**Verification:** `dotnet test --solution` for WebAPI and HealthPortal

**Files:** both `BillsController.cs`, `LineItemTests.cs` (new), HealthPortal `BillsTests.cs` · **Scope:** M

---

### - [x] B8: Line items: web

**Description:** `LineItems` on the bill page: table with total, add form and a remove button per row while `uploaded`; actions `addLineItem`, `removeLineItem`.

**Acceptance criteria:**
- [x] Vitest: rows and total in USD (added in cents, so 0.10 + 0.20 is 0.30); remove buttons name their item; no controls once past `uploaded`; errors in `role="alert"`.
- [x] Browser: add two, remove one, and the total follows.

**Verification:** `npm test --prefix web`; dev loop in the browser

**Files:** `components/LineItems.tsx`, `app/actions/bills.ts`, `app/bills/[id]/page.tsx`, test · **Scope:** S

---

### - [x] B9: Status: WebAPI + HealthPortal

**Description:** `PATCH /bills/{id}/status` behind `Bills:DemoControls` (on in Development and Compose), as one conditional update; `demoControls` in bill detail; the HealthPortal route.

**Acceptance criteria:**
- [x] Integration: `uploaded → reviewing → negotiating → resolved` with savings; skipping, going back and changing a resolved bill → `409`; the spec's `savedAmount` rules → `400`.
- [x] Integration: two simultaneous updates → one `204`, one `409`; setting off or missing → `404`, nothing changed; joins the cross-user theory.
- [x] HealthPortal: forwards, and needs the cookie and the CSRF token.

**Verification:** `dotnet test --solution` for WebAPI and HealthPortal

**Files:** both `BillsController.cs`, `appsettings.Development.json`, `compose.yaml`, `BillStatusTests.cs` (new), HealthPortal `BillsTests.cs` · **Scope:** M

---

### - [x] B10: Status: web

**Description:** `StatusControls` on the bill page, labelled as a demo control: one button for the next step, with a savings field where the rules allow it; action `advanceStatus`.

**Acceptance criteria:**
- [x] Vitest: the right next step per status; savings required for `resolved`; nothing rendered when resolved or when `demoControls` is false.
- [x] Browser: a bill goes to `resolved` and the dashboard shows its savings; with the setting off, no controls.

**Verification:** `npm test --prefix web`; dev loop in the browser

**Files:** `components/StatusControls.tsx`, `app/actions/bills.ts`, `app/bills/[id]/page.tsx`, test · **Scope:** S

---

## Checkpoint C: full lifecycle
- [x] Spec criteria 5 and 6 in the dev loop
- [ ] Review with you

---

## Phase 4: Stack, accessibility, docs

### - [x] B11: Stack smoke test

**Description:** `stack-smoke.sh` uploads a tiny PDF, finds it in `/bills`, downloads it and compares.

**Acceptance criteria:**
- [x] Passes in the curl container against Production-mode apps on the host; fails if the download differs.
- [x] Passes on the Compose stack (locally if Norton allows, otherwise in CI on a tag you confirm). CI on `v0.1.3`.

**Files:** `scripts/stack-smoke.sh` · **Scope:** XS

---

### - [x] B12: Accessibility, all criteria, docs

**Description:** axe and keyboard-only checks on `/`, `/bills/new`, `/bills/[id]`. Run every success criterion. Update `SPEC-foundation.md` and
`SPEC-identity.md` (seeded bills, commands), `SPEC-delivery.md` (storage service) and the cloud delta note; mark `SPEC-bills.md` implemented, naming anything unverified.

**Acceptance criteria:**
- [x] axe reports no violations on the three pages, with and without content; upload, line items and status work by keyboard.
- [x] Every spec criterion is ticked or listed as unverified.

**Files:** `spec/*.md`, fixes the checks turn up · **Scope:** S

---

## Checkpoint D: bills complete
- [x] Spec criteria 1–9; CI green on a tag (push and tag confirmed with you). `v0.1.3` green; criterion 1's browser pass on Compose is left to you (see SPEC-bills).
- [ ] Review with you
