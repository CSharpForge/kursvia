# Kursvia: working rules

Kursvia is a free SCORM hosting service: customers upload SCORM 1.2/2004 zips, every upload is virus-scanned and
validated, content is served from an isolated origin per package on a separate content domain, and customers take it
to their LMS with a dispatch zip (tracking stays in the LMS) or an iframe snippet (tracking in Kursvia).
.NET 10, ASP.NET Core MVC, SQL Server, scorm-again (MIT) as the SCORM runtime, nginx for content. See `README.md` for
architecture and `docs/specs/` for what each feature must do.

## Rules for every change

1. **Spec-driven.** Every feature has a spec in `docs/specs/` (index and rules in `docs/specs/README.md`). Write or
   change the requirement first, then its tests, then the code, and commit all three together. A new controller,
   setting, audit action or user-visible behaviour needs a requirement before code. `SpecConsistencyTests` fail when
   specs drift: fix the spec or the code, never weaken the test. Security-relevant or user-visible specs are shown to
   the owner before their code is written.
2. **Test-driven.** Red, green, refactor. No production code without a failing test that asked for it; a bug gets a
   failing test before its fix. Tests cite requirement ids in their class or method names' documentation.
3. **SOLID.** `Kursvia.Core` holds the domain and the abstractions (`IVirusScanner`, `IContentStore`,
   `IQuotaPolicy`, `ILaunchTokenIssuer`, `IClock`, `IEmailSender`, `IPackagePipelineStep`, `IScormVersionHandler`)
   and references no framework. `Kursvia.Infrastructure` implements them; `Kursvia.Web` and `Kursvia.Worker` only
   compose. One job per class; extend by adding a class (a new pipeline step, a new SCORM version handler), not by
   editing a switch. Time, randomness, file system, network and database are always injected. Shared contract tests
   keep every implementation of an interface interchangeable.
4. **Ask before adding any technology or library**, and prefer the official, vendor-supported way. Check licence and
   maintenance first.
5. **Build clean.** `dotnet build` must be 0 warnings (`TreatWarningsAsErrors` is on for every project).
6. **Security is a feature.** Fail closed: nothing is published unscanned or unvalidated. New inputs get validation,
   ownership checks (404 for other users' records), rate limits where they can be abused, and audit records.
   Customer content is never served from the app domain.
7. **UI**: no inline styles or scripts, no external fonts or CDNs, no emoji icons, no gradients, no stock feature-card
   grids, no invented numbers or testimonials; text for every state; labels on every field; light and dark designed
   together. Check changes in Chrome (Claude in Chrome, the Linux instance), not just in tests.
8. **Commit after every change and open a pull request**, in the public repo `CSharpForge/kursvia` (MIT licence), once
   the build is warning-free and tests pass; do not wait to be asked. Pull the latest `main` before starting and work
   on a branch created from it. Never push straight to `main`, and merge only when the owner says so. Before each
   commit check the diff for secrets (real passwords, keys, tokens, connection strings, `.env`, user-secrets values).
   Never force-push or rewrite history. End commit messages with the `Co-Authored-By` trailer.
9. **Secrets** never go in the repo: `dotnet user-secrets` locally, `~/.config/kursvia/.env` for deployment.

## Commands

```bash
dotnet build                                        # must be 0 warnings, 0 errors
dotnet test --project tests/Kursvia.Core.Tests      # fast: unit + spec checks
dotnet test                                         # everything; Infrastructure and Content tests need Docker
```

Tests use xUnit v3 on Microsoft.Testing.Platform (opted in via `global.json`), NSubstitute and Testcontainers.

## Environment

- Production VM: Proxmox VM 105 `kursvia` (192.168.0.220), see `../Servers/CLAUDE.md`.
- ClamAV: the existing official `clamav/clamav` container on 192.168.0.200:3310. Its `StreamMaxLength` is 100 MB and
  `AlertExceedsMax` is off: larger streams are reported clean without being scanned, so the pipeline refuses files over
  that size itself (PIP-007).
- Database: SQL Server 2025 Express (Microsoft's container) on VM 106 `sqlserver` (192.168.0.110), own database and login.
- Email: through the owner's mailgate gateway with its `Mailgate.Client` package from GitHub Packages (owner's choice,
  2026-12-15; `accounts.md` ACC-008, `operations.md` OPS-009). Restore needs
  `export MAILGATE_PACKAGES_TOKEN="$(cat ~/.config/mailgate/packages_token)"`. The `kursvia` site in mailgate is not
  created yet (it needs the app domain for its From address).
- Product name Kursvia; domains (app + separate content domain) are not chosen yet.
