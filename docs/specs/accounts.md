# Spec: Accounts

Status: Draft
ID prefix: ACC
Owner area: `Kursvia.Web` (`AccountController`, `TwoFactorController`), ASP.NET Core Identity, `Kursvia.Infrastructure/Identity`

## Purpose

Free, open sign-up that is hard to abuse: anyone can create an account, but only a confirmed email address can
upload, and accounts are protected by strong sign-in rules.

## Requirements

- **ACC-001** Anyone MUST be able to register with an email address and a password of at least 12 characters that is not on the common-password list; registration MUST be switchable off with `Registration:Enabled=false` (the page then answers 404). — tests: pending
- **ACC-002** An account MUST confirm its email address before it can upload, create dispatches or embeds; the confirmation link MUST expire after 24 hours. — tests: pending
- **ACC-003** Registration, sign-in, resend-confirmation and password-reset MUST answer identically whether or not the address has an account. — tests: pending
- **ACC-004** Sign-in MUST lock the account for 15 minutes after 5 failed attempts and be rate limited per IP. — tests: pending
- **ACC-005** Users MUST be able to turn on authenticator-app two-factor sign-in with recovery codes; administrators MUST have it on before reaching admin pages. — tests: pending
- **ACC-006** Password reset MUST use a single-use link valid for 1 hour and sign the user out everywhere when used. — tests: pending
- **ACC-007** A user MUST be able to delete their account after re-entering the password; deletion removes packages (files and labels), dispatches, embeds, tracking data and pending uploads, and pseudonymises audit entries (audit-log.md). — tests: pending
- **ACC-008** Outgoing email MUST be sent through the owner's mailgate gateway (`Mailgate:BaseAddress`, `Mailgate:ApiKey`), using mailgate's `Mailgate.Client` package. Outside Development the web app MUST refuse to start without those settings, naming both, and a half-configured pair MUST stop start-up naming the missing one, because sign-up depends on confirmation emails; in Development without them, emails MUST be written to the log instead. — tests: EmailSetupTests
- **ACC-009** Each email MUST go to exactly one recipient. An address that is not one plain mailbox (no name, spaces, line breaks, commas or angle brackets) or a subject with control characters MUST be refused before anything is sent, and an address mailgate refuses or has suppressed MUST come back as a refusal with mailgate's reason, never be sent anywhere else. When mailgate cannot be reached or does not accept the site's key, the send MUST fail with an error that holds neither the key nor the message. — tests: EmailMessageTests, EmailSetupTests

## Behaviour and edge cases

Kursvia hands every email to mailgate, the owner's own gateway, which picks a provider, retries and handles bounces.
The From address and name are the `kursvia` site's settings in mailgate, so the app cannot set them. The
`Mailgate.Client` package retries temporary failures with an idempotency key, so a retry never sends twice. In
Development without mailgate settings emails are written to the log instead, so the confirmation link can be copied
from there.

## Security and privacy notes

Passwords hashed by ASP.NET Core Identity's default hasher. Two-factor secrets protected with Data Protection. Email
addresses are not written to logs, except by the Development-only log sender. The mailgate key is a secret
(`dotnet user-secrets` locally, `.env` on the VM), and mailgate accepts it only from the Kursvia VM's address.

## Configuration

`Registration:Enabled` (true), `Mailgate:BaseAddress` (mailgate's https address), `Mailgate:ApiKey` (the `kursvia`
site key), optionally `Mailgate:Timeout`, `Mailgate:MaxRetries`, `Mailgate:RetryDelay` (the client's own settings),
`Admin:Emails:N`.

## Verification

End-to-end tests with `WebApplicationFactory` and a capturing email sender for every flow above.

## Known limitations

No sign-in with Google/Microsoft; no organisations or team members in the first version.

## Change log

- 2026-12-12: First draft (ACC-001..008).
- 2026-12-15: Email goes through mailgate at the owner's choice, using its `Mailgate.Client` package (ACC-008 reworded, ACC-009 added); the SMTP settings are gone.
