# Spec: Abuse handling

Status: Draft
ID prefix: ABU
Owner area: `Kursvia.Web` (`AbuseController`, `AdminController`), `Kursvia.Core/Abuse`

## Purpose

A free host will be tried for phishing and malware. Make reporting easy, takedown immediate, and the terms clear.

## Requirements

- **ABU-001** Anyone MUST be able to report a label (from the player link or by pasting a URL) with a reason and optional contact address; the form MUST be rate limited per IP. — tests: pending
- **ABU-002** An administrator MUST be able to disable a version, a package or a whole account in one action; disabled content MUST answer 410 within 60 seconds (CNT-005 cache). — tests: pending
- **ABU-003** Administrators MUST see open reports with the package owner, the reported label and a link to view it safely (in a sandboxed frame on the admin page). — tests: pending
- **ABU-004** The owner MUST be emailed when their content is disabled, with the reason, unless the reason is "malware" from a rescan, in which case the message names the detection. — tests: pending
- **ABU-005** The terms page MUST forbid phishing, malware, content the uploader has no right to distribute, and illegal content, and say that content may be removed without notice. — tests: pending

## Behaviour and edge cases

Reports are kept for 2 years, then deleted.

## Security and privacy notes

Reporter contact addresses are visible to administrators only.

## Configuration

`Abuse:ContactEmail` (shown on the terms page).

## Verification

End-to-end tests for report, takedown and owner notification.

## Known limitations

No automated phishing detection beyond ClamAV signatures.

## Change log

- 2026-12-12: First draft (ABU-001..005).
