# Spec: Uploads

Status: Draft
ID prefix: UPL
Owner area: `Kursvia.Web` (upload endpoints), `Kursvia.Core/Packages`, `Kursvia.Infrastructure/Storage`

## Purpose

Let a signed-in customer send a SCORM zip of up to 500 MB through Cloudflare (which refuses request bodies over
100 MB) and get a package record that the pipeline can process, without the file ever being reachable from the web
before it has been checked.

## Requirements

- **UPL-001** An upload MUST be sent in chunks of at most 8 MiB; the server MUST refuse a chunk larger than that, a chunk out of order, or a chunk for an upload that belongs to another account (404). — tests: pending
- **UPL-002** Before accepting the first chunk the server MUST check the declared total size against the per-package limit and the account's remaining storage quota (see quotas.md), and refuse with a clear message when either would be exceeded. — tests: pending
- **UPL-003** The server MUST stop accepting chunks once the bytes received exceed the declared size, and MUST NOT trust the declared size or file name for anything but that check. — tests: pending
- **UPL-004** Chunks MUST be written only under the quarantine root, in a directory named by a server-generated id; no part of the customer's file name MUST appear in any path. — tests: pending
- **UPL-005** When the last chunk arrives the server MUST check the zip signature (`PK\x03\x04` or the empty-archive end record) and refuse anything else; a valid upload becomes a package version in state `Queued`. — tests: pending
- **UPL-006** A package version MUST move only through `Uploading → Queued → Processing → Ready | Rejected`, plus `Processing → Queued` (the scanner was unavailable, PIP-003), `Ready → Disabled` (takedown or rescan hit) and `Disabled → Ready` (admin only). Any other transition MUST throw. — tests: PackageVersionStateTests
- **UPL-007** An upload not completed within 24 hours MUST be deleted with its chunks, and its reserved quota released. — tests: pending
- **UPL-008** A customer MUST be able to upload a new version of an existing package; the new version gets its own label, and the previous version keeps serving until the new one is `Ready` and the customer switches to it. — tests: pending
- **UPL-009** The customer-given title MUST be 1-120 characters of printable text; the original file name is kept only as display text, HTML-encoded on output. — tests: pending

## Behaviour and edge cases

The browser script splits the file and sends chunks with `PUT /uploads/{id}/chunks/{index}`; without JavaScript the
page explains that uploads need JavaScript (a single form post cannot pass Cloudflare's 100 MB limit). Resuming after a
dropped connection asks the server which chunks it has. Uploading counts against the daily upload limit when the
upload is created, not when it finishes.

## Security and privacy notes

The quarantine root is on the data disk, outside every directory nginx serves, and is not mounted into the content
container at all. Nothing in an upload is parsed by the web app beyond the zip signature; all real inspection
happens in the worker (package-pipeline.md).

## Configuration

`Uploads:QuarantineRoot` (required), `Uploads:ChunkSizeBytes` (default 8 MiB, max 8 MiB),
`Uploads:AbandonAfterHours` (default 24). Package size limit comes from quotas.md.

## Verification

Unit tests for the state machine and checks; end-to-end tests through `WebApplicationFactory` for chunk order, size
overrun, other-account access and zip signature.

## Known limitations

No resumable uploads across browser restarts (the browser must still hold the file). No upload by URL.

## Change log

- 2026-12-12: First draft (UPL-001..009).
- 2026-12-12: Added `Processing → Queued` so a scan that could not run goes back to the queue (UPL-006, for PIP-003).
- 2026-12-12: Implemented and tested the state machine (UPL-006).
