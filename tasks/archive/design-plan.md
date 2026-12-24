# Implementation Plan: design pass

Source spec: [spec/SPEC-design.md](../../spec/SPEC-design.md)
Task details: [design-todo.md](design-todo.md)
Previous plans: [archive/](.) (still open there, for you: the four bills reviews, and bills criterion 1 in a browser on the Compose stack)

## Overview

Tokens and type come first, because every page uses them. The two pages that carry the design, the dashboard and the bill page, come next,
and you see them before the rest is restyled. A change of direction is cheap at that point and expensive later.

## Dependency Graph

```
D1 tokens, typeface, header, shared button and error styles
 ├── D2 dashboard: progress track, stacked rows on phones
 │    └── D3 bill page: the Now block
 │         └── Checkpoint A: you review the look
 │              ├── D4 upload form, line items, demo controls
 │              └── D5 sign-in, sign-up, code step, about, error, 404
 │                   └── D6 all criteria, screenshots, docs
```

D4 and D5 don't depend on each other.

## Architecture Decisions

- **Dark mode lives in the tokens.** `globals.css` swaps the CSS variables under `prefers-color-scheme: dark`, so components name one colour and lose their `dark:` pairs.
- **Shared styles are class strings in one file** (`components/styles.ts`: button, input, error), not wrapper components. Inputs and buttons keep their native elements.
- **One focus ring rule** in `globals.css` for everything focusable, including the heading and progress that receive focus after Remove and status moves.
- **`BillAmounts` is its own component**, because it has the only new logic (cents, three states) and needs tests. It renders on the server; the status action already refreshes the page.
- **`#bill-progress` keeps its id and `tabIndex`**: the status controls move focus there.
- **Geist Mono goes too.** Only the sign-in code uses it, and Atkinson already keeps `0/O` and `1/l/I` apart.

## Task List

### Phase 1: The look
- [x] D1: Tokens, typeface, header, shared styles
- [x] D2: Dashboard
- [x] D3: Bill page and the Now block

### Checkpoint A: the direction
- [x] Screenshots of dashboard and bill page, light and dark, 1280px and 360px
- [x] Review with you before the rest is restyled

### Phase 2: Everything else
- [x] D4: Upload form, line items, demo controls
- [x] D5: Sign-in, sign-up, code step, about, error, 404
- [x] D6: All criteria, screenshots, docs

### Checkpoint B: design complete
- [x] Spec criteria 1–8
- [x] Review with you

## Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| The typeface has no tabular figures | Med | Measured first thing in D1 (digit widths in the browser); Public Sans if not, and you're told |
| Stacked rows lose table semantics | Med | Explicit roles, checked in the browser's accessibility tree at 360px |
| Restyling breaks focus moves or keyboard flows | Med | Existing focus tests, plus the B12 keyboard run again in D6 |
| Half-restyled app between D1 and D5 | Low | Nothing is pushed until you say so; old classes still render on the new background |
| The font download at build time is blocked (Norton) | Low | Geist is already fetched the same way; the build shows it at once in D1 |

## Open Questions

None.
