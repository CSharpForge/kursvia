# Spec: Web security (app domain)

Status: Draft
ID prefix: SEC
Owner area: `Kursvia.Web` (middleware, `Program.cs`)

## Purpose

Keep the app domain, where accounts and sessions live, at the same standard as the owner's other sites
(securityheaders.com A+, SSL Labs A+).

## Requirements

- **SEC-001** Every response MUST send a CSP with `default-src 'self'`, no `'unsafe-inline'` or `'unsafe-eval'` in `script-src`, `frame-ancestors 'none'`, `frame-src` limited to the content domain wildcard, `form-action 'self'`, `base-uri 'self'`, `object-src 'none'`. — tests: pending
- **SEC-002** Every response MUST send `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, a restrictive `Permissions-Policy`, and `Cross-Origin-Opener-Policy: same-origin`. — tests: pending
- **SEC-003** Cookies MUST be `Secure`, `HttpOnly` and `SameSite=Lax` (or Strict) with the `__Host-` prefix; no cookie MUST be scoped to a parent domain. — tests: pending
- **SEC-004** Every state-changing request MUST be protected against CSRF (antiforgery tokens on forms, origin checks on JSON endpoints). — tests: pending
- **SEC-005** Sign-in, registration, password reset, abuse reports, uploads and tracking MUST be rate limited per IP, using the real client IP from the trusted proxy (`X-Forwarded-For` from NPM, which takes it from `CF-Connecting-IP`). — tests: pending
- **SEC-006** Error pages MUST show a request id and never a stack trace outside Development. — tests: pending
- **SEC-007** HSTS MUST be sent by NPM, not by the app (so it is not sent twice). — tests: manual

## Behaviour and edge cases

The content domain has its own, different policy (content-serving.md).

## Security and privacy notes

Forwarded headers are trusted only because the app is reachable only through NPM (operations.md firewall).

## Configuration

`Proxy:TrustForwardedHeaders` (true in production), `App:Domain`, `Content:Domain`.

## Verification

End-to-end header tests; securityheaders.com and SSL Labs after deployment.

## Known limitations

None yet.

## Change log

- 2026-12-12: First draft (SEC-001..007).
