# Spec: Public pages

Status: Draft
ID prefix: LND
Owner area: `Kursvia.Web` (`HomeController`, `DocsController`, `LegalController`)

## Purpose

Explain plainly what Kursvia does, how it keeps hosted content safe, and how to use it with an LMS, so that people who
need SCORM hosting trust it enough to sign up.

## Requirements

- **LND-001** The landing page MUST say in its first screen what Kursvia is (free SCORM 1.2 and 2004 hosting with a dispatch zip or an iframe link) and offer sign-up. — tests: pending
- **LND-002** It MUST show how it works in three steps with a real view of the product (an HTML recreation of the dashboard with fictional, labelled sample data), not stock imagery. — tests: pending
- **LND-003** It MUST explain the safety pipeline (virus scan, safe unpacking, file rules, isolated hosting) and say honestly what scanning cannot catch. — tests: pending
- **LND-004** It MUST state the free limits (quotas.md) and what is not supported (cmi5, xAPI, AICC, full 2004 sequencing, LTI for now). — tests: pending
- **LND-005** It MUST contain no invented statistics, customer logos or testimonials, and every claim MUST match behaviour that exists. — tests: pending
- **LND-006** Docs pages MUST explain dispatch import for at least Moodle, Canvas and a generic LMS, and the embed snippet. — tests: pending
- **LND-007** Terms and privacy pages MUST exist and be linked from every page's footer, with the abuse contact. — tests: pending
- **LND-008** Public pages MUST have a meta description and canonical link; signed-in pages MUST be `noindex`. — tests: pending

## Behaviour and edge cases

Signed-in visitors to `/` are sent to the dashboard.

## Security and privacy notes

No third-party scripts on public pages except Cloudflare's privacy-first analytics if the owner turns it on
(documented in operations.md).

## Configuration

`Site:ContactEmail`.

## Verification

End-to-end tests for page content and links; manual review of every claim against the specs before launch.

## Known limitations

English only at first.

## Change log

- 2026-12-12: First draft (LND-001..008).
