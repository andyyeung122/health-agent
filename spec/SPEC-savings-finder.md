# Spec: savings-finder — V1

Status: APPROVED 2026-12-24
Module id: `savings-finder` (see [capability-map.md](capability-map.md)) · Depends on: `bills` (implemented)

## Objective

Help the user lower a medical cost, using official US government data and two sellers' own price APIs. Three lookups, no AI:

1. **Hospital help:** is this hospital a nonprofit, which by federal law must have a written financial assistance policy?
2. **Charge check:** what does Medicare allow for this procedure in my state, next to what I was charged?
3. **Medicine check:** is there a generic for this medicine or OTC item, and where is it cheapest: delivered from Cost Plus Drugs, or at a Kroger-owned store, on sale or not?

User stories:
- As a user with a bill, I look up the hospital and learn whether to ask for financial assistance, and which number to call.
- As a user, I compare one charge with the typical Medicare amount, so I have a figure to bring to the billing office.
- As a user, I look up a medicine or OTC item and see its generic, real prices including sale prices, and a fair-price reference.
- As a user, I see exactly what will be sent, and to whom, before I press Search.
- As a user, I'm told plainly when nothing was found, or when a number doesn't mean what I might think.

It does **not** find coupons, and it never scrapes a website (Decision 1).

## Sources

| Lookup | Source | Gives | Freshness |
|---|---|---|---|
| Hospital | CMS Provider Data, *Hospital General Information* (`xubh-q36u`) | name, city, phone, ownership type | live |
| Charge | CMS *Medicare Physician & Other Practitioners by Geography and Service* | average charge and average Medicare-allowed amount, per code, national and per state, in an office or in a facility | calendar 2024, the newest; yearly |
| Medicine name → generic | NLM RxNav (RxNorm) | "advil 200 mg tablet" → ibuprofen 200 MG Oral Tablet, and its product codes | live |
| Medicine price | CMS NADAC, data.medicaid.gov | what pharmacies pay per tablet or unit, and whether it's OTC | weekly |
| Delivered price | Cost Plus Drugs pricing API (`api.costplusdrugs.com`, no key) | price per unit, dispensing fee, shipping, in stock; carries the RxNorm id, so it matches the generic exactly | live |
| Store price | Kroger Products and Locations APIs (free account, client id and secret) | regular and sale price at one store, for Kroger-owned chains | live |

All were queried live on 2026-12-24 except Kroger's, which need the account.

Example: a knee MRI (code 73721) in an Illinois office. Average charge $1,265.69, Medicare allows $129.26.
Example: generic Zyrtec, 30 tablets from Cost Plus Drugs. Tablets $0.45, fee $5.00, shipping $5.25: **$10.70 delivered**.

**Not confirmed, to be settled before the code that depends on it is written:**
- Cost Plus Drugs: its API documentation asks for no key and states no terms; its website refuses automated visits, so you'd need to read its terms of use in a browser.
  Also whether it wants a prescription for items sold over the counter.
- Kroger: the rules I read (compare prices with other shops: allowed; change a returned name or price, or build a database: not allowed) came from a beta copy. Read the
  current ones when the account is made.

## What each result must say

These numbers are easy to misread, so the wording is part of the requirement:

- **Hospital.** Nonprofit: "Federal law requires this hospital to have a written financial assistance policy. Ask the billing office for it." Any other
  ownership: "It may still offer help. Ask." Never that the user qualifies. Several hospitals can match; the user picks theirs. No match isn't proof of anything.
- **Charge.** "Medicare's amount isn't what you owe. It's a reference you can use when you ask for a lower price." For care in a hospital or facility
  the figure covers **only the doctor's part**, not the hospital's own fee, and says so. The user chooses "office or clinic" or "hospital".
- **Medicine.** Always with "Ask a pharmacist or doctor before switching."
  - **The match:** RxNav always offers something ("asprin 81 mg" gives acetaminophen, "advil 300 mg" gives Advil 200 mg). So weak matches, and products without the strength that was typed, count as nothing found.
    A matched generic *name* doesn't mean a generic is sold: with no pharmacy cost, the page says it may not be sold yet.
  - **Cost Plus Drugs:** the delivered total first, then its parts, for 30 and 90 units. Never the unit price alone. "It may ask for a prescription, even for something sold over the counter."
  - **Kroger:** store name, product, size, and price exactly as returned. A sale shows both prices ("$8.99, now $6.49"). Up to 5 products, cheapest per tablet first; that figure is
    ours, labelled so, and left out when the size can't be read. "Prices can change; check at the store."
  - **Pharmacy cost:** "What pharmacies pay, not the shelf price."
- **Every result** shows the source's name with a link, and the date or year of its data.
- **Nothing found** says so and suggests what to change. A source that is down says that instead; the two are never mixed up.
- Results are suggestions. They never change a bill, its savings or its status.

## Privacy

