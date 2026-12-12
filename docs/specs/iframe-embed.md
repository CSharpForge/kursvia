# Spec: Iframe embed

Status: Draft
ID prefix: EMB
Owner area: `Kursvia.Web` (`EmbedsController`, `TrackingController`), `Kursvia.Core/Tracking`

## Purpose

Give customers a plain `<iframe>` snippet for any web page or LMS that cannot import packages, with progress and
results recorded by Kursvia and shown on the customer's dashboard.

## Requirements

- **EMB-001** A customer MUST be able to create, list, change and delete embeds for their own packages (`EmbedsController`: `POST /api/packages/{package}/embeds`, `GET` the same, `PUT /api/embeds/{id}`, `DELETE /api/embeds/{id}`; others' packages and embeds are 404). Each embed has an optional name and 1 to 20 allowed sites, each an origin `https://host[:port]` (`http` only for `localhost`), no paths, no wildcards; the snippet MUST only work on those sites (`frame-ancestors`, CNT-006). — tests: EmbedRulesTests, EmbedServicesTests, EmbedEndpointsTests, EfEmbedStoreTests
- **EMB-002** The embed MUST have a stable public URL `https://<app-domain>/e/<embed id>` (`LaunchController`) that redirects (302) to the package's live version's player with a fresh launch token, and counts a launch; when the embed or the live version does not exist or is not ready it MUST answer a short plain page ("This course is not available") with status 404 or 410 that may be framed by the embed's allowed sites. The snippet MUST be `<iframe src="<that URL>" title="<package title>" allow="fullscreen" ...>`. — tests: EmbedServicesTests, EmbedEndpointsTests, manual
- **EMB-003** `TrackingController` MUST accept `POST /api/tracking/{embed}?t=<token>` (scorm-again's commit, JSON, as `application/json` or `text/plain` for the final beacon) only when the token is for that embed and is signed by Kursvia, the request's `Origin` is the token's label origin (CORS, answered to preflights too, no credentials), and the body is at most 128 KB; it answers `{"result": true, "errorCode": 0}`. Tracking accepts tokens up to 12 hours past their expiry, so a long session can still save. — tests: EmbedServicesTests, EmbedEndpointsTests, manual
- **EMB-004** A learner MUST be identified by the `learner` value the customer put in the embed URL (1-100 printable characters, carried inside the signed token) or else by an anonymous random id (16-64 URL-safe characters) the player keeps in the label origin's `localStorage` and sends as `learner`; the customer MUST be told that the value is visible to the learner. — tests: EmbedRulesTests, EmbedServicesTests, PlayerFilesTests
- **EMB-005** The owner MUST be able to get, per embed, launches, attempts, completions, passes, fails, average score and the 50 most recent attempts as JSON (`GET /api/embeds/{id}/results`) and every attempt as CSV (`GET /api/embeds/{id}/results.csv`); the dashboard shows them (dashboard.md). — tests: EmbedServicesTests, EmbedEndpointsTests, pending
- **EMB-006** Tracking data MUST be deleted with the embed, the package or the account. — tests: EmbedServicesTests, EfEmbedStoreTests, pending
- **EMB-007** Before starting the SCO the player MUST fetch the learner's saved state (`GET /api/tracking/{embed}?t=<token>&learner=<id>`, same checks as EMB-003) and load it, so suspend data, location and status resume. — tests: EmbedServicesTests, EmbedEndpointsTests, PlayerFilesTests, manual
- **EMB-008** One attempt is kept per embed, version and learner, holding the last committed CMI data plus the completion, success and score read from it (SCORM 1.2 `cmi.core.*`, 2004 `cmi.*`). — tests: EmbedRulesTests, EfEmbedStoreTests

## Behaviour and edge cases

Resume works per browser (anonymous id) or per `learner` value. Attempts older than the retention period are deleted
(audit-log.md retention runs the same job). A learner value with control characters is refused at launch. CSV cells
that start with `=`, `+`, `-` or `@` are prefixed with `'` so spreadsheets do not run them as formulas.

## Security and privacy notes

Kursvia stores no learner names unless the customer chooses to pass them as `learner`; the docs recommend an opaque id.
The tracking endpoint is rate limited per token and per IP (SEC-005). Tracking trusts the token, not the learner's
browser: a learner can only write their own attempt for the embed and label the token names.

## Configuration

`Tracking:RetentionDays` (365), `Tracking:MaxBodyBytes` (131072), `Tracking:TokenGraceHours` (12).

## Verification

End-to-end tests for token, CORS and size checks through the real app and SQL Server. Browser check in Chrome,
2026-12-12, with the real web app, SQL Server, content nginx and player: a page on an allowed site framed `/e/{embed}`;
the test SCO initialised, committed (saved to Kursvia), and after a reload resumed from its saved location and suspend
data; the database held one attempt (anonymous learner, completed, passed, score 88). The same snippet on a site that
was not allowed was refused by the browser (`frame-ancestors`). EMB-005's dashboard view and EMB-006's package and
account deletion wait for the dashboard and accounts.

## Known limitations

No learner sign-in on Kursvia; anyone who can see the snippet's page can launch the content.

## Change log

- 2026-12-12: First draft (EMB-001..006).
- 2026-12-12: Endpoints, allowed-site rules, learner ids, CORS and token grace, resume and attempt storage specified before implementation (EMB-001..008).
- 2026-12-12: Built and tested: endpoints, launch, cross-origin tracking, resume, results and CSV (EMB-001..008), checked end to end in Chrome.
