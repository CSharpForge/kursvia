# Spec: UI design and accessibility

Status: Draft
ID prefix: UI
Owner area: `Kursvia.Web/Views`, `wwwroot/css/site.css`, `wwwroot/js/`

## Purpose

An interface that looks designed by a person, not generated: specific, restrained, readable, and usable by keyboard
and screen-reader users in light and dark.

## Requirements

- **UI-001** Views MUST NOT use inline styles, inline scripts, event-handler attributes, external fonts, CDNs, emoji as icons or gradients; styling MUST come from one stylesheet built on design tokens. — tests: pending
- **UI-002** Text and background pairs MUST meet WCAG AA (4.5:1, 3:1 for large text and UI parts) in light and dark. — tests: pending
- **UI-003** Meaning MUST never rely on colour alone: states are written as words, with distinct shapes. — tests: pending
- **UI-004** Every field MUST have a visible label; failed submissions MUST show a focusable error summary linking to the fields plus an inline error at each field. — tests: pending
- **UI-005** Every page MUST have a skip link, one main landmark and visible keyboard focus. — tests: pending
- **UI-006** Everything except chunked uploads MUST work without JavaScript; scripts only enhance. — tests: pending
- **UI-007** Destructive actions MUST be two-step and visually separate from primary actions. — tests: pending
- **UI-008** Layouts MUST avoid the generic generated look: no three-card feature grids with icons, no hero blobs or illustrations, no "trusted by" logo rows, no vague superlatives; copy states specifics (limits, file types, what happens next). — tests: pending
- **UI-009** Motion MUST be limited to short transitions and turned off for `prefers-reduced-motion`. — tests: pending
- **UI-010** The UI MUST follow the chosen "Workbench" direction: structure drawn with 1px rules in the ink colour (no shadows, no rounded cards), one cobalt accent for primary actions and the current section, the yellow marker only to highlight a word or a file name, square corners throughout. — tests: pending
- **UI-011** Fonts MUST be Schibsted Grotesk (text and headings) and JetBrains Mono (labels, file names, sizes, states), both SIL Open Font Licence, served from Kursvia's own `wwwroot/fonts` as WOFF2 with their licence files, with system fallbacks. — tests: pending
- **UI-012** Package states MUST be shown as upper-case mono tags whose shape differs as well as their colour: READY solid accent, REJECTED solid danger, CHECKING and UPLOADING dashed outline with progress in text, QUEUED solid outline, DISABLED outline with strike-through. — tests: pending
- **UI-013** Signed-in pages MUST use a top bar with the logo, section tabs (Packages, Dispatches, Embeds, Usage) and Account; the current tab is marked by a 4px accent underline and `aria-current`, not colour alone; on narrow screens the tabs wrap below the logo. — tests: pending
- **UI-014** Base text MUST be 17px with controls at least 44px tall; headings are tight (letter-spacing -0.025em to -0.035em) and bold, the landing headline up to 84px. — tests: pending

## Behaviour and edge cases

The owner chose direction B, "Workbench", on 2026-12-12 from two mockups (design canvas "Kursvia design directions",
https://claude.ai/artifact/LREF3gPViC3simWarBnYdb; direction A, "Harbour ledger", was not chosen). Its signature
pieces: a hero headline with one phrase on the yellow marker; the check pipeline shown as a PASS/FAIL log; three
steps as ruled rows with large cobalt numerals; checks as a ruled two-column definition list; free limits written as
one sentence with the numbers in bold; the dashboard as a ruled table with a detail panel beside it.

Design tokens (CSS variables in `site.css`), light / dark:

| Token | Light | Dark | Use |
|---|---|---|---|
| `--bg` | #FAFAF7 | #0C0D10 | page |
| `--surface` | #FFFFFF | #15171C | boxes, tables |
| `--ink` | #0A0B0D | #F2F2EE | text, structural rules |
| `--ink-soft` | #2E3036 | #CFCFC9 | secondary text |
| `--muted` | #55585F | #A2A5AC | labels, metadata |
| `--line` | #D9D9D3 | #30333A | light separators |
| `--accent` | #2742C4 | #8EA2FF | primary action, current tab, READY |
| `--on-accent` | #FFFFFF | #0C0D10 | text on accent |
| `--danger` | #B42A1C | #FF8A78 | REJECTED, FAIL |
| `--on-danger` | #FFFFFF | #0C0D10 | text on danger |
| `--pass` | #1F7A4D | #6FCF97 | PASS in check logs |
| `--marker` | #F5D547 | #F5D547 | highlight behind a word; text on it is always #0A0B0D |
| `--selected` | #FFF6CC | #2A2614 | selected table row |

Every pair above must be checked for WCAG AA when `site.css` is written (UI-002); adjust the shade, never the rule.

## Security and privacy notes

UI-001 is also enforced by the strict CSP (web-security.md).

## Configuration

Design tokens are CSS variables at the top of `wwwroot/css/site.css`.

## Verification

`UiRulesTests` scan views and the stylesheet for forbidden patterns; contrast computed for every token pair; manual
browser checks in Chrome at narrow and wide widths, both schemes.

## Known limitations

No automated screen-reader pass.

## Change log

- 2026-12-12: First draft (UI-001..009).
- 2026-12-12: Owner chose the "Workbench" direction; tokens, fonts, state tags and top-bar app shell recorded (UI-010..014).
