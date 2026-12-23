# Spec Delta: design pass

Status: IMPLEMENTED 2026-12-23 (all criteria verified locally; CI has not run on it yet)
Changes: `web/` only. Promised by [SPEC-foundation.md](SPEC-foundation.md) ("a design pass comes with `bills`, when real screens exist")
and [SPEC-bills.md](SPEC-bills.md) ("its own delta, right after this module"). Everything not named here inherits from those specs.

## Objective

Give the app one deliberate look, built for the person it serves: someone holding a medical bill they're worried about, who
wants to know where it stands and what they've saved. The pages should read like a clear, corrected statement: calm,
legible and exact about money. Nothing about what the app *does* changes.

## Current Behavior

- Tailwind defaults with black/white and `black/10`-style opacities written into each component, and a `dark:` variant on almost
  every colour. No shared tokens beyond `--background`/`--foreground`.
- **Bug:** `globals.css` sets `body { font-family: Arial }` outside Tailwind's layers, which beats the `font-sans` class, so the
  Geist font is downloaded and never shown.
- The dashboard is a five-column table at every width; on a phone it overflows sideways.
- Progress is the text `Uploaded · step 1 of 4` over a native `<progress>` bar tinted emerald.
- The bill page is a plain list of facts; savings are one row among them.
- A missing page shows Next.js's built-in, unstyled 404.
- What works and must keep working: axe-core reports no violations (light and dark) on every bills page; every flow works by
  keyboard, with focus moved after Remove and status moves (B12).

## Design plan

**Principle:** it should feel like a bill that someone has gone over in pen. Ink on paper for everything, one red for what's wrong
or struck out, one green for money you keep. The one bold thing is **how amounts are shown**. Everything else stays quiet.

| Token | Light | Dark | Used for |
|---|---|---|---|
| `paper` | `#F5F7F6` cool off-white | `#121A2B` deep ink blue | page background |
| `ink` | `#1C2B4A` ballpoint blue | `#E4E8F0` | text, primary buttons (with `paper` as their text) |
| `muted` | `#56627A` | `#A3ADC2` | secondary text (descriptions, dates, hints) and input borders |
| `rule` | `#D3D9DE` | `#2B3650` | table rules and dividers only (decorative: 1.3–1.5:1) |
| `saved` | `#17694A` | `#6CD3A5` | savings, the Now amount once savings are applied, the resolved step |
| `correction` | `#B3261E` | `#F2958C` | errors, struck-out billed amounts |
| `focus` | `#1C2B4A` (same as `ink`) | `#9DB7FF` | focus ring |

Against `paper`, text colours measure 5.7–14:1 (light) and 7.7–14:1 (dark), above AA's 4.5:1; input borders (`muted`) and the focus ring
are well above the 3:1 that WCAG asks for non-text. `rule` is too faint for anything you must see to use the page, so it never
marks an input. axe checks text contrast; the borders and focus ring are checked once by hand. Dark mode follows the system setting, as today.

**Type:** one family, **Atkinson Hyperlegible Next** (variable, 200–800), through `next/font/google`, which self-hosts it at
build time (no request to Google from the browser). The Braille Institute drew it for low-vision readers, so characters people
misread on bills (`1 l I`, `0 O`, `5 S`) stay distinct. Amounts use tabular figures. Scale (1.25 ratio, 16 px body):
14 / 16 / 20 / 25 / 31 px, and 49 px (two steps up; less on phones, so the largest amount fits) for the Now amount alone; weights 400 for body, 600 for labels and headings, 750 for the headline amount. Body line length up
to about 70 characters; line height 1.5 for body text, 1.2 for headings. *If the face turns out to have no tabular figures,
use Public Sans and say so in the plan.*

**Amounts (the bold part):** on the bill page, what the bill stands at **now** is the headline, not a row in a list. It is always
shown, and it visibly changes once savings are applied:

```
Before savings                        After savings
Summit Urgent Care                    Summit Urgent Care
Urgent care visit · Oct 21, 2026      Urgent care visit · Oct 21, 2026

Now                                   Now
$685.00            ← ink              $472.65            ← `saved` green
No savings applied yet  ← muted       Billed $685.00     ← number struck out in `correction`
                                      Savings applied: −$212.35   ← `saved` green
```

- **When it changes:** as soon as the bill has savings above $0, whether it is `negotiating` or `resolved`. Now = billed − saved, worked out
  in cents on the page and not stored.
- **How you can tell:** three signals, so colour is never the only one: the words "Savings applied", the struck-out billed amount, and the green.
- **Savings of $0** on a resolved bill: Now stays in ink, nothing is struck out, and the line reads "No savings found".
- **Screen readers** hear one sentence instead of the pieces, because line-through isn't announced: "Now $472.65. Billed $685.00, savings applied $212.35."
- Until `payments`, Now leaves out the fee. That module decides how the fee joins this block.

