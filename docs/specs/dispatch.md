# Spec: Dispatch

Status: Draft
ID prefix: DSP
Owner area: `Kursvia.Web` (`DispatchesController`, `LaunchController`), `Kursvia.Core/Dispatch`, `Kursvia.Infrastructure/Dispatch`

## Purpose

Let a customer put a Kursvia-hosted package into any SCORM-capable LMS while completion, score and progress are
still recorded by that LMS, by giving them a small stand-in package (the dispatch zip).

## Requirements

- **DSP-001** A customer MUST be able to create, list, change and delete dispatches for their own packages (`DispatchesController`: `POST /api/packages/{package}/dispatches`, `GET` the same, `PUT /api/dispatches/{id}`, `DELETE /api/dispatches/{id}`; others' are 404), each with an optional name, expiry date, launch cap, list of allowed LMS origins (same rules as embed sites, EMB-001; none means any LMS) and an on/off switch. — tests: DispatchTests, DispatchEndpointsTests, EfDispatchStoreTests
- **DSP-002** `GET /api/dispatches/{id}/package.zip` (owner only) MUST return a valid SCORM package of the live version's SCORM version and edition: a manifest with one SCO, Kursvia's stub page `index.html`, `stub.js` and scorm-again's `cross-frame-lms.min.js`, configured with the app origin, the dispatch id and the content domain; it MUST NOT contain the customer's content, and Kursvia's own manifest reader MUST accept it. — tests: DispatchTests, DispatchZipTests, DispatchEndpointsTests
- **DSP-003** The stub MUST find the LMS's API (`API` for 1.2, `API_1484_11` for 2004) in its window hierarchy, ask Kursvia for a launch (DSP-004), frame the returned player URL, and relay the course's calls to the LMS API with scorm-again's `CrossFrameLMS`, accepting messages only from the exact label origin Kursvia returned. If Kursvia cannot be reached or refuses, it MUST show a plain message instead of a blank frame. — tests: DispatchStubFilesTests, manual
- **DSP-004** `GET /api/dispatches/{id}/launch` (`LaunchController`, public, CORS for any origin, no credentials) MUST answer `{url, origin}` (the live version's player with a fresh launch token, and that label's origin) and count the launch, or answer 403, 404 or 410 with `{error}` when the dispatch is off, expired, past its launch cap, unknown, the package has no ready version, or the request's `Origin` is not in the dispatch's allowed list. The token MUST carry the LMS origin (when the request had one), and the player MUST then send its calls only to that origin. — tests: DispatchTests, DispatchEndpointsTests, DispatchStubFilesTests, manual
- **DSP-005** Switching a dispatch off, or deleting it, MUST take effect at the next launch; sessions already open finish. — tests: DispatchTests, DispatchEndpointsTests, manual
- **DSP-006** Each launch MUST be counted per dispatch, without storing learner identities; per-account counts for quotas (QTA-004) follow with the dashboard. — tests: DispatchTests, pending
- **DSP-007** Dispatch ids MUST be unguessable: random version-4 UUIDs (122 random bits) from the system's cryptographic generator. — tests: manual
- **DSP-008** A dispatch MUST follow the package's current live version, so publishing a new version does not require a new dispatch zip. — tests: DispatchTests
- **DSP-009** The labels of a package with an active dispatch MUST be frameable by that dispatch's allowed LMS origins, or by any site when it has none (CNT-006); a package with only switched-off dispatches adds nothing. — tests: EfDispatchStoreTests

## Behaviour and edge cases

If a new version of the package uses another SCORM version than the zip (for example 1.2 replaced by 2004), the zip
must be downloaded again; the dashboard says so. The LMS sees one SCO; everything the content reports (completion, success, score, suspend data, interactions) is
passed through unchanged. If Kursvia is unreachable, the stub shows "This course is hosted by Kursvia and could not
be reached" instead of a blank frame.

## Security and privacy notes

The allowed-origins check uses the `Origin` header of the stub's launch request (browsers send it on cross-origin
fetches) and is a guard against casual re-use, not an access control: anyone holding the zip can launch it from an
allowed origin. A launch request without `Origin` is refused when the dispatch has an allowed list. Learner names and ids from the LMS pass through the
browser only and are not stored by Kursvia.

## Configuration

`App:Domain`, `Content:Domain`, `Launch:TokenLifetimeMinutes`.

## Verification

Unit tests for the launch rules and zip contents; Kursvia's own manifest reader accepts the zip for 1.2 and every
2004 edition; endpoint tests through the real app and SQL Server. DSP-007 is checked by reading the code: ids come
from `Guid.NewGuid()`, which uses the system's cryptographic generator.

Browser check in Chrome, 2026-12-12: a pretend LMS page with its own SCORM 1.2 API framed a real generated dispatch zip
(stub and scorm-again files from the build). The test course hosted by Kursvia called `LMSInitialize`, set status and
score and committed; all four calls arrived at the LMS's API through player, postMessage and stub. After switching the
dispatch off, the next launch showed "This course link has been switched off." and nothing reached the LMS.

Still to do: importing a dispatch zip into a real LMS (a local Moodle from the official `moodlehq/moodle-docker`) and
seeing completion and score in its gradebook.

## Known limitations

LMSs that block third-party iframes or strip `postMessage` will not work; this is listed on the docs page.

## Change log

- 2026-12-12: First draft (DSP-001..008).
- 2026-12-12: Before implementation: the stub asks `/api/dispatches/{id}/launch` for the player URL and exact label origin instead of framing `/d/{id}`, so both sides check origins exactly; ids are v4 UUIDs (122 random bits); framing rules for dispatch labels (DSP-001..009).
- 2026-12-12: Built and tested: management, zip, stub, launch, framing (DSP-001..005, 007..009); checked end to end in Chrome with a pretend LMS. Per-account launch counts (DSP-006) wait for quotas.
