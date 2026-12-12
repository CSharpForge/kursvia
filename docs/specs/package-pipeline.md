# Spec: Package pipeline

Status: Draft
ID prefix: PIP
Owner area: `Kursvia.Worker`, `Kursvia.Core/Pipeline`, `Kursvia.Infrastructure/Scanning`, `Kursvia.Infrastructure/Packages`

## Purpose

Turn a queued upload into published content only when it is free of known malware, cannot escape its directory,
contains only web assets, and is a valid SCORM 1.2 or 2004 package. Fail closed: when in doubt, the package is not
published.

## Requirements

- **PIP-001** The pipeline MUST run as an ordered list of independent steps behind one interface (`IPackagePipelineStep`); a step either passes the package on or rejects it with a reason; the first rejection stops the run. — tests: PackagePipelineTests, PipelineEndToEndTests
- **PIP-002** The whole archive MUST be scanned by ClamAV (clamd `INSTREAM`) before extraction. A `FOUND` reply rejects the package with "A virus scanner flagged this file" and the signature name. An archive larger than the scanner's stream limit is not scanned whole; it still passes the per-file scan (PIP-007), which every file must pass. — tests: ClamAvProtocolTests, ClamAvContainerTests, ScanStepTests, PipelineEndToEndTests
- **PIP-003** If ClamAV cannot be reached, times out or answers anything other than `OK` or `FOUND`, the package MUST stay `Queued` and be retried with backoff (1, 5, 15, 60 minutes, then hourly); it MUST never be published unscanned. — tests: ClamAvProtocolTests, ScanStepTests, RetryScheduleTests, PackageProcessorTests
- **PIP-004** Extraction MUST reject the package if any entry name is absolute, has a drive letter, contains `..` segments, backslashes, NUL or control characters, or resolves outside the extraction directory after normalisation. — tests: SafeZipExtractorTests
- **PIP-005** Extraction MUST reject symbolic links, encrypted entries, more than 5,000 entries, total uncompressed size over the package limit, any entry that unpacks to more than 1 MiB with a compression ratio over 100:1 (smaller repetitive files are normal), and two entries whose names differ only by case or Unicode normalisation. — tests: SafeZipExtractorTests
- **PIP-006** Extraction MUST count bytes as it writes them and stop at the limits, never trusting the sizes declared in the zip headers; an entry whose compressed data is larger than what it unpacks to (an understated size) MUST be refused as damaged. — tests: SafeZipExtractorTests
- **PIP-007** Every extracted file MUST be scanned by ClamAV individually. A file larger than the scanner's stream limit (100 MB on the current clamd, which would otherwise be skipped and reported clean) MUST reject the package. — tests: ScanStepTests, PipelineEndToEndTests, ByteSizeTests
- **PIP-008** Only allowed file types MUST be accepted, by extension and, for executables, by content signature: html, htm, js, mjs, css, json, xml, xsd, dtd, txt, vtt, srt, csv, md, svg, png, jpg, jpeg, gif, webp, avif, ico, bmp, woff, woff2, ttf, otf, eot, mp3, m4a, aac, wav, ogg, oga, mp4, m4v, webm, ogv, pdf, wasm. Anything else, including a file whose bytes start with an ELF, PE (`MZ`) or Mach-O header, MUST reject the package and name the file. — tests: FileTypePolicyTests, CheckStepTests, PipelineEndToEndTests
- **PIP-009** Nested archives (zip, 7z, rar, tar, gz) MUST reject the package. — tests: FileTypePolicyTests
- **PIP-010** `imsmanifest.xml` MUST exist at the package root and be parsed with DTD processing prohibited and no XML resolver; a missing, malformed or over-1 MB manifest rejects the package. — tests: ManifestReaderTests
- **PIP-011** The pipeline MUST detect the SCORM version from the manifest (`schemaversion` and namespaces: 1.2, 2004 2nd/3rd/4th edition) and reject any other. — tests: ManifestReaderTests, PipelineEndToEndTests
- **PIP-012** Every SCO's launch `href` and every file listed by a resource MUST exist in the package; a launch href that is absolute (`http:`, `//`) MUST reject the package. — tests: ManifestReaderTests
- **PIP-013** Publishing MUST move the checked files to `<content root>/<label>/` in one rename on the same file system, so a label is either complete or absent; the label MUST be 26 characters from a CSPRNG in lower-case base32. — tests: ContentLabelTests, DiskContentStoreTests
- **PIP-014** On rejection the quarantine copy and the extraction directory MUST be deleted, the reason stored on the version, and the owner told on their dashboard. — tests: PackageProcessorTests, UploadToPublishTests
- **PIP-015** Each stored package MUST be rescanned at least weekly; a `FOUND` result MUST disable the version at once (content answers 410) and record an audit entry. — tests: MaintenanceTests, EfPackageStoreTests, pending
- **PIP-016** Steps for a given SCORM version MUST be supplied by an `IScormVersionHandler`, so adding a version is a new class, not an edit to the pipeline. — tests: ManifestReaderTests
- **PIP-017** A package containing any path under `_p/` (reserved for the player, CNT-010) MUST be rejected. — tests: SafeZipExtractorTests
- **PIP-018** The worker MUST take one queued version at a time per processing slot, only once its next attempt time has come, and two slots MUST never take the same version. A version found `Processing` when the worker starts (it was interrupted) MUST go back to the queue. — tests: EfPackageStoreTests, PackageProcessorTests, UploadToPublishTests
- **PIP-019** When a version passes, the worker MUST publish it under a new label, record its unpacked size (for quotas) and the launch path of its first SCO (for launches, EMB-002), make it the package's live version if the package has none yet, and delete the quarantine copy and the work directory. — tests: PackageProcessorTests, UploadToPublishTests
- **PIP-020** When a rescan finds malware, the label MUST be taken out of service at once (moved aside so neither pages nor assets are served) and the version disabled with the detection named; a rescan that cannot reach the scanner MUST leave the version as it is and try again later. — tests: MaintenanceTests, DiskContentStoreTests

