# Spec: Iframe embed

Status: Draft
ID prefix: EMB
Owner area: `Kursvia.Web` (`EmbedsController`, `TrackingController`), `Kursvia.Core/Tracking`

## Purpose

Give customers a plain `<iframe>` snippet for any web page or LMS that cannot import packages, with progress and
results recorded by Kursvia and shown on the customer's dashboard.

## Requirements

- **EMB-001** A customer MUST be able to create an embed for a package with a list of allowed sites (origins); the snippet MUST only work on those sites (enforced by `frame-ancestors`, CNT-006). — tests: pending
- **EMB-002** The snippet MUST be copyable as HTML (`<iframe src=... title=... allow=fullscreen>`), with a stable URL `https://<app-domain>/e/<embed id>` that redirects to the current version's player with a fresh launch token. — tests: pending
- **EMB-003** Tracking calls MUST be accepted only with a valid launch token for that embed, only from content origins (CORS), and MUST be size-limited (suspend data up to 64 KB for 2004, 4 KB for 1.2). — tests: pending
- **EMB-004** A learner MUST be identified by an anonymous random id kept in the label origin's `localStorage`, or by a `learner` value the customer passes in the URL; the customer MUST be told that the value is visible to the learner. — tests: pending
- **EMB-005** The dashboard MUST show per embed: launches, completions, pass/fail, average score and the most recent attempts, and allow CSV export. — tests: pending
- **EMB-006** Tracking data MUST be deleted with the embed, the package or the account. — tests: pending

## Behaviour and edge cases

Resume works per browser (anonymous id) or per `learner` value. Attempts older than the retention period are deleted
(audit-log.md retention runs the same job).

## Security and privacy notes

Kursvia stores no learner names unless the customer chooses to pass them as `learner`; the docs recommend an opaque id.
The tracking endpoint is rate limited per token and per IP.

## Configuration

`Tracking:RetentionDays` (365), `Tracking:MaxSuspendDataBytes` (65536).

## Verification

End-to-end tests for token, CORS and size checks; browser check with a sample package embedded on a local test page.

## Known limitations

No learner sign-in on Kursvia; anyone who can see the snippet's page can launch the content.

## Change log

- 2026-12-12: First draft (EMB-001..006).
