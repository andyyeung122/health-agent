# Implementation Plan: savings-finder

Source spec: [spec/SPEC-savings-finder.md](../spec/SPEC-savings-finder.md)
Task details: [tasks/todo.md](todo.md)
Previous plans: [archive/](archive/) (`payments` is parked there; still open for you: the four bills reviews, and bills criterion 1 in a browser on the Compose stack)

## Overview

Each task is one lookup, working from the page to the real source. The hospital lookup comes first because it is the simplest, and it carries the shared parts:
the route through HealthPortal, the rate limit, private logging and the "We'll send" sentence. The two sellers come last, because each waits on something from you.

## Dependency Graph

```
S1 hospital help, with the shared parts
 ├── S2 charge check
 │    └── Checkpoint A: you try it on a bill
 └── S3 medicine: generic name and pharmacy cost
      ├── S4 Cost Plus Drugs, delivered price      (needs you: their terms)
      │    └── Checkpoint B: you look up a medicine
      └── S5 Kroger, store and sale prices         (needs you: a developer account)
           └── S6 all criteria, source check script, docs
                └── Checkpoint C
```

S4 and S5 don't depend on each other. If either is held up, the rest can still ship, because each seller has its own status.

## Architecture Decisions

- **One interface per site is the seam** (`ICmsClient`, …). Controllers see only our own typed results; each site's format stays in its client. Tests of the API use a Moq double;
  tests of the clients use a stub HTTP handler with real answers saved from the sources.
- **Two outcomes, never mixed:** "nothing found" is a normal result; "unavailable" is one exception type, whatever went wrong. It carries no search term.
- **Terms stay out of logs at the source.** The clients' `HttpClient` logging must not write addresses with their query, because the terms are in them. A test captures all logs, in S1.
- **One limit for every lookup,** per user id, using ASP.NET Core's rate limiter.
- **One "We'll send" component,** fed by the form's fields, so no form can go without it.
- **No caching of results.** Only the id of the newest NADAC dataset (a day) and Kroger's access token (until it expires) are kept, in memory.

## Task List

### Phase 1: Bills
- [x] S1: Hospital help
- [x] S2: Charge check

### Checkpoint A
- [ ] Try it on a bill, with you

### Phase 2: Medicines
- [x] S3: Generic name and pharmacy cost
- [ ] S4: Delivered price from Cost Plus Drugs

### Checkpoint B
- [ ] Look up a medicine, with you

### Phase 3: Store prices and finish
- [ ] S5: Store and sale prices from Kroger
- [ ] S6: All criteria, source check script, docs

### Checkpoint C: savings-finder complete
- [ ] Spec criteria 1–10
- [ ] Review with you

## Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| A number is misread as "what I owe" or "the shelf price" | High | The required sentences are acceptance criteria with tests; you check the wording at both checkpoints |
| A search term reaches a log or an alert | High | Tested in S1 for the shared parts, repeated for every client, checked by hand in S6 |
| A source changes its format | Med | Unexpected answers count as unavailable, never as "nothing found" or a wrong price; `check-savings-sources.sh` shows which one changed |
| The NADAC dataset changes on January 1, soon after this is built | Med | Newest dataset found by title, with a test for an empty new one |
| A name matches the wrong medicine | Med | Show the matched name and strength first; a match without a strength asks for one instead of guessing |
| Cost Plus Drugs' or Kroger's terms don't allow this | Med | Read before S4 and S5 start; that seller is dropped and the rest stands |
| NADAC takes 2–3 seconds | Low | Sources asked in parallel, 10 second limit, a "Searching…" state |

## Open Questions

None that block S1–S3.
