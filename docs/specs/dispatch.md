# Spec: Dispatch

Status: Draft
ID prefix: DSP
Owner area: `Kursvia.Web` (`DispatchesController`, `LaunchController`), `Kursvia.Core/Dispatch`, `Kursvia.Infrastructure/Dispatch`

## Purpose

Let a customer put a Kursvia-hosted package into any SCORM-capable LMS while completion, score and progress are
still recorded by that LMS, by giving them a small stand-in package (the dispatch zip).

## Requirements

- **DSP-001** A customer MUST be able to create several dispatches per package, each with an optional name, expiry date, launch cap and list of allowed LMS origins. — tests: pending
- **DSP-002** The dispatch zip MUST be a valid package of the same SCORM version as the original (manifest with one SCO), containing only Kursvia's stub page, the stub script and the dispatch id; it MUST NOT contain the customer's content. — tests: pending
- **DSP-003** The stub MUST find the LMS's API in its own window hierarchy, open `https://<app-domain>/d/<dispatch id>` in an iframe, and relay calls with `postMessage`, accepting messages only from origins that match `https://*.<content-domain>`. — tests: pending
- **DSP-004** `/d/<dispatch id>` MUST answer with a redirect to the current version's player with a fresh launch token, or with a plain page explaining why not: dispatch disabled, expired, launch cap reached, package disabled, or the referring LMS origin not in the allowed list. — tests: pending
- **DSP-005** Disabling a dispatch MUST take effect at the next launch; already-open sessions finish. — tests: pending
- **DSP-006** Each launch MUST be counted per dispatch and per account (for quotas.md and the dashboard), without storing learner identities. — tests: pending
- **DSP-007** Dispatch ids MUST be unguessable (128 bits from a CSPRNG). — tests: pending
- **DSP-008** A dispatch MUST follow the package's current version, so a customer who publishes a new version does not need to re-upload the dispatch zip to their LMS. — tests: pending

## Behaviour and edge cases

The LMS sees one SCO; everything the content reports (completion, success, score, suspend data, interactions) is
passed through unchanged. If Kursvia is unreachable, the stub shows "This course is hosted by Kursvia and could not
be reached" instead of a blank frame.

## Security and privacy notes

The allowed-origins check uses the `Referer`/`Origin` the LMS sends and is a guard against casual re-use, not an
access control (an LMS can be configured not to send it). Learner names and ids from the LMS pass through the
browser only and are not stored by Kursvia.

## Configuration

`App:Domain`, `Content:Domain`, `Launch:TokenLifetimeMinutes`.

## Verification

Unit tests for zip generation (parsed back with the pipeline's manifest reader) and launch rules; an end-to-end check
importing a dispatch zip into a local Moodle (official `moodlehq/moodle-docker`) and seeing completion and score in
the gradebook.

## Known limitations

LMSs that block third-party iframes or strip `postMessage` will not work; this is listed on the docs page.

## Change log

- 2026-12-12: First draft (DSP-001..008).
