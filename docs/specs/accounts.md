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
- **ACC-008** Without a configured email sender outside Development the app MUST refuse to start, because sign-up depends on confirmation emails. — tests: pending

## Behaviour and edge cases

In Development emails are written to the log instead of being sent. The email provider is not chosen yet; the app
talks plain SMTP with STARTTLS through an `IEmailSender`, so any provider works.

## Security and privacy notes

Passwords hashed by ASP.NET Core Identity's default hasher. Two-factor secrets protected with Data Protection. Email
addresses are not written to logs.

## Configuration

`Registration:Enabled` (true), `Smtp:Host`, `Smtp:Port` (587), `Smtp:Username`, `Smtp:Password`, `Smtp:FromAddress`,
`Admin:Emails:N`.

## Verification

End-to-end tests with `WebApplicationFactory` and a capturing email sender for every flow above.

## Known limitations

No sign-in with Google/Microsoft; no organisations or team members in the first version.

## Change log

- 2026-12-12: First draft (ACC-001..008).