## Behaviour and edge cases

Order: archive scan → safe extraction → per-file scan → file policy → nested-archive check → manifest → resource
check → publish. Rejection reasons are written for the customer ("`media/intro.exe` is a program file; Kursvia only
hosts web content"). The worker processes one package at a time per CPU (`Pipeline:Concurrency`).

## Security and privacy notes

The worker has no Docker socket and no write access to the published content after the publish rename (the content
root is mounted read-only into nginx). The extraction directory is on the data disk, never under `/tmp` of a
container. ClamAV is reached over the LAN at `ClamAv:Host:Port`; the host firewall allows only that destination.
ClamAV catches known malware only: the browser-side isolation in content-serving.md is what contains malicious
scripts that no scanner knows.

## Configuration

`ClamAv:Host`, `ClamAv:Port` (3310), `ClamAv:TimeoutMs` (30000), `ClamAv:MaxStreamBytes` (104857600, must match
clamd's `StreamMaxLength`), `Pipeline:Concurrency` (2 slots), `Pipeline:IdleSeconds` (5, wait when the queue is
empty), `Maintenance:IntervalMinutes` (60, abandoned uploads and rescans), `Maintenance:RescanBatch` (50),
`Content:Root`, `Storage:QuarantineRoot`, `Storage:WorkRoot` (all three required, on one file system). The entry
limit (5,000) and ratio (100:1 from 1 MiB) are fixed in `PipelineLimits.Default`; the unpacked-size limit follows
`Quotas:PackageBytes`.

## Verification

Unit tests per step with crafted zips (traversal, symlink, encrypted, bomb, case collision, oversize, nested,
executables renamed to `.js`). Integration tests with the official `clamav/clamav` image (Testcontainers) and the
EICAR test string at the top level and in a nested folder; a stopped ClamAV leaves the package queued.

## Known limitations

ClamAV detects known signatures only. SCORM 2004 sequencing rules are read but not validated in depth. Flash (`.swf`)
content is refused.

## Change log

- 2026-12-12: First draft (PIP-001..017).
- 2026-12-12: Reviewed and approved by the owner before implementation.
- 2026-12-12: Archives over the scanner's 100 MB stream limit rely on the per-file scan instead of the whole-archive scan (PIP-002); found while implementing, since packages may be 500 MB.
- 2026-12-12: While implementing: the 100:1 ratio applies from 1 MiB unpacked (PIP-005), and understated sizes are refused as damaged (PIP-006); both found by tests.
- 2026-12-12: Implemented and tested PIP-001, 002, 004..013, 016, 017 and the scanner side of PIP-003; PIP-014 (clean-up on rejection), PIP-015 (rescans) and the retry schedule wait for the worker.
- 2026-12-12: Worker rules specified before implementation: claiming and recovery (PIP-018), what passing does (PIP-019), what a rescan hit does (PIP-020).
- 2026-12-12: Worker built: retry schedule (PIP-003), clean-up on rejection (PIP-014), weekly rescans (PIP-015, owner email and audit entry still pending), claiming and recovery (PIP-018), publishing (PIP-019), rescan takedown (PIP-020); tested end to end with SQL Server and ClamAV.
- 2026-12-12: Publishing records the first SCO's launch path (PIP-019), which launches need.