**Progress:** four named steps on one line: done steps filled in `ink`, the current one outlined and named in bold, later
ones in `muted`. Resolved fills the track in `saved`. The visible text stays the accessible name; the track itself stays
`aria-hidden`.

**Layout:** left-aligned throughout, one column of at most 72rem with the bill page's text column at about 40rem.

```
Dashboard ≥ 640px                                Dashboard < 640px
┌──────────────────────────────────────────┐     ┌──────────────────────┐
│ Your bills                  [Upload a bill] │  │ Your bills            │
│──────────────────────────────────────────│     │ [Upload a bill]      │
│ Provider     Service date  Billed  Saved  Progress │ Summit Urgent Care │
│ Summit Urgent…  Oct 21     $685.00  $212.35 ■■■■ │  Oct 21 · $685.00   │
│ Valley Lab      Nov 2      $120.00  —       ■■□□ │  Saved $212.35      │
└──────────────────────────────────────────┘     │  ■■■■ Step 4 of 4    │
                                                 └──────────────────────┘
```

Below 640px each bill is a stacked block. It is the same `<table>` restyled, with explicit ARIA table roles, because browsers can drop a
table's semantics once its `display` changes. No page scrolls sideways at 360px.

**Demo controls** keep the dashed outline: dashed means "not part of the real product", which is information, not decoration.

**Motion:** none, apart from colour changes on hover and focus. Nothing to switch off for reduced motion.

**Copy rules:** sentence case; no ALL-CAPS labels; no "→" on buttons or links; middle dots only between two short facts that
belong together (provider meta line), not as the progress label. Progress reads `Step 2 of 4: Reviewing`, replacing
`Reviewing · step 2 of 4`. Buttons keep their names (tests and the spec flows rely on them).

## New Behavior

1. `globals.css` defines the tokens above with `@theme`, light and dark, and removes the Arial rule. Components use token
   classes (`bg-paper`, `text-ink`, `border-rule`, `text-saved`, `text-correction`, …) instead of raw colours and `dark:` pairs.
2. Atkinson Hyperlegible Next replaces Geist and is actually shown.
3. Restyled: the header and account menu, dashboard (table and empty state), upload form, bill page (headline amounts, progress,
   line items, demo controls), sign-in, sign-up, the code step, `/about`, `error.tsx`.
4. New `app/not-found.tsx` in the same style, with a link back to the dashboard. It also replaces the bill page's 404.
5. Shared pieces only where three or more places repeat them: a button style and an error message. Nothing else is extracted.

## Success Criteria

1. `grep` finds no raw palette colours (`black`, `white`, `red-`, `emerald-`, `gray-`) and no `dark:` variants in `web/app` or
   `web/components`, outside tests.
2. In the browser, the computed `font-family` of body text and amounts starts with Atkinson Hyperlegible Next, amounts render
   with tabular figures, and the built pages make no request to `fonts.googleapis.com` or `fonts.gstatic.com`.
3. axe-core (all default rules) reports no violations, light and dark, on: `/` (empty and with bills), `/bills/new` (blank and
   with an error), `/bills/[id]` (no items, items, each status, a refused move, resolved), the 404 page, `/about`, `/sign-in`,
   `/sign-up` and the code step.
4. Every interactive element shows a focus ring with at least 3:1 contrast against `paper`, in both modes. The B12 keyboard
   flows still pass, including where focus lands after Remove and a status move.
5. At 360px wide, no page scrolls sideways; the dashboard shows each bill as a stacked block; everything is still reachable by keyboard.
6. The bill page always shows Now. With no savings it equals the billed amount, in ink, with "No savings applied yet". With savings it is
   billed − saved, in green, with the billed amount struck out and "Savings applied: −$…", and a screen reader hears it as one sentence.
   Savings of $0 strike nothing out. Applying savings with the demo controls changes the block without a reload.
7. Nothing else changes: the same routes, actions, requests and button names. All tests pass; the only edits to existing tests are for the
   progress label and the new markup they assert on.
8. Screenshots of each page in criterion 3, light and dark, at 1280px and 360px, are shared for your review before the last commit.

## Boundaries

- **Always:** colours and type come from the tokens; check light and dark together; keep the visible text the accessible name.
- **Ask first:** any new npm package (none planned: `next/font` is already in use); changing copy beyond the progress label, the Now block and the 404 page.
- **Never:** a UI kit or icon library; fonts or images loaded from a third party at run time; motion that plays on its own;
  changes to server actions, the BFF or WebAPI; colour as the only signal (every coloured state also has words).

## Out of Scope (Deferred)

- A logo, illustrations or icons: no real brand yet.
- A total-savings summary on the dashboard: worth a look once there are real numbers, and `payments` may want that space.
- A manual light/dark switch: the system setting is enough for now.
- The payments screens: designed in their own module, with these tokens.

## Decisions

Settled on approval (2026-12-23):

1. **Typeface:** Atkinson Hyperlegible Next.
2. **"Now" is always shown** on the bill page. When savings are applied it changes amount and colour, and says so in words.

## Open Questions

None.
