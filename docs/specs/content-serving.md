# Spec: Content serving and isolation

Status: Draft
ID prefix: CNT
Owner area: `deploy/content/` (nginx), `Kursvia.Web` (`ContentAuthController`), `tests/Kursvia.Content.Tests`

## Purpose

Serve customers' content so that a malicious package can harm nobody: not Kursvia's app or its users' sessions, not
other customers' content, and not visitors who are lured to it directly.

## Requirements

- **CNT-001** Content MUST be served only from the content domain, a registrable domain separate from the app domain; the app domain MUST never serve customer files. — tests: ContentServerTests
- **CNT-002** Each package version MUST be served from its own host `<label>.<content-domain>`, so each version is its own browser origin. — tests: ContentServerTests, ContentAccessTests
- **CNT-003** The content server MUST answer 404 for an unknown label, 410 for a disabled one, 405 for any method other than GET and HEAD, and MUST NOT list directories. — tests: ContentServerTests
- **CNT-004** The content server MUST NOT set cookies, and MUST strip any `Cookie` header before it reaches `content-auth`. — tests: ContentServerTests
- **CNT-005** Every HTML response MUST first be authorised by the web app's internal `content-auth` endpoint (nginx `auth_request`), which answers whether the label is live and which origins may frame it; the answer MAY be cached for at most 60 seconds. — tests: ContentServerTests, ContentAccessTests
- **CNT-006** HTML responses MUST carry `Content-Security-Policy` with `frame-ancestors` limited to `'self'` (the player frames the SCO on the same origin), the app domain plus the package's allowed sites (dispatch: any, unless the customer limits it; embed: the customer's list), `connect-src 'self' <app tracking origin>`, `form-action 'self'`, `base-uri 'self'`, `object-src 'none'`. — tests: ContentServerTests, ContentAccessTests
- **CNT-007** A request for an HTML file whose `Sec-Fetch-Dest` header is present and is not `iframe` or `frame` MUST be refused with 403, so hosted content cannot be opened as a stand-alone page. — tests: ContentServerTests
- **CNT-008** Every response MUST send `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, a `Permissions-Policy` that denies camera, microphone, geolocation, payment, USB, serial and HID, and a `Content-Type` from a fixed extension map (unknown extensions are never served, see PIP-008). — tests: ContentServerTests
- **CNT-009** The content container MUST run as a non-root user with a read-only root file system, all capabilities dropped, `no-new-privileges`, the content root mounted read-only, and no network route except to the web app's `content-auth` endpoint. Its two writable `tmpfs` mounts (`/tmp` and `/etc/nginx/conf.d`, where the image renders the templates) MUST be owned by the nginx user (uid 101), or nginx starts with no configuration. — tests: ContentServerTests, pending
- **CNT-010** The player files under `/_p/` MUST come from a shared read-only directory, the same for every label, and customer packages MUST NOT be able to override them (a package path starting with `_p/` is rejected by the pipeline). — tests: ContentServerTests, SafeZipExtractorTests
- **CNT-011** `ContentAuthController` MUST only answer requests from the content container's network and MUST NOT be reachable through the public proxy. — tests: ContentAuthEndpointTests
- **CNT-012** `ContentAuthController` MUST serve `GET /internal/content-auth` only on the internal port (`Internal:Port`, default 8090, never published), read the requested host and path from the `X-Original-Host` and `X-Original-URI` headers nginx sends, and answer 204 with `X-Frame-Ancestors` (a space-separated origin list for the CSP) when the label is live, or else 403 with `X-Content-Status` saying what nginx must answer: 404 for a host that is not `<label>.<content domain>` or an unknown label, 410 for a disabled label, 403 for the player page without a valid launch token for that label (nginx's `auth_request` only understands 2xx, 401 and 403). A request on another port, or one carrying `X-Forwarded-For` (it came through a proxy), MUST get 404. — tests: ContentAuthEndpointTests, ContentAccessTests
- **CNT-013** Labels that are not live (unknown, disabled, suspended) MUST answer 404 or 410 for every file, not only HTML: the label directory is moved out of the content root when a label stops being live (PIP-020), so nginx finds nothing to serve. — tests: ContentServerTests, DiskContentStoreTests

## Behaviour and edge cases

nginx extracts the label from the host with a `map` and serves `<content root>/<label>$uri`. Static assets other than
HTML are served without `auth_request` (fast path); they are harmless without an HTML page that loads them, and
disabled labels are removed from the content root's live set (renamed aside) so their assets 404 as well.
Older browsers that send no `Sec-Fetch-Dest` are allowed (the header cannot be forged by a page to bypass this).
Which sites may frame a label is the union of the app domain, the allowed sites of the package's embeds and, for
dispatches without an origin limit, any site (`*`); until embeds and dispatches exist, only the app domain.

## Security and privacy notes

Content CSP must allow `'unsafe-inline'` and `'unsafe-eval'` because authoring tools (Storyline, Captivate, iSpring,
Rise) rely on them; the protection is the per-package origin, not script restrictions. `connect-src` stops a package
from posting data to third parties with fetch/XHR; it cannot stop navigation-based leaks, which is why top-level
loading is refused (CNT-007) and the player sandboxes the SCO frame (player.md).

## Configuration

`Content:Domain` (for example `kursvia-content.com`), `Content:Scheme` (`https`; `http` only for local checks),
`Content:Root`, `App:Domain`, `Internal:Port` (8090). nginx gets
`CONTENT_DOMAIN`, `APP_ORIGIN` and `AUTH_URL` as environment variables, substituted into
`deploy/content/templates/default.conf.template` by the official image's template mechanism.

## Verification

`tests/Kursvia.Content.Tests` start the real nginx container (Testcontainers) with a fake `content-auth` and check
every status code, header and refusal above; a browser check in Chrome confirms label A cannot read label B's
`localStorage`.

Content addresses never carry a port: the content server must answer on the scheme's standard port (443 behind the
proxy), as the browser check found when nginx was on another port.

## Known limitations

A package can still show misleading content inside a customer's LMS frame; that is handled by abuse reports
(abuse.md), not by technical means.

## Change log

- 2026-12-12: First draft (CNT-001..011).
- 2026-12-12: Reviewed and approved by the owner before implementation.
- 2026-12-12: content-auth contract and not-live labels specified before implementation (CNT-012, CNT-013).
- 2026-12-12: content-auth denies with 403 + `X-Content-Status`, because nginx auth_request treats any other status as an error (CNT-012).
- 2026-12-12: nginx config (`deploy/content/templates`, image `nginxinc/nginx-unprivileged:1.30-alpine`) built and tested against the real container; tests found that root-owned tmpfs mounts leave nginx without a config and that the label regex must be quoted (CNT-009). The compose file that applies CNT-009 in production is still to come.
- 2026-12-12: `frame-ancestors` includes `'self'`, found in a browser check: the SCO's parent is the player on the same origin (CNT-006).
- 2026-12-12: `Content:Scheme` documented; content is served on the scheme's standard port (found in the embed browser check).