- **The user approves each search.** Beside every Search button: "We'll send only the code **73721** to Medicare's public data site (data.cms.gov)", kept in step with the
  fields. (The site returns every state for a code, so the state stays with us.) Nothing is sent before the button is pressed; there is no search-as-you-type.
- **Medicines go to more than one place,** and the sentence says so: "We'll send **advil 200 mg tablet** to the National Library of Medicine, then the product codes of its generic to data.medicaid.gov,
  and its generic name to Cost Plus Drugs and Kroger." Finding a store is its own step with its own sentence: "We'll send **60614** to Kroger." It is optional: with no store chosen, Kroger gets nothing about the medicine.
- **Only the lookup's own fields leave.** Never the user's name, email, account, bill number, amounts or free text from the bill. The one prefilled field is the hospital
  name, from the bill's provider; it can be edited, and shows in the sentence above.
- The request comes from our server, so the source doesn't see the user's browser or address.
- A medicine or a procedure can reveal a health condition. So searches travel in request bodies between our own apps, never in addresses, and terms appear in no log or alert.
- **Nothing is stored:** no search history and no saved results in V1.

## Contracts

WebAPI (Bearer). `POST` because the terms are sensitive; nothing is created.

| Endpoint | Request → `200` |
|---|---|
| `POST /savings/hospitals` | `{ name, state }` → `{ hospitals: [{ name, city, phone, nonprofit }], more, source }`, at most 10 |
| `POST /savings/charges` | `{ code, state, setting: "office" \| "facility" }` → `{ state: {averageCharge, medicareAllowed} \| null, national: {…} \| null, description?, source }` |
| `POST /savings/stores` | `{ zip }` → `{ stores: [{ id, name, address }], source }`, the nearest 5 |
| `POST /savings/medicines` | `{ name, storeId? }` → `{ brand?, generic?, choices, more, source, delivered, store, pharmacyCost }`, the last three each `{ status, …, source }` |

- `status` is `ok`, `notFound`, `unavailable` or `notSetUp` (no Kroger key), so one seller being down never hides the others. They are asked in parallel.
- One product matched: `generic` and the prices. Several: `choices`, at most 10, and no prices; picking one fills the field, and the user searches again. None: neither.
- `source` is `{ name, url, asOf }`. Nothing found is a `200` with empty fields.
- `502` for medicines only when the name can't be looked up at all.
- `400` ValidationProblem · `429` more than 20 lookups a minute per user · `502` the source failed or took more than 10 seconds.
- The API never receives a bill id. The page itself puts the user's own charge next to the result.
- HealthPortal mirrors them under `/api/savings/...` (cookie + `X-CSRF-Token`).

| Field | Rule |
|---|---|
| hospital `name` | 3–100 characters after trimming; `%` and `_` are plain characters, not wildcards |
| `state` | one of the 50 states or DC |
| `code` | 5 digits, or 4 digits and a letter, or a letter and 4 digits |
| medicine `name` | 3–200 characters |
| `zip` / `storeId` | 5 digits / 8 letters or digits |

**Everything a source returns is untrusted:** parsed into typed fields, size-limited to 2 MB, shown as plain text, never as HTML or as a link. Links are fixed in our code, except Cost Plus Drugs' product link,
which is used only if it is `https` on `www.costplusdrugs.com`.

## Pages

| Route | Content |
|---|---|
| `/bills/[id]/savings` | reached by "Look for savings" on the bill. Hospital lookup, then charge check: pick one of the bill's line items (or type an amount), enter the code from the bill, state and setting; the result sits next to the user's charge |
| `/medicines` | the medicine check, in the header menu for signed-in users: an optional store, found by ZIP code, then the medicine's name. Results show the two sellers first and the pharmacy cost, as a reference, last |

Existing design tokens, form styles and error boxes. Results are announced to screen readers. The code field explains where to find it: "a 5-character code on an
itemized bill. If yours has none, ask the provider for an itemized bill."

## Procedure codes and the AMA licence

Most procedure codes (CPT) belong to the American Medical Association, which says products containing them need a licence. So V1:

- **ships no code list and shows no CPT descriptions.** The user copies the code from their own bill. The public-domain codes (a letter and 4 digits) do show their description, except dental D codes, which belong to the American Dental Association;
- keeps no codes in the database.

Whether even this needs a licence for a public product is **not settled by anything I found**. It must be answered by the AMA before `cloud` puts the app online.

## Tech Stack

No new packages, no database change, no new containers. WebAPI gets one typed `HttpClient` per site behind its own interface (`ICmsClient`, `IRxNavClient`, `INadacClient`, as `IEmailClient` is today), and ASP.NET Core's built-in rate limiter.

- `Kroger:ClientId` and `Kroger:ClientSecret`: optional, from user-secrets or `.env`. Without them the store part says "Store prices aren't set up" and the rest works.
  You create the account; the secret never goes in the chat or the repo. Its access token is kept in memory only.
