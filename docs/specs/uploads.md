# Spec: Uploads

Status: Draft
ID prefix: UPL
Owner area: `Kursvia.Web` (upload endpoints), `Kursvia.Core/Packages`, `Kursvia.Infrastructure/Storage`

## Purpose

Let a signed-in customer send a SCORM zip of up to 500 MB through Cloudflare (which refuses request bodies over
100 MB) and get a package record that the pipeline can process, without the file ever being reachable from the web
before it has been checked.

## Requirements

- **UPL-001** An upload MUST be sent in chunks of at most 8 MiB; the server MUST refuse a chunk larger than that, a chunk out of order, or a chunk for an upload that belongs to another account (404). — tests: UploadRulesTests, UploadServiceTests, UploadsEndpointTests
- **UPL-002** Before accepting the first chunk the server MUST check the declared total size against the per-package limit and the account's remaining storage quota (see quotas.md), and refuse with a clear message when either would be exceeded. — tests: UploadServiceTests, QuotaPolicyTests, UploadsEndpointTests
- **UPL-003** The server MUST stop accepting chunks once the bytes received exceed the declared size, and MUST NOT trust the declared size or file name for anything but that check. — tests: UploadRulesTests, DiskQuarantineTests
- **UPL-004** Chunks MUST be written only under the quarantine root, in a directory named by a server-generated id; no part of the customer's file name MUST appear in any path. — tests: DiskQuarantineTests, UploadsEndpointTests
- **UPL-005** When the last chunk arrives the server MUST check the zip signature (`PK\x03\x04` or the empty-archive end record) and refuse anything else; a valid upload becomes a package version in state `Queued`. — tests: UploadServiceTests, UploadsEndpointTests
- **UPL-006** A package version MUST move only through `Uploading → Queued → Processing → Ready | Rejected`, plus `Processing → Queued` (the scanner was unavailable, PIP-003), `Ready → Disabled` (takedown or rescan hit) and `Disabled → Ready` (admin only). Any other transition MUST throw. — tests: PackageVersionStateTests
- **UPL-007** An upload not completed within 24 hours MUST be deleted with its chunks, and its reserved quota released. — tests: MaintenanceTests, EfPackageStoreTests
- **UPL-008** A customer MUST be able to upload a new version of an existing package; the new version gets its own label, and the previous version keeps serving until the new one is `Ready` and the customer switches to it. — tests: UploadServiceTests, PackageProcessorTests, pending
- **UPL-009** The customer-given title MUST be 1-120 characters of printable text; the original file name is kept only as display text, HTML-encoded on output. — tests: UploadRulesTests
- **UPL-010** `UploadsController` MUST offer, to signed-in users only: `POST /api/uploads` (title, file name, size, optional package id) answering 201 with the upload id, chunk size and chunk count; `PUT /api/uploads/{id}/chunks/{index}`; `GET /api/uploads/{id}` (state and chunks received, for resuming); `POST /api/uploads/{id}/complete` answering 202. Refusals answer 400 (invalid), 404 (not found or not yours), 409 (wrong order or state) or 413 (limit), each with a message for the customer. — tests: UploadsEndpointTests
- **UPL-011** Every chunk except the last MUST be exactly the chunk size, and the last MUST be exactly the remainder of the declared size; any other length is refused and nothing of it is kept. — tests: UploadRulesTests, UploadServiceTests, UploadsEndpointTests
- **UPL-012** Package and version ids in URLs MUST be random (never sequential), and a version MUST be looked up only through its owner's packages. — tests: UploadServiceTests, EfPackageStoreTests, UploadsEndpointTests

## Behaviour and edge cases

The browser script splits the file and sends chunks with `PUT /uploads/{id}/chunks/{index}`; without JavaScript the
page explains that uploads need JavaScript (a single form post cannot pass Cloudflare's 100 MB limit). Resuming after a
dropped connection asks the server which chunks it has. Uploading counts against the daily upload limit when the
upload is created, not when it finishes. A chunk index lower than the next expected one is answered 409 with the
expected index, so a client that lost a response can resume without sending data twice. A completed upload that is not
a zip is deleted with its record (and its package, when that package has no other version), and the customer is told.

## Security and privacy notes

The quarantine root is on the data disk, outside every directory nginx serves, and is not mounted into the content
container at all. Nothing in an upload is parsed by the web app beyond the zip signature; all real inspection
happens in the worker (package-pipeline.md).

## Configuration

`Storage:QuarantineRoot` (required), `Uploads:ChunkSize` (default and maximum 8 MiB). Unfinished uploads are removed
after 24 hours (fixed, `UploadJanitor.AbandonAfter`). The package size limit comes from quotas.md.

## Verification

Unit tests for the state machine and checks; end-to-end tests through `WebApplicationFactory` for chunk order, size
overrun, other-account access and zip signature.

## Known limitations

No resumable uploads across browser restarts (the browser must still hold the file). No upload by URL.

## Change log

- 2026-12-12: First draft (UPL-001..009).
- 2026-12-12: Added `Processing → Queued` so a scan that could not run goes back to the queue (UPL-006, for PIP-003).
- 2026-12-12: Implemented and tested the state machine (UPL-006).
- 2026-12-12: API shape, exact chunk sizes and random ids specified before implementation (UPL-010..012).
- 2026-12-12: Upload endpoints, quarantine, quota checks and the 24-hour clean-up built and tested (UPL-001..005, 007, 009..012). Switching the live version (UPL-008) waits for the dashboard.
