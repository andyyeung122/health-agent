# Spec: savings-finder — V1

Status: DRAFT 2026-12-24
Module id: `savings-finder` (see [capability-map.md](capability-map.md)) · Depends on: `bills` (implemented)

## Objective

Give the user facts they can use to lower a medical cost, from official US government data. Three lookups, no AI:

1. **Hospital help:** is this hospital a nonprofit, which by federal law must have a written financial assistance policy?
2. **Charge check:** what does Medicare allow for this procedure in my state, next to what I was charged?
3. **Medicine check:** is there a generic for this brand, and what do pharmacies pay for it?

User stories:
- As a user with a bill, I look up the hospital and learn whether to ask for financial assistance, and which number to call.
- As a user, I compare one charge with the typical Medicare amount, so I have a figure to bring to the billing office.
- As a user, I look up a medicine or OTC item and see its generic and a fair-price reference.
- As a user, I see exactly what will be sent, and to whom, before I press Search.
- As a user, I'm told plainly when nothing was found, or when a number doesn't mean what I might think.

It does **not** find coupons or shop prices: no free official source for them exists (see Out of Scope).

## Sources (each one queried live on 2026-12-24; no keys or accounts)

| Lookup | Source | Gives | Freshness |
|---|---|---|---|
| Hospital | CMS Provider Data, *Hospital General Information* (`xubh-q36u`) | name, city, phone, ownership type | live |
| Charge | CMS *Medicare Physician & Other Practitioners by Geography and Service* | average charge and average Medicare-allowed amount, per code, national and per state, in an office or in a facility | calendar 2024, the newest; yearly |
| Medicine name → generic | NLM RxNav (RxNorm) | "advil 200 mg tablet" → ibuprofen 200 MG Oral Tablet, and its product codes | live |
| Medicine price | CMS NADAC, data.medicaid.gov | what pharmacies pay per tablet or unit, and whether it's OTC | weekly |

Example: a knee MRI (code 73721) in an Illinois office. Average charge $1,265.69, Medicare allows $129.26.

## What each result must say

These numbers are easy to misread, so the wording is part of the requirement:

- **Hospital.** Nonprofit: "Federal law requires this hospital to have a written financial assistance policy. Ask the billing office for it." Any other
  ownership: "It may still offer help. Ask." Never that the user qualifies. Several hospitals can match; the user picks theirs. No match isn't proof of anything.
- **Charge.** "Medicare's amount isn't what you owe. It's a reference you can use when you ask for a lower price." For care in a hospital or facility
  the figure covers **only the doctor's part**, not the hospital's own fee, and says so. The user chooses "office or clinic" or "hospital".
- **Medicine.** "What pharmacies pay, not the shelf price." Always with "Ask a pharmacist or doctor before switching."
- **Every result** shows the source's name with a link, and the date or year of its data.
- **Nothing found** says so and suggests what to change. A source that is down says that instead; the two are never mixed up.
- Results are suggestions. They never change a bill, its savings or its status.

## Privacy

- **The user approves each search.** Beside every Search button: "We'll send **73721** and **Illinois** to Medicare's public data site (cms.gov)", kept in step with the
  fields. Nothing is sent before the button is pressed; there is no search-as-you-type.
- **Only the lookup's own fields leave.** Never the user's name, email, account, bill number, amounts or free text from the bill. The one prefilled field is the hospital
  name, from the bill's provider; it can be edited, and shows in the sentence above.
- The request comes from our server, so the source doesn't see the user's browser or address.
- A medicine or a procedure can reveal a health condition. So searches travel in request bodies between our own apps, never in addresses, and terms appear in no log or alert.
- **Nothing is stored:** no search history and no saved results in V1.

## Contracts

WebAPI (Bearer). `POST` because the terms are sensitive; nothing is created.

| Endpoint | Request → `200` |
|---|---|
| `POST /savings/hospitals` | `{ name, state }` → `{ hospitals: [{ name, city, phone, nonprofit }], source }`, at most 10 |
| `POST /savings/charges` | `{ code, state, setting: "office" \| "facility" }` → `{ state: {averageCharge, medicareAllowed} \| null, national: {…} \| null, description?, source }` |
| `POST /savings/medicines` | `{ name }` → `{ brand?, generic?, unitPrice?, brandUnitPrice?, unit?, overTheCounter?, source }` |

- `source` is `{ name, url, asOf }`. Nothing found is a `200` with empty fields.
- `400` ValidationProblem · `429` more than 20 lookups a minute per user · `502` the source failed or took more than 10 seconds.
- The API never receives a bill id. The page itself puts the user's own charge next to the result.
- HealthPortal mirrors them under `/api/savings/...` (cookie + `X-CSRF-Token`).

| Field | Rule |
|---|---|
| hospital `name` | 3–100 characters after trimming; `%` and `_` are plain characters, not wildcards |
| `state` | one of the 50 states or DC |
| `code` | 5 digits, or 4 digits and a letter, or a letter and 4 digits |
| medicine `name` | 3–100 characters |

**Everything a source returns is untrusted:** parsed into typed fields, size-limited to 2 MB, shown as plain text, never as HTML or as a link. Links to sources are fixed in our code.

