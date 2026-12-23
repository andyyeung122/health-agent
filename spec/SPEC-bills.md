# Spec: bills — V1

Status: IMPLEMENTED 2026-12-22 (criteria 2–9 verified; CI green on tag `v0.1.3`. Criterion 1 in the dev loop, and on the Compose stack through the API by CI's smoke test, but not yet in a browser on Compose)
Module id: `bills` (see [capability-map.md](capability-map.md)) · Depends on: `identity`, `logging` (both implemented)

## Objective

Turn the read-only demo dashboard into the user's own cases. A signed-in user uploads a medical bill
(PDF or photo) with its basic facts, lists its line items, and follows it through
`uploaded → reviewing → negotiating → resolved`. Every bill has one owner, and nobody else can see it, its
line items or its file. `payments` then charges its fee on resolved bills, and `agent` reads the files and line items.

User stories:
- As a user, I upload a bill with its provider, description, date of service and amount, and see it on my dashboard.
- As a new user, I see an empty dashboard that invites me to upload my first bill.
- As a user, I open a bill to see its facts, progress, line items and savings, and to download the file I uploaded.
- As a user, I add and remove line items while the bill is still `uploaded`.
- As a user, I never see another user's bills, even if I guess the address.
- As the person demoing the app, I move a bill to its next status and enter the savings (see Decision 1).

All data stays fictional. This is not a real HIPAA product: use made-up bills only.

## Flow

```
Upload
 Browser ──form + file──► Next.js Server Action ──multipart + X-CSRF-Token──► HealthPortal
                                                     (body passed through, not parsed) │ + Bearer
                                                                                       ▼
                 blob container `bill-files` ◄──1. store file── WebAPI: checks size, content, fields
                 (Azurite locally, Azure Blob in `cloud`)          2. insert bill (owner = token's `sub`)

Download
 Browser ──GET /bills/{id}/file──► Next.js route handler ──► HealthPortal ──► WebAPI: owner check, then streams the blob
```

- **The browser never talks to storage.** There are no public blobs and no signed (SAS) links: every download passes the owner check.
- **File first, row second.** If the insert fails, WebAPI deletes the file it just stored. A crash in between can leave an
  unreferenced file, never a bill without its file.
- **Storage or database down** → a generic `500` and an alert email, both already provided by `logging`.

## Contracts

WebAPI (Bearer). **Every query filters by the token's user**; someone else's bill gives `404`, the same as one that doesn't exist.

| Endpoint | Request → Response |
|---|---|
| `GET /bills` | → `200`: **my** bills, same JSON as today, newest `serviceDate` first |
| `GET /bills/{id}` | → `200` bill + `lineItems: [{ id, description, amount }]`, `demoControls` · `404` |
| `POST /bills` | multipart `providerName, description, serviceDate, billedAmount, file` → `201 { id }`, status `uploaded` · `400` ValidationProblem · `413` over the size limit |
| `GET /bills/{id}/file` | → `200` stream, `Content-Disposition: attachment; filename="bill-{id}.pdf"`, `X-Content-Type-Options: nosniff` · `404` |
| `POST /bills/{id}/line-items` | `{ description, amount }` → `201 { id }` · `400` · `404` · `409` if not `uploaded` |
| `DELETE /bills/{id}/line-items/{itemId}` | → `204` · `404` · `409` if not `uploaded` |
| `PATCH /bills/{id}/status` | `{ status, savedAmount? }` → `204` · `400` · `404` · `409` if it isn't the next step · **`404` for everyone unless `Bills:DemoControls` is `true`** |

HealthPortal mirrors each one under `/api/bills/...` (cookie; `X-CSRF-Token` on every mutation) and passes status codes and
ProblemDetails through. Bill detail also carries `demoControls` (WebAPI's setting), so the page knows whether to show them.

Validation (WebAPI is the authority; the form repeats it only for convenience):

| Field | Rule |
|---|---|
| `file` | required, 1 byte to **10 MB**; type decided by its **first bytes**, never by its name or `Content-Type`: PDF, JPEG or PNG |
| `providerName` / `description` | 1–200 / 1–500 characters after trimming |
| `serviceDate` | a date, not later than tomorrow UTC (time zones) |
| `billedAmount`, line item `amount` | 0.01 to 99,999,999.99, at most 2 decimals |
| line items | at most 100 per bill |

Status rules: only the next step, never back or skipping. `savedAmount` (0 to `billedAmount`) is optional on `negotiating`, **required**
on `resolved`, refused on `reviewing`. A resolved bill never changes again, because `payments` bases its fee on it. The update is conditional on
the old status, so two clicks at once can't move a bill two steps (the second gets `409`).

## Data Model

One migration, `AddBillOwnersAndLineItems`:

| Table | Change |
|---|---|
| `bills` | + `owner_id uuid NOT NULL` FK → `asp_net_users` (indexed, cascade); + `file_name text NOT NULL` (blob name), + `file_type text NOT NULL` with a CHECK (`application/pdf`, `image/jpeg`, `image/png`) |
| `bill_line_items` (new) | `id` int identity PK; `bill_id` FK (indexed, cascade); `description text NOT NULL`; `amount numeric(10,2) NOT NULL CHECK (amount > 0)` |

- **The 4 seeded demo bills are deleted** by the migration. They have no owner and no file, and no endpoint has ever
  created another bill, so nothing a user made is lost.
- Blob names are random (`{guid}`), so they say nothing about the user or the bill. The original file name isn't kept: it can hold personal data
  ("jane-doe-mri.pdf") and nothing needs it.

## Pages

| Route | Content |
|---|---|
| `/` | as today, plus an "Upload a bill" link; each provider name links to its bill; with no bills, an empty state with the same link |
| `/bills/new` | the upload form: labelled fields, accepted types and size stated, errors with `role="alert"`; typed fields survive an error (browsers never refill a file field, so the file is chosen again). The form checks the 10 MB limit before sending: Next.js rejects a bigger body before our code runs, which would show the error page instead |
| `/bills/[id]` | facts, progress, savings, file download, line items with their total, add/remove forms while `uploaded`; demo controls if enabled; `404` page for a bill that isn't mine |

`proxy.ts` sends visitors without a cookie from `/bills/*` to `/sign-in`, like `/`. The CSRF token travels in a hidden field, as in sign-out.

## Tech Stack

| Where | Additions |
|---|---|
| WebAPI | `Azure.Storage.Blobs` 12.30.x behind `IBillFileStore` (save, open, delete); `BillFiles:ConnectionString`, required at startup |
| WebAPI tests | `Testcontainers.Azurite` 4.17.0, same version as the Postgres module |
| Local storage | **Azurite** `mcr.microsoft.com/azure-storage/azurite:3.38.0`, blob service only. Its account key is a public constant from Microsoft's docs, not a secret |
| Next.js | `serverActions.bodySizeLimit` and `proxyClientMaxBodySize` both `11mb`: 10 MB plus the form around it. The defaults are 1 MB, and 10 MB **with silent truncation** |
| HealthPortal | no new packages |

## Commands

```bash
docker compose up -d db storage       # storage: Azurite on localhost:10000, for the native dev loop
dotnet ef migrations add AddBillOwnersAndLineItems --project ApplicationServer/WebAPI/WebAPI --output-dir Data/Migrations
dotnet ef database update --project ApplicationServer/WebAPI/WebAPI
# everything else (four terminals, build, test, lint) is unchanged: see SPEC-foundation.md
```

## Project Structure

```
ApplicationServer/WebAPI/WebAPI/
  Controllers/BillsController.cs        → list, detail, upload, file, line items, status
  BillFileStore.cs                      → IBillFileStore + the Azure Blob implementation
  BillFileType.cs                       → file type from the first bytes
  Models/Bill.cs, BillLineItem.cs       → OwnerId, FileName, FileType; line items
WebServer/HealthPortal/HealthPortal/
  Controllers/BillsController.cs, ApiClient.cs → the same endpoints under /api/bills
web/
  app/bills/new/page.tsx, app/bills/[id]/page.tsx, app/bills/[id]/file/route.ts
  app/actions/bills.ts                  → uploadBill, addLineItem, removeLineItem, advanceStatus
  components/UploadBillForm.tsx, LineItems.tsx, StatusControls.tsx (+ tests)
```

## Code Style

Same conventions as before. Ownership is one shared query, so an endpoint can't forget it:

```csharp
// Someone else's bill is indistinguishable from a missing one.
private IQueryable<Bill> MyBills => db.Bills.Where(b => b.OwnerId == UserId);

var bill = await MyBills.SingleOrDefaultAsync(b => b.Id == id, ct);
if (bill is null) return NotFound();
```

## Testing Strategy

- **WebAPI integration** (real Postgres and Azurite):
  - upload → list → detail → download returns the same bytes; a new user's list is empty;
  - **ownership: for each endpoint with an `{id}`, user B gets `404` on user A's bill and nothing changes**;
  - a text file named `.pdf` with a PDF `Content-Type` → `400`, and nothing is stored; 10 MB passes, one byte more is refused;
  - each field rule; line items refused with `409` after `uploaded`; the status rules, including two concurrent updates (one `204`, one `409`);
  - `Bills:DemoControls` off → `PATCH` gives `404`;
  - the insert fails → the stored file is deleted (`IBillFileStore` double);
  - migrating a database that holds the seeded bills works and removes them.
- **WebAPI unit:** `BillFileType` for each type, an empty file and a truncated header.
- **HealthPortal:** no cookie → `401`; mutation without the CSRF token → `403`; upload body and `Content-Type` reach WebAPI unchanged, with the Bearer token; status codes and ProblemDetails pass through.
- **web (Vitest):** the upload form's labels and errors; line items with total, and no add/remove once past `uploaded`; the empty state; `redirectFor` on `/bills/*`.
- **CI `stack` job:** `stack-smoke.sh` uploads a tiny PDF, then finds that bill in `/bills` and downloads it (it looked for the seeded "Northgate Imaging" until now).

## Boundaries

- **Always:** filter by owner in the query itself; decide the file type from its content; send downloads as attachments with `nosniff`;
  keep the blob container private; keep file names, bill contents and amounts out of logs.
- **Ask first:** new file types or a higher size limit; letting anyone but the owner see a bill; adding roles; changing a resolved bill; packages beyond those listed.
- **Never:** public blobs or SAS links; the user's file name in a path, header or log; real medical bills as test data; `Bills:DemoControls` on in a real environment.

## Success Criteria

1. In the browser (Compose stack), a new user sees the empty state, uploads a PDF, and lands on the bill's page; the dashboard lists it as `Uploaded · step 1 of 4`.
2. Downloading it returns a byte-identical file. A 9 MB photo also survives the whole path.
3. A renamed `.txt` and an 11 MB file each show a clear error on the form, keep the typed fields, and store nothing.
4. Signed in as a second user, the first user's `/bills/{id}` and `/bills/{id}/file` show the 404 page, and WebAPI answers `404` for every endpoint.
5. Line items can be added and removed while `uploaded`, their total is right, and both controls disappear after that.
6. With demo controls on, a bill goes step by step to `resolved` with its savings on the dashboard. With them off, no controls show and the endpoint gives `404`.
7. The file isn't reachable without signing in, including by asking storage directly for the blob's address without credentials.
8. The upload form and bill page work with the keyboard alone, and axe reports no violations on `/`, `/bills/new` and `/bills/[id]`.
9. All tests pass locally and in CI (tag run), including the updated `stack` smoke test.

Verified 2026-12-22, in the native dev loop (Development settings) unless noted:

- [ ] 1. Done in the dev loop (empty state, upload, bill page, `Uploaded · step 1 of 4`). On Compose, CI's smoke test uploads, lists and downloads through the API (`v0.1.3`). **Not yet in a browser on Compose**: Norton's TLS scanning breaks `docker build` on the dev machine.
- [x] 2. A 2 MB PDF, a 9 MB PDF and a 9 MB PNG came back byte-identical. The smoke script also compares bytes, against Production-mode apps.
- [x] 3. Renamed `.txt`: WebAPI's message on the form, fields kept, nothing stored. 11 MB: refused in the browser with no request sent.
- [x] 4. Second user: the 404 page for both addresses; WebAPI `404` on all five per-bill routes (integration theory), and the list shows only your own.
- [x] 5. Add two, remove one, total right; controls gone from `reviewing` on (browser and tests).
- [x] 6. On: `uploaded` → `resolved` with savings on the dashboard. Off (`Bills__DemoControls=false`): no panel, and the BFF route gives `404` with a valid session and CSRF token.
- [x] 7. Signed out: page and file route redirect to sign-in. Anonymous blob `GET` refused (test against Azurite; the Compose `storage` container answered `403`).
- [x] 8. Keyboard only: upload (the file dialog opens on Enter), add and remove line items, every status step. After Remove or a status move, focus goes
  to the "Line items" heading or the bill's progress rather than the page body. axe-core 4.14.1 (all default rules): no violations on `/` (empty and with a bill),
  `/bills/new` (blank and with an error), `/bills/[id]` (no items, items, each status, a refused move, resolved) and the 404 page, light and dark.
- [x] 9. All suites pass locally; CI green on `v0.1.3` (all three jobs). `v0.1.2` failed first: the migration bundle tripped over WebAPI's startup checks, fixed in `0ec856f`.

## Changes to delivery

- `compose.yaml`: new `storage` service (Azurite) with a named volume, published on **127.0.0.1:10000** only, for the native dev loop, as `db` is;
  `api` gets `BillFiles__ConnectionString` and `Bills__DemoControls: true`.
- CI: only the smoke script changes. Testcontainers starts Azurite for the `dotnet` job.
- The parked `cloud` delta adds a storage account (private container, no public access) and access through the managed identity instead of a connection string.

## Out of Scope (Deferred)

- An advocate/admin role and console, which would replace the demo controls: its own delta.
- Editing or deleting a bill: a mistake means uploading again. Several files per bill.
- Reading facts or line items from the file automatically → `agent`.
- Procedure codes (CPT) on line items, and checking that line items add up to the billed amount → `agent`, which flags errors.
- Emails when a status changes; a status history with dates.
- Virus scanning: Microsoft Defender for Storage in `cloud`. Until then files are only ever downloaded by the person who uploaded them.
- HEIC photos (iPhone default), image previews, removing location data from photos.
- Paging and search on the dashboard; per-user storage quotas and rate limits.
- A visual design pass → its own delta, right after this module. (Done: [SPEC-design.md](SPEC-design.md). The bill page now leads with the Now amount, and progress reads `Step 1 of 4: Uploaded`.)

## Decisions

1. **Status is moved by the owner, through demo controls** behind `Bills:DemoControls` (off by default, on in development and Compose). In the real
   product an advocate does this; without that role yet, nothing could ever reach `resolved` and `payments` would have nothing to charge. The switch keeps
   "users set their own savings" out of any real environment.
2. **Seeded bills go** rather than being copied to each new user: real uploads make demo rows confusing, and a copy would need fake files.
3. **Files pass through the apps** instead of going straight to storage with signed links. It costs some memory and bandwidth, which is fine at 10 MB, and keeps one place that checks ownership.
4. **The user types in the facts.** Reading them from the file is the `agent` module's job.

## Open Questions

None. Settled on approval (2026-12-21): demo controls rather than an advocate role (Decision 1), and the visual design
pass that `SPEC-foundation.md` promised comes as its own delta right after this module.
