# Spec: Dashboard

Status: Draft
ID prefix: DSH
Owner area: `Kursvia.Web` (`DashboardController`, `PackagesController`)

## Purpose

Give a signed-in customer one place to see their packages, what state each is in, how to put each into an LMS, and
how much of their free allowance they use.

## Requirements

- **DSH-001** The overview MUST list the customer's packages with title, SCORM version, current state in words (Uploading, Queued, Checking, Ready, Rejected, Disabled), size and last change, newest first. — tests: pending
- **DSH-002** A rejected version MUST show the rejection reason and the file it concerns; a disabled one MUST show why. — tests: pending
- **DSH-003** A package page MUST offer exactly one next action for its state: wait (with progress), fix and re-upload, or "Get a dispatch zip" / "Get an embed snippet" when ready. — tests: pending
- **DSH-004** A package page MUST show its versions and let the customer choose which version is live (UPL-008). — tests: pending
- **DSH-005** Every package, dispatch and embed lookup MUST be scoped to the signed-in owner; other users get 404. — tests: pending
- **DSH-006** Deleting a package MUST be a two-step action that says what will stop working (its dispatches and embeds). — tests: pending
- **DSH-007** Pages showing processing packages MUST refresh their state without a full reload when JavaScript is on, and offer a manual refresh link when it is off. — tests: pending

## Behaviour and edge cases

Empty state explains the three steps: upload a zip, Kursvia checks it, take it to your LMS.

## Security and privacy notes

See DSH-005; all ids in URLs are random, never sequential.

## Configuration

None.

## Verification

End-to-end tests for ownership and states; browser check of layouts in light and dark at narrow and wide widths.

## Known limitations

No folders, tags or search in the first version.

## Change log

- 2026-12-12: First draft (DSH-001..007).
