# Kursvia

Free hosting for SCORM 1.2 and 2004 packages. Upload a zip; Kursvia scans and checks it, hosts it in isolation, and
gives you a dispatch zip for your LMS (results stay in your LMS) or an iframe snippet (results shown in Kursvia).

Status: early development. Specs are drafts in [docs/specs](docs/specs/README.md); nothing is deployed yet.

## How it fits together

```
Customer LMS page
 └ dispatch stub SCO (LMS origin; scorm-again cross-frame, wraps the LMS's own API)
    └ iframe https://<app-domain>/d/<dispatch id>  → redirect with a short-lived launch token
       └ https://<label>.<content-domain>/_p/launch.html   player: window.API / API_1484_11
          └ iframe /<launch href>                          the customer's content, same origin as the player
```

- **Web** (`src/Kursvia.Web`): public pages, accounts, dashboard, chunked uploads, dispatch and embed launches,
  tracking API, and the internal `content-auth` endpoint nginx asks before serving HTML.
- **Worker** (`src/Kursvia.Worker`): the package pipeline (ClamAV scan of the archive, safe extraction, ClamAV scan of
  every file, file-type rules, manifest checks, atomic publish) and weekly rescans.
- **Core** (`src/Kursvia.Core`): domain and abstractions, no framework dependencies.
- **Infrastructure** (`src/Kursvia.Infrastructure`): EF Core, ClamAV client, zip and manifest handling, storage, email.
- **Content** (`deploy/content`): a hardened nginx serving each package version from its own origin.

## How hosted content is kept safe

| Risk | Control |
|---|---|
| Known malware in an upload | ClamAV scans the archive and every extracted file; unreachable scanner means not published (PIP-002, 003, 007) |
| Zip tricks (path traversal, symlinks, zip bombs) | Extraction validates every name and counts real bytes (PIP-004..006) |
| Server-side code in a package | File-type allowlist of web assets only; executables refused by signature (PIP-008) |
| Malicious scripts in content | Each version has its own origin on a separate domain with no cookies; it cannot touch the app or other packages (CNT-001, 002, 004) |
| Hosted pages used for phishing | HTML only loads inside a frame, only on allowed sites (CNT-006, 007); abuse reports and takedown (abuse.md) |
| Compromise spreading to the LAN | Own VM, containers without privileges or Docker socket, firewall allowing only NPM in and SQL/ClamAV out (operations.md) |

## Develop

Requirements: .NET 10 SDK, Docker (for the integration and content tests).

```bash
dotnet build
dotnet test
```
