# Spec: Player

Status: Draft
ID prefix: PLY
Owner area: `src/Kursvia.Web/Player` (built files deployed to the content root `_p/`), `Kursvia.Web` (launch endpoints)

## Purpose

Run a SCORM 1.2 or 2004 package in a browser with a standards-conforming runtime API, whether the results go to the
customer's LMS (dispatch) or to Kursvia (embed).

## Requirements

- **PLY-001** The player MUST use scorm-again (MIT) at a pinned version, served from Kursvia's own files, never a CDN. — tests: PlayerFilesTests
- **PLY-002** The player page MUST expose `window.API` for SCORM 1.2 packages and `window.API_1484_11` for SCORM 2004, so a SCO that searches its parent frames finds it. — tests: PlayerFilesTests, manual
- **PLY-003** The SCO MUST run in a child iframe with `sandbox="allow-scripts allow-same-origin allow-forms allow-popups allow-downloads"` (no top navigation), loaded from the same label origin. — tests: PlayerFilesTests, manual
- **PLY-004** The player MUST refuse to start without a valid launch token (signed, bound to the label and the launch mode, at most 2 hours old) and show a plain message instead. — tests: ContentAccessTests, ContentServerTests, LaunchTokenTests
- **PLY-005** In dispatch mode the player MUST act as scorm-again's cross-frame API and send every call to the parent stub; in embed mode it MUST commit to the Kursvia tracking API. — tests: PlayerFilesTests, DispatchStubFilesTests, manual
- **PLY-006** For multi-SCO packages the player MUST offer the organisation's items in manifest order and launch the selected SCO. (Until then the token carries the first SCO's launch path.) — tests: pending
- **PLY-007** The player MUST show a small "Report this content" link that opens the abuse form on the app domain in a new tab. — tests: PlayerFilesTests
- **PLY-008** The vendored scorm-again files (`deploy/content/player/vendor/scorm-again/`) MUST be byte-identical to the npm release named in its `VERSION` file, which records each file's SHA-256 and the release's npm integrity hash, together with the MIT `LICENSE`. — tests: PlayerFilesTests
- **PLY-009** A launch token MUST be `base64url(payload).base64url(HMAC-SHA256(payload))` with the key `Launch:SigningKey` (at least 32 random bytes); the payload holds the label, the mode (`Dispatch` or `Embed`, as text), the source id, the SCORM version (as text, such as `Scorm12`), the launch path, the app origin, the customer's `learner` value when given (EMB-004), the LMS origin for dispatch launches (DSP-004) and the expiry. The player reads the payload without verifying it (nginx and the app already did, CNT-012). Verification MUST compare signatures in constant time and refuse a token for another label, an expired one, or one signed with another key. — tests: LaunchTokenTests

## Behaviour and edge cases

Commit happens on `LMSCommit`/`Commit`, on `LMSFinish`/`Terminate`, and on `pagehide` (using `sendBeacon` in embed
mode). Full SCORM 2004 sequencing (rollup, navigation requests between SCOs driven by sequencing rules) is out of
scope for the first version; single-SCO packages, which most authoring tools export, behave fully.

## Security and privacy notes

The launch token only lets the holder open that label's player in that mode; it carries no account data. The player
never reads cookies or storage of any other origin.

## Configuration

`Launch:SigningKey` (required, base64, 32+ bytes), `Launch:TokenLifetimeMinutes` (120). The scorm-again version is
pinned by the vendored files and their `VERSION` file (PLY-008), not by a build step.

## Verification

Browser check in Chrome, 2026-12-12: the real nginx config and player served a test SCO inside a page on another
origin; the SCO found `window.API` by the standard parent search, `LMSInitialize` returned true, lesson status and
score were stored and read back, and the SCO frame carried exactly the PLY-003 sandbox flags; opening the SCO page
directly was refused (CNT-007). Still to do: a SCORM 2004 package and real authoring-tool exports. Also: unit tests for token signing and validation; a
test that the served player HTML contains the sandbox attribute and no external script URL.

## Known limitations

No full SCORM 2004 sequencing and navigation; no AICC; no cmi5/xAPI.

## Change log

- 2026-12-12: First draft (PLY-001..007).
- 2026-12-12: scorm-again 3.7.0 vendored from npm (integrity checked); vendoring and token format specified (PLY-008, PLY-009).
- 2026-12-12: Launch tokens and the player page's token check built and tested (PLY-004, PLY-009).
- 2026-12-12: Token payload gains the app origin and text names for mode and version, for the static player page (PLY-009).
- 2026-12-12: Player page, script and vendored scorm-again 3.7.0 built (PLY-001..003, 007, 008). A browser check found that the launch path must be resolved from the package root (`/` + path), not from `/_p/`. Embed commits point at `/api/tracking/{embed}` (built with iframe-embed.md); dispatch relay waits for the stub (PLY-005).
- 2026-12-12: Embed mode complete (anonymous learner id, resume via scorm-again's `loadFromJSON`, commits to tracking), checked in Chrome; dispatch relay still waits for the stub (PLY-005).
- 2026-12-12: Dispatch mode relays to the LMS origin from the token; both modes checked in Chrome (PLY-005).
