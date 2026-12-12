# Spec: Quotas

Status: Draft
ID prefix: QTA
Owner area: `Kursvia.Core/Quotas`, `Kursvia.Web`, `Kursvia.Worker`

## Purpose

Keep the free service sustainable and unattractive for abuse by giving every account fixed, visible limits.

## Requirements

- **QTA-001** Each account MUST have limits for: total storage (default 2 GB), package size (500 MB), number of packages (50), uploads per day (20) and launches per calendar month (10,000); an administrator MUST be able to raise them per account. — tests: QuotaPolicyTests, pending
- **QTA-002** Storage MUST count the extracted size of every stored version plus reserved space for uploads in progress. — tests: QuotaPolicyTests, EfPackageStoreTests, UploadServiceTests
- **QTA-003** An action that would exceed a limit MUST be refused before any work is done, with a message naming the limit and the current use. — tests: QuotaPolicyTests, UploadsEndpointTests
- **QTA-004** When the monthly launch limit is reached, launches MUST show a plain "launch limit reached for this month" page to the learner and the owner MUST be emailed once. — tests: pending
- **QTA-005** The dashboard MUST show current use against each limit. — tests: pending
- **QTA-006** Quota checks MUST go through one `IQuotaPolicy` so limits can change without touching callers. — tests: QuotaPolicyTests

## Behaviour and edge cases

Deleting a version frees its storage at once. The month for launches is UTC.

## Security and privacy notes

Limits also bound the damage of a stolen account.

## Configuration

`Quotas:StorageBytes` (2 GiB), `Quotas:PackageBytes` (500 MiB), `Quotas:MaxPackages` (50), `Quotas:UploadsPerDay`
(20), `Quotas:LaunchesPerMonth` (10,000). Raising them per account (QTA-001) waits for the admin pages.

## Verification

Unit tests for `IQuotaPolicy`; end-to-end tests for refused uploads and launches.

## Known limitations

No paid plans; limits are the same for everyone unless an administrator changes them.

## Change log

- 2026-12-12: First draft (QTA-001..006).
- 2026-12-12: Upload quotas built and tested (QTA-001 defaults, QTA-002, QTA-003, QTA-006).