## Pages

| Route | Content |
|---|---|
| `/bills/[id]/savings` | reached by "Look for savings" on the bill. Hospital lookup, then charge check: pick one of the bill's line items (or type an amount), enter the code from the bill, state and setting; the result sits next to the user's charge |
| `/medicines` | the medicine check, in the header menu for signed-in users |

Existing design tokens, form styles and error boxes. Results are announced to screen readers. The code field explains where to find it: "a 5-character code on an
itemised bill. If yours has none, ask the provider for an itemised bill."

## Procedure codes and the AMA licence

Most procedure codes (CPT) belong to the American Medical Association, which says products containing them need a licence. So V1:

- **ships no code list and shows no CPT descriptions.** The user copies the code from their own bill. The public-domain codes (a letter and 4 digits) do show their description;
- keeps no codes in the database.

Whether even this needs a licence for a public product is **not settled by anything I found**. It must be answered by the AMA before `cloud` puts the app online.

## Tech Stack

No new packages, no database change, no new containers. WebAPI gets one typed `HttpClient` per site behind an `ISavingsSources` interface, and ASP.NET Core's built-in rate limiter.

- The NADAC dataset changes id every January, so WebAPI finds the newest one by title and remembers it for a day. The first days of a year may still use the old one, with its date shown.
- The Medicare dataset id and its year are pinned together in config, so the year on the page is always true. Updating them is a yearly job.
- RxNav allows 20 requests a second and asks for a credit line, shown on `/medicines`.

```
ApplicationServer/WebAPI/WebAPI/
  Controllers/SavingsController.cs     → the three lookups, validation, rate limit
  Savings/                             → ISavingsSources, CmsClient, MedicineClient
WebServer/HealthPortal/…/SavingsController.cs → forwards them
web/  app/bills/[id]/savings/page.tsx, app/medicines/page.tsx, app/actions/savings.ts,
      components/HospitalSearch.tsx, ChargeCheck.tsx, MedicineSearch.tsx (+ tests)
```

Commands are unchanged: see SPEC-foundation.md.

## Testing Strategy

- **Unit:** each client against saved real answers through a stub HTTP handler: found, empty, malformed, too large, slow, error status, a changed field name; exactly what is sent, field by field; wildcards escaped; New Year's change of dataset.
- **WebAPI integration** (fake sources): validation, `401`, `429`, `502`; found nothing against source down; **the search term and code appear in no captured log or alert**, including on failure.
- **HealthPortal:** no cookie `401`, no CSRF token `403`, bodies and answers passed through.
- **web:** the "We'll send" sentence follows the fields; nothing is sent before Search; each required sentence appears in its case; errors and results announced.
- **CI never calls the real sources.** `scripts/check-savings-sources.sh`, run by hand, checks that they still answer in the expected shape.

## Boundaries

- **Always:** show what is sent before sending; show source and date; keep terms out of addresses, logs and alerts; treat answers as untrusted.
- **Ask first:** any other source or site; sending any other field; saving searches; showing CPT descriptions.
- **Never:** scrape a website; send anything that identifies the user or the bill; say that a user qualifies, is overcharged, or should switch medicine; change a bill.

## Success Criteria

1. From a bill, looking up a real nonprofit hospital shows its ownership, phone number and the assistance sentence.
2. Code 73721, Illinois, office shows $1,265.69 and $129.26 with "2024" and the source, beside the user's own charge. "Hospital" shows the doctor's-part warning.
3. "advil 200 mg tablet" finds ibuprofen 200 MG Oral Tablet with a price per tablet, its date and the pharmacist sentence.
4. An unknown code, hospital and medicine each say nothing was found. With a source unreachable, the page says that instead, and the rest of the app is unaffected.
5. The sentence beside Search matches what is really sent, checked against the outgoing requests.
6. No search term in any app's log or alert email, on success or failure.
7. The 21st lookup in a minute is refused with a clear message.
8. No CPT description appears anywhere.
9. Every state passes axe in light and dark, works by keyboard alone, and doesn't scroll sideways at 360px.
10. All tests pass locally and in CI, and existing pages behave as before.

## Out of Scope (Deferred)

- **Shop prices, coupons and discount cards:** they come from commercial partners or from scraping, not from open data. A partner API would be its own delta.
- **Hospitals' own published prices:** required by law, but each hospital posts its own very large file. Its own delta.
- A link to each hospital's assistance policy: the only database I found is private (Dollar For).
- Hospital facility fees and inpatient stays; other medical products, such as crutches and monitors.
- Reading codes from the uploaded file, explaining them, drafting the request for a lower price → `agent`.
- Saving results with a bill.

## Decisions

1. **Government data only.** Free, stable, allowed, and nothing to sign up for. The cost: it gives references and arguments, not shop discounts.
2. **Nothing is stored,** which avoids keeping a list of someone's medicines.
3. **The user types the code.** Guessing it from words like "MRI" could compare the wrong procedure, and offering a list needs a licence.

## Open Questions

1. Is a reference price enough for medicines and OTC items in V1, or are shop prices and coupons essential? If essential, we need to find a commercial partner first.
2. Do both parts go in V1, or bills first and medicines right after?
