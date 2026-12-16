# Spec: Operations

Status: Draft
ID prefix: OPS
Owner area: `docker-compose.yml`, `deploy/`, `Dockerfile.*`

## Purpose

Run Kursvia on its own VM, isolated from the owner's other services, so that a compromise of hosted content or of the
app cannot reach the rest of the LAN.

## Requirements

- **OPS-001** Kursvia MUST run on its own Proxmox VM (105, `kursvia`, 192.168.0.220) with three containers: `web`, `worker`, `content`. — tests: manual
- **OPS-002** Every container MUST run with a read-only root file system, `cap_drop: [ALL]`, `no-new-privileges`, a health check, and as a non-root user; no container MUST mount the Docker socket. — tests: pending
- **OPS-003** The VM firewall MUST accept the app and content ports only from NPM (192.168.0.200), and allow outbound LAN traffic only to SQL Server (192.168.0.110:1433) and ClamAV (192.168.0.200:3310); the rules MUST live in `deploy/` (`firewall.sh`, `kursvia-firewall.service`) and load at boot. Docker networks MUST come only from 172.30.0.0/16 (`deploy/docker-daemon.json`) so the rules can name them. — tests: FirewallScriptTests, manual
- **OPS-004** Packages, quarantine and extraction MUST live on the VM's separate data disk, mounted at `/srv`. — tests: manual
- **OPS-005** The app MUST use its own SQL Server database and a dedicated SQL login with rights on that database only. — tests: manual
- **OPS-006** Secrets MUST come from a `.env` file kept outside the repository (`~/.config/kursvia/.env` on the work machine, pushed by a script that backs up the previous file); none MUST be committed. — tests: manual
- **OPS-007** The web app MUST refuse to start when a required setting is missing, naming the setting. — tests: StartupSettingsTests
- **OPS-008** The VM MUST be in the nightly Proxmox backup; the Data Protection key volume MUST be backed up with it. — tests: manual
- **OPS-009** `Mailgate.*` packages MUST be restored only from the mailgate GitHub Packages feed (package source mapping in `nuget.config`, everything else from nuget.org), with its token read from the `MAILGATE_PACKAGES_TOKEN` environment variable and never written into the repository. — tests: PackageSourceTests
- **OPS-010** Docker builds MUST receive the packages token only as the build secret `mailgate_packages_token` (compose: the file named by `MAILGATE_PACKAGES_TOKEN_FILE`), never as a build argument, a file in the build context or an image layer. — tests: pending

## Behaviour and edge cases

Deploy: `git archive HEAD | ssh ... tar -x`, then `docker compose up -d --build`, as for Fortlens. Migrations apply on
startup in the web container only.

## Security and privacy notes

The worker needs no Docker access (unlike Fortlens), so the VM has no privileged container at all.

## Configuration

See `.env.example` (created with the first deployable build).

## Verification

Firewall checks from another LAN host and from inside containers; `docker inspect` checks for OPS-002 in a test that
reads `docker-compose.yml`.

## Known limitations

Single VM, no high availability; the database is on VM 106 (SQL Server 2025 Express in Microsoft's Linux container, same address 192.168.0.110).

Building needs a GitHub token with `read:packages` that can read the CSharpForge packages, because `Mailgate.Client`
is published only to GitHub Packages (the owner's choice, 2026-12-15). Without one, `dotnet restore` of
`Kursvia.Infrastructure` fails, so people outside the owner's account cannot build the public repository.

## Change log

- 2026-12-12: First draft (OPS-001..008).
- 2026-12-12: VM address changed to 192.168.0.220 at the owner's request (OPS-001); firewall script, unit and Docker address pool written and tested (OPS-003).
- 2026-12-15: OPS-009 and OPS-010 added: the mailgate client package comes from GitHub Packages with a read-only token.
- 2026-12-15: The database moved to VM 106 (SQL Server 2025 Express on Linux, same address); known limitations updated.
- 2026-12-12: Startup refuses to run without its required settings, naming the missing one (OPS-007).
