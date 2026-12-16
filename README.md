# Kursvia

**Free, open-source hosting for SCORM courses.** Upload a course once, then launch it from any LMS or web page.
Every file is checked before it goes live, and every course runs in its own isolated corner of the web.

[![Licence: MIT](https://img.shields.io/badge/licence-MIT-2742C4)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-2742C4)
![SCORM 1.2 and 2004](https://img.shields.io/badge/SCORM-1.2%20%7C%202004-2742C4)

> **Status: early development.** The upload pipeline, the isolated content server, the course player, iframe embeds
> and dispatch zips are built and tested; accounts and the web interface are next. Nothing is deployed publicly yet. See
> [what works today](#what-works-today).

---

## Why Kursvia

Authoring tools (Storyline, Captivate, iSpring, Rise) export courses as SCORM zips. Putting the same course into
several learning management systems means uploading it to each one, and updating it means doing that again.

Kursvia hosts the course once and gives you two ways to use it:

- **A dispatch zip** — a tiny SCORM package you import into any LMS. It plays the course hosted by Kursvia, and
  completion and scores still land in *your* LMS's gradebook.
- **An iframe snippet** — paste it into any web page on the sites you allow. Results are stored by Kursvia and
  shown to you.

Publish a new version and every dispatch and embed follows it.

## How it works

```mermaid
flowchart LR
    A[Upload a SCORM zip<br/>in 8 MB parts] --> B[Quarantine]
    B --> C{Checks}
    C -- any check fails --> R[Rejected<br/>file and reason shown]
    C -- all pass --> P[Published on its own<br/>address: label.content-domain]
    P --> D[Dispatch zip<br/>in your LMS]
    P --> E[Iframe snippet<br/>on your site]
```

In the learner's browser, the course runs inside Kursvia's player, which provides the SCORM runtime
([scorm-again](https://github.com/jcputney/scorm-again)):

```
Your LMS or web page
 └ Kursvia player on https://<label>.<content-domain>/_p/launch.html   (signed, short-lived launch token)
    └ the course, same origin, in a sandboxed frame                     (finds window.API / API_1484_11)
```

## What every upload goes through

Nothing is published until every check passes. If the virus scanner can't be reached, the upload waits and is tried
again later; it is never published unscanned.

| Check | What it does |
|---|---|
| Archive scan | The whole zip is scanned by ClamAV before it is opened. |
| Safe unpacking | Names that escape the folder, links, encrypted entries, zip bombs, sizes that lie, and names that differ only by case or accent are refused. Real bytes are counted; header sizes are never trusted. |
| File scan | Every unpacked file is scanned on its own. Files too big for the scanner are refused, never waved through. |
| Web files only | Pages, scripts, styles, images, audio, video, fonts and PDFs. Programs are caught by their content even when renamed to `.js`; nested archives are refused. |
| Manifest | `imsmanifest.xml` is parsed with document type declarations turned off; SCORM 1.2 and 2004 (2nd–4th edition) are recognised; every file it names must exist with exactly that name. |
| Weekly rescan | Published courses are scanned again with fresh signatures; a hit takes the course offline at once. |

A rejected upload tells its owner which file stopped it and why, in plain words.

## How a course is kept apart from everything else

A virus scanner only knows threats it has seen before, so Kursvia assumes a course may contain hostile scripts and
contains them in the browser:

- **One origin per version.** Each published version is served from its own random 26-character host on a separate,
  content-only domain. A course's scripts cannot read Kursvia's session, your account, or another course.
- **Frames only.** Course pages refuse to load as a page of their own, so they cannot be used for phishing, and only
  the sites you allowed may frame them (`frame-ancestors`).
- **Nothing to steal, nowhere to send it.** No cookies on the content domain; `connect-src` and `form-action` limit
  where a page can send data.
- **Static files only.** The content server is a hardened, unprivileged nginx with a read-only file system; nothing
  in a course ever runs on the server.
- **Its own machine.** The service runs on its own VM; its firewall lets the containers reach only the database, the
  virus scanner and DNS on the local network.

## What works today

| Area | Status |
|---|---|
| Chunked upload API with quotas (2 GB storage, 500 MB per course, 50 courses, 20 uploads a day) | Built and tested |
| Check pipeline and worker (scan, unpack, file rules, manifest, publish, retries, rescans) | Built and tested, end to end with real ClamAV and SQL Server |
| Content server (nginx) with per-version origins and content checks | Built and tested against the real container |
| Player with scorm-again 3.7.0 | Built; checked in Chrome with a SCORM 1.2 course, including resume |
| Iframe embeds with learner tracking, resume and results (JSON and CSV) | Built and tested; checked end to end in Chrome |
| Dispatch zip for LMSs (on/off, expiry, launch limit, allowed LMS sites) | Built and tested; checked in Chrome with a pretend LMS; a real-LMS check (Moodle) is next |
| Email through mailgate (one recipient per email, refusals reported) | Built and tested |
| Accounts, dashboard and the public website | Planned (design chosen) |
| cmi5, xAPI, AICC, LTI, full SCORM 2004 sequencing | Not planned for the first version |

## Getting started

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Docker (the integration tests start real
SQL Server, ClamAV and nginx containers).

Email goes through [mailgate](https://github.com/CSharpForge/mailgate), the maintainer's email gateway. Its client
package, `Mailgate.Client`, is published only to GitHub Packages, so restoring needs a GitHub token (classic) with
`read:packages` that can read the CSharpForge packages, in `MAILGATE_PACKAGES_TOKEN` (see [`nuget.config`](nuget.config)).
Without one, `dotnet restore` fails on that package.

```bash
git clone https://github.com/CSharpForge/kursvia.git
cd kursvia
export MAILGATE_PACKAGES_TOKEN=...                # read:packages token; never commit it
dotnet build                                      # warnings are errors
dotnet test --project tests/Kursvia.Core.Tests    # fast: domain, pipeline, spec checks
dotnet test                                       # everything, with containers (a few minutes)
```

The web app and the worker read these settings (environment variables use `__` instead of `:`); they refuse to start
when a required one is missing.

| Setting | Example | Used by |
|---|---|---|
| `ConnectionStrings:Kursvia` | SQL Server connection string | web, worker |
| `Storage:QuarantineRoot`, `Storage:WorkRoot`, `Content:Root` | `/srv/quarantine`, `/srv/work`, `/srv/content` (one file system) | web, worker |
| `ClamAv:Host`, `ClamAv:Port` | `clamav`, `3310` | worker |
| `Content:Domain`, `App:Origin` | `example-content.com`, `https://example.com` | web |
| `Content:Scheme` | `https` (content is always served on the scheme's standard port) | web |
| `Launch:SigningKey` | 32+ random bytes, base64 | web |
| `Internal:Port` | `8090` (never published; nginx asks the app here) | web |
| `Mailgate:BaseAddress`, `Mailgate:ApiKey` | mailgate's https address and the site's key (in Development without them, emails go to the log) | web |

The content server lives in [`deploy/content`](deploy/content); the VM firewall in [`deploy/firewall.sh`](deploy/firewall.sh).

## Project layout

```
src/Kursvia.Core            domain, pipeline steps, services; no framework dependencies
src/Kursvia.Infrastructure  EF Core (SQL Server), ClamAV client, zip and manifest handling, storage
src/Kursvia.Web             upload, embed, launch (/e/{id}) and tracking APIs; content-auth for nginx
src/Kursvia.Worker          runs the check pipeline, retries, clean-up and rescans
deploy/content              nginx templates and the player (with vendored scorm-again)
docs/specs                  one spec per feature: the contract for what the code must do
tests/                      unit, SQL Server, ClamAV, nginx and full-stack tests
```

## How it is built

- **Spec first.** Every feature has a spec in [`docs/specs`](docs/specs/README.md) with numbered requirements. A
  test suite fails the build if a requirement names a test that doesn't exist.
- **Test first.** Each requirement starts as a failing test. Security checks are tested against real containers
  (ClamAV, SQL Server, nginx), not mocks, and the player was checked in a real browser.
- **SOLID.** The pipeline is a list of small, independent steps behind one interface; supporting another SCORM
  version means adding a handler, not editing the reader.
- **Zero warnings.** Analyzers run on every build and warnings fail it.

## Contributing

Issues and pull requests are welcome. Please read the spec for the area you touch first: change the requirement, add
the failing test, then the code, all in the same pull request. For security problems, see [SECURITY.md](SECURITY.md)
rather than opening a public issue.

## Licence

Kursvia is released under the [MIT licence](LICENSE) © 2026 Abdullah Alatyyat. It builds on other open-source work;
see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), with special thanks to Jonathan Putney's
[scorm-again](https://github.com/jcputney/scorm-again), the SCORM runtime inside the player.

"SCORM" is a registered trademark of the U.S. Department of Defense (ADL Initiative). Kursvia is not affiliated with
or endorsed by ADL or Rustici Software.
