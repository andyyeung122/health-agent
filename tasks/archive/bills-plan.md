# Implementation Plan: bills

Source spec: [spec/SPEC-bills.md](../spec/SPEC-bills.md)
Task details: [tasks/todo.md](todo.md)
Previous plans: [archive/](archive/) (still open there, for you: identity's I11 and logging's L8 checks on the Compose stack)

## Overview

Owners come first, because everything else depends on "only my bills". Then the upload path is built end to end
(storage → WebAPI → HealthPortal → web), since it holds most of the risk. Line items and status follow as two
smaller slices, each through all three apps. Smoke test, accessibility and docs come last.

## Dependency Graph

```
B1 Owners, line-item table, migration; GET /bills shows only mine
 └── B2 File store (Azurite) + file type from content
      └── B3 WebAPI: upload, detail, download
           └── B4 HealthPortal: pass-through
                └── B5 web: upload form, empty state
                     └── B6 web: bill page, download
                          ├── B7 line items: WebAPI + HealthPortal ── B8 web
                          └── B9 status: WebAPI + HealthPortal ────── B10 web
                                                                      └── B11 stack smoke ── B12 a11y, criteria, docs
```

B7–B8 and B9–B10 don't depend on each other.

## Architecture Decisions

- **One migration** (B1) creates all of the spec's schema, including the line-item table, so the seeded rows are dealt with once.
  The placeholder defaults EF adds for new required columns are removed by hand: an insert without an owner must fail, not get a zero id.
- **`MyBills` is the only way into the table** from `BillsController`. A theory test runs every `{id}` endpoint as another user, and each later task adds its endpoint to it.
- **The file store is three methods** (`SaveAsync`, `OpenAsync`, `DeleteAsync`) over one private container, `bill-files`, which is created on save if missing.
- **Size is checked explicitly in WebAPI** (`file.Length` → `413`). `RequestSizeLimit` (11 MB) in WebAPI and HealthPortal is only a backstop,
  because the in-memory test server doesn't enforce it.
- **HealthPortal forwards rather than re-models.** One `ForwardAsync` in `ApiClient` sends method, path, body and content type, and one helper copies back
  the status, body and the download headers. Each route is still its own action, so nothing is reachable by accident. `GET /api/bills` stays as it is.
- **The upload form checks the size in the browser**, because Next.js rejects a body over `bodySizeLimit` before the action runs. WebAPI remains the authority.
- **Header on the new pages:** `@account/bills/[...path]/page.tsx` re-exports the existing account menu; without it, a reload of `/bills/*` would lose it.
- **Adding a line item locks the bill's row**, so the 100 limit and the `uploaded` rule hold under simultaneous requests. Status uses one conditional `UPDATE`.

## Task List

### Phase 1: My own bills, and uploads (backend)
- [x] B1: Owners, line-item table, migration
- [x] B2: File store and file type
- [x] B3: WebAPI upload, detail, download
- [x] B4: HealthPortal pass-through

### Checkpoint A: upload through the BFF
- [x] All suites green; curl through HealthPortal uploads a PDF and downloads the same bytes
- [ ] Review with you

### Phase 2: Upload in the browser
- [x] B5: Upload form, empty state, limits
- [x] B6: Bill page and download

### Checkpoint B: first complete flow
- [x] Spec criteria 1–4 and 7 in the dev loop, in a real browser with two users
- [ ] Review with you

### Phase 3: Line items and status
- [x] B7: Line items: WebAPI + HealthPortal
- [x] B8: Line items: web
- [x] B9: Status: WebAPI + HealthPortal
- [x] B10: Status: web

### Checkpoint C: full lifecycle
- [ ] Spec criteria 5 and 6 in the dev loop
- [ ] Review with you

### Phase 4: Stack, accessibility, docs
- [x] B11: Stack smoke test
- [x] B12: Accessibility, all criteria, docs

### Checkpoint D: bills complete
- [ ] Spec criteria 1–9; CI green on a tag (push and tag confirmed with you)
- [ ] Review with you

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| A file passes through four size limits (proxy, Server Action, HealthPortal, WebAPI); one too small cuts it off, and the proxy does so **silently** | High | Upload is built before everything else. B5 sends a 9 MB file through the real apps and compares bytes. |
| An endpoint forgets the owner check | High | `MyBills` plus the cross-user theory test covering every `{id}` route. |
| The migration deletes rows | Med | Only the four seeded ids, by id. Any other bill has no owner, so the migration stops with an error instead of deleting it. Tested on a database that has the seeds. |
| The storage SDK uses a newer API version than Azurite knows | Med | B2 meets it first. Fallback: Azurite's documented `--skipApiVersionCheck`. |
| Storage down: the SDK retries, so the user waits long for the `500` | Med | B3 measures it and sets retry and timeout options if it takes over about 10 s. |
| Port 10000 is in the range Windows hands out on this machine, so it may be taken now and then | Low | Clear error from Docker; retry. Free today. |
| Next.js streams `/bills/[id]`, so a missing bill may show the 404 page with status `200` | Low | The page is what the spec asks for; WebAPI and HealthPortal answer a real `404`. |
| Norton blocks `docker build` here | Med | As before: Compose checks run when you pause its scanning, or in CI. |

## Open Questions

None.
