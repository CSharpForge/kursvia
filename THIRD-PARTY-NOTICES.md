# Third-party notices

Kursvia's own code is under the [MIT licence](LICENSE). It includes or uses the following.

## Included in this repository

| Component | Version | Licence | Where |
|---|---|---|---|
| [scorm-again](https://github.com/jcputney/scorm-again) by Jonathan Putney | 3.7.0 | MIT | `deploy/content/player/vendor/scorm-again/` (unchanged copy of the npm release; its `LICENSE` and the checksums in `VERSION` are kept alongside) |

## Used at build or run time, not included

| Component | Licence | How it is used |
|---|---|---|
| .NET 10, ASP.NET Core, Entity Framework Core | MIT | Framework and NuGet packages |
| xUnit.net v3, NSubstitute | Apache-2.0, BSD-3-Clause | Tests |
| Testcontainers for .NET | MIT | Tests |
| nginx (`nginxinc/nginx-unprivileged` image) | BSD-2-Clause | Container that serves course content |
| ClamAV (`clamav/clamav` image) | GPL-2.0 | Separate virus-scanning service reached over its network protocol |
| Microsoft SQL Server | Proprietary (Microsoft) | Database; you need your own licence or a free edition |

Schibsted Grotesk and JetBrains Mono (SIL Open Font Licence 1.1) are the chosen typefaces; they will be added with
their licence files when the web interface is built.
