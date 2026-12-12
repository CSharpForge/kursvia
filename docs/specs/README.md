# Kursvia specs

One spec per feature. A spec is the contract for that feature: what it must do, how that is verified, and what it
deliberately does not do. Kursvia is built **spec first**: spec, then failing tests, then code.

## The rules

1. **No feature without a spec.** A new controller, setting, audit action or user-visible behaviour needs a
   requirement (or a new spec from [SPEC-TEMPLATE.md](SPEC-TEMPLATE.md)) *before* the code.
2. **Spec, then test, then code.** Write or change the requirement, write the failing test that cites its ID, make
   it pass with the smallest change, refactor with the suite green.
3. **Every requirement names its tests** (`— tests: ClassA, ClassB`, `manual`, or `pending` while the spec is a
   Draft). IDs are stable; never reuse one. A spec may only move to `Implemented` when no requirement says `pending`.
4. **Update the change log** of every spec you touch, with the date and the requirement IDs affected.
5. **Commit specs with the code and tests** they describe, in one commit.
6. **Security-relevant or user-visible specs are reviewed by the owner** before their code is written.

`tests/Kursvia.Core.Tests/Specs` enforces the mechanical part: required sections, prefixes, unique IDs, every cited
test class exists, `pending` only in Drafts, every controller named in a spec. If one of those tests fails, the spec
or the code is out of date: fix that, never the check.

## Index

| Spec | Prefix | Covers |
|---|---|---|
| [accounts.md](accounts.md) | ACC | Sign-up, email confirmation, sign-in, two-factor, password reset, account deletion |
| [uploads.md](uploads.md) | UPL | Chunked upload, quarantine, package records and states |
| [package-pipeline.md](package-pipeline.md) | PIP | Virus scanning, safe extraction, file policy, manifest, publishing, rescans |
| [content-serving.md](content-serving.md) | CNT | Content domain, labels, nginx rules, content-auth, headers |
| [player.md](player.md) | PLY | Launch page, scorm-again runtime, SCORM 1.2 and 2004 behaviour |
| [dispatch.md](dispatch.md) | DSP | Dispatch zip, stub, launch tokens, dispatch limits |
| [iframe-embed.md](iframe-embed.md) | EMB | Embed snippet, allowed sites, tracking stored by Kursvia |
| [quotas.md](quotas.md) | QTA | Free plan limits and how they are enforced |
| [abuse.md](abuse.md) | ABU | Abuse reports, takedown, terms |
| [audit-log.md](audit-log.md) | AUD | What is recorded, pseudonymisation, retention |
| [dashboard.md](dashboard.md) | DSH | Signed-in overview, packages, usage |
| [landing-page.md](landing-page.md) | LND | Public pages: landing, how it works, security, docs |
| [ui-design.md](ui-design.md) | UI | Design rules, accessibility, copy |
| [web-security.md](web-security.md) | SEC | Headers, cookies, CSRF, rate limiting on the app domain |
| [operations.md](operations.md) | OPS | VM, containers, firewall, configuration, backups, deployment |