- Kroger allows 10,000 product searches a day. Its answers are never stored.
- The NADAC dataset changes id every January, so WebAPI finds the newest one by title and remembers it for a day. The first days of a year may still use the old one, with its date shown.
- The Medicare dataset id and its year are pinned together in config, so the year on the page is always true. Updating them is a yearly job.
- Every request says what is calling, in a generic way (`savings-lookup/1.0 (.NET HttpClient; public data lookup)`): data.cms.gov refuses callers that don't. It never names the user or this project.
- RxNav allows 20 requests a second and asks for a credit line, shown on `/medicines`.

```
ApplicationServer/WebAPI/WebAPI/
  Controllers/SavingsController.cs     → the three lookups, validation, rate limit
  Savings/                             → CmsClient, RxNavClient, NadacClient, CostPlusClient, KrogerClient
WebServer/HealthPortal/…/SavingsController.cs → forwards them
web/  app/bills/[id]/savings/page.tsx, app/medicines/page.tsx, app/actions/savings.ts,
      components/HospitalSearch.tsx, ChargeCheck.tsx, MedicineSearch.tsx (+ tests)
```

Commands are unchanged: see SPEC-foundation.md.

## Testing Strategy

- **Unit:** each client against saved real answers through a stub HTTP handler: found, empty, malformed, too large, slow, error status, a changed field name; exactly what is sent, field by field; wildcards escaped; New Year's change of dataset; the delivered total; a sale and no sale; sizes that can and can't be read as a count; a link to another site refused; Kroger's token renewed when it expires.
- **WebAPI integration** (fake sources): validation, `401`, `429`, `502`; found nothing against source down; one seller down while the others answer; no Kroger key; **the search term and code appear in no captured log or alert**, including on failure.
- **HealthPortal:** no cookie `401`, no CSRF token `403`, bodies and answers passed through.
- **web:** the "We'll send" sentence follows the fields; nothing is sent before Search; each required sentence appears in its case; errors and results announced.
- **CI never calls the real sources.** `scripts/check-savings-sources.sh`, run by hand, checks that they still answer in the expected shape.

## Boundaries

- **Always:** show what is sent before sending; show source and date; keep terms out of addresses, logs and alerts; treat answers as untrusted.
- **Ask first:** any other source, shop or site; sending any other field; saving searches; showing CPT descriptions.
- **Never:** scrape a website; send anything that identifies the user or the bill; say that a user qualifies, is overcharged, or should switch medicine; change a bill;
  alter a price a seller returned; store Kroger's answers; get around a site that refuses automated visits.

## Success Criteria

1. From a bill, looking up a real nonprofit hospital shows its ownership, phone number and the assistance sentence.
2. Code 73721, Illinois, office shows $1,265.69 and $129.26 with "2024" and the source, beside the user's own charge. "Hospital" shows the doctor's-part warning.
3. "advil 200 mg tablet" finds ibuprofen 200 MG Oral Tablet with the delivered total from Cost Plus Drugs, the pharmacy cost per tablet with its date, and the pharmacist sentence.
   With a Kroger key and a chosen store, it also shows products at the chosen store, with sale prices where there are any.
4. An unknown code, hospital and medicine each say nothing was found. With a source unreachable, the page says that instead, and the rest of the app is unaffected. With no Kroger key everything else works.
5. The sentence beside Search matches what is really sent, checked against the outgoing requests.
6. No search term in any app's log or alert email, on success or failure.
7. The 21st lookup in a minute is refused with a clear message.
8. No CPT description appears anywhere.
9. Every state passes axe in light and dark, works by keyboard alone, and doesn't scroll sideways at 360px.
10. All tests pass locally and in CI, and existing pages behave as before.

## Out of Scope (Deferred)

- **Coupons and discount cards:** I found no open source for them.
- **More shops.** Walmart and Amazon have APIs for approved affiliates; each would be its own delta. Costco has no public API that I could find. Best Buy, for devices, wants a non-free email address.
- Paying, ordering or adding to a basket.
- **Hospitals' own published prices:** required by law, but each hospital posts its own very large file. Its own delta.
- A link to each hospital's assistance policy: the only database I found is private (Dollar For).
- Hospital facility fees and inpatient stays; other medical products, such as crutches and monitors.
- Reading codes from the uploaded file, explaining them, drafting the request for a lower price → `agent`.
- Saving results with a bill.

## Decisions

1. **Official APIs only, no scraping,** although you said you don't mind it. Shops' terms forbid it (Target's names product prices), they block it, and prices that are quietly
   wrong are worse than none. Cost Plus Drugs and Kroger publish APIs for their prices (their terms are still to be read, see Sources). The cost: only those two sellers.
2. **Nothing is stored,** which avoids keeping a list of someone's medicines.
3. **The user types the code.** Guessing it from words like "MRI" could compare the wrong procedure, and offering a list needs a licence.

## Open Questions

None. Settled 2026-12-24: Cost Plus Drugs and Kroger are included, and V1 has both parts, with bills built first and medicines right after.
