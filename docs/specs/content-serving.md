# Spec: Content serving and isolation

Status: Draft
ID prefix: CNT
Owner area: `deploy/content/` (nginx), `Kursvia.Web` (`ContentAuthController`), `tests/Kursvia.Content.Tests`

## Purpose

Serve customers' content so that a malicious package can harm nobody: not Kursvia's app or its users' sessions, not
other customers' content, and not visitors who are lured to it directly.

## Requirements

- **CNT-001** Content MUST be served only from the content domain, a registrable domain separate from the app domain; the app domain MUST never serve customer files. — tests: pending
- **CNT-002** Each package version MUST be served from its own host `<label>.<content-domain>`, so each version is its own browser origin. — tests: pending
- **CNT-003** The content server MUST answer 404 for an unknown label, 410 for a disabled one, 405 for any method other than GET and HEAD, and MUST NOT list directories. — tests: pending
- **CNT-004** The content server MUST NOT set cookies, and MUST strip any `Cookie` header before it reaches `content-auth`. — tests: pending
- **CNT-005** Every HTML response MUST first be authorised by the web app's internal `content-auth` endpoint (nginx `auth_request`), which answers whether the label is live and which origins may frame it; the answer MAY be cached for at most 60 seconds. — tests: pending
- **CNT-006** HTML responses MUST carry `Content-Security-Policy` with `frame-ancestors` limited to the app domain plus the package's allowed sites (dispatch: any, unless the customer limits it; embed: the customer's list), `connect-src 'self' <app tracking origin>`, `form-action 'self'`, `base-uri 'self'`, `object-src 'none'`. — tests: pending
- **CNT-007** A request for an HTML file whose `Sec-Fetch-Dest` header is present and is not `iframe` or `frame` MUST be refused with 403, so hosted content cannot be opened as a stand-alone page. — tests: pending
- **CNT-008** Every response MUST send `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, a `Permissions-Policy` that denies camera, microphone, geolocation, payment, USB, serial and HID, and a `Content-Type` from a fixed extension map (unknown extensions are never served, see PIP-008). — tests: pending
- **CNT-009** The content container MUST run as a non-root user with a read-only root file system, all capabilities dropped, `no-new-privileges`, the content root mounted read-only, and no network route except to the web app's `content-auth` endpoint. — tests: pending
- **CNT-010** The player files under `/_p/` MUST come from a shared read-only directory, the same for every label, and customer packages MUST NOT be able to override them (a package path starting with `_p/` is rejected by the pipeline). — tests: pending
- **CNT-011** `ContentAuthController` MUST only answer requests from the content container's network and MUST NOT be reachable through the public proxy. — tests: pending

## Behaviour and edge cases

nginx extracts the label from the host with a `map` and serves `<content root>/<label>$uri`. Static assets other than
HTML are served without `auth_request` (fast path); they are harmless without an HTML page that loads them, and
disabled labels are removed from the content root's live set (renamed aside) so their assets 404 as well.
Older browsers that send no `Sec-Fetch-Dest` are allowed (the header cannot be forged by a page to bypass this).

## Security and privacy notes

Content CSP must allow `'unsafe-inline'` and `'unsafe-eval'` because authoring tools (Storyline, Captivate, iSpring,
Rise) rely on them; the protection is the per-package origin, not script restrictions. `connect-src` stops a package
from posting data to third parties with fetch/XHR; it cannot stop navigation-based leaks, which is why top-level
loading is refused (CNT-007) and the player sandboxes the SCO frame (player.md).

## Configuration

`Content:Domain`, `Content:Root`, `App:Domain`, nginx variables rendered from `deploy/content/nginx.conf.template`.

## Verification

`tests/Kursvia.Content.Tests` start the real nginx container (Testcontainers) with a fake `content-auth` and check
every status code, header and refusal above; a browser check in Chrome confirms label A cannot read label B's
`localStorage`.

## Known limitations

A package can still show misleading content inside a customer's LMS frame; that is handled by abuse reports
(abuse.md), not by technical means.

## Change log

- 2026-12-12: First draft (CNT-001..011).
- 2026-12-12: Reviewed and approved by the owner before implementation.
