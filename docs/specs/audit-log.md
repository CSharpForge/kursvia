# Spec: Audit log

Status: Draft
ID prefix: AUD
Owner area: `Kursvia.Core/Audit`, `Kursvia.Infrastructure/Audit`, `Kursvia.Web` (`AdminController`)

## Purpose

Record who did what to accounts and content, so takedowns, disputes and security incidents can be reconstructed.

## Requirements

- **AUD-001** The system MUST record: sign-in success and failure, two-factor changes, password reset, account deletion, upload created, version published or rejected (with reason), version disabled or re-enabled, dispatch and embed created, changed or deleted, abuse report filed and resolved, quota changed by an administrator. — tests: pending
- **AUD-002** Every audit action MUST be a constant in `AuditActions` and listed in this spec by its exact name. — tests: pending
- **AUD-003** Entries MUST store a pseudonymous user key (HMAC of the user id with a secret pepper), never the email address; deleting an account MUST leave its entries unlinkable. — tests: pending
- **AUD-004** Entries MUST be append-only and hash-chained, so a removed or edited entry is detectable. — tests: pending
- **AUD-005** Entries older than the retention period (default 2 years) MUST be deleted by the daily retention job. — tests: pending
- **AUD-006** Administrators MUST be able to read and filter the log; nobody MUST be able to change it through the app. — tests: pending

## Behaviour and edge cases

The list of action names is filled in as each feature is built (AUD-002 is enforced by a spec test once
`AuditActions` exists).

## Security and privacy notes

The pepper is a deployment secret; changing it breaks the link between existing entries and future deletions, so it
MUST never change once entries exist (same rule as Fortlens).

## Configuration

`Audit:Pepper` (required, 32+ random characters), `Audit:RetentionDays` (730).

## Verification

Unit tests for hashing and chaining; integration tests against SQL Server.

## Known limitations

The log lives in the same database as the app; it is tamper-evident, not tamper-proof.

## Change log

- 2026-12-12: First draft (AUD-001..006).
