using Kursvia.Core.Packages;

namespace Kursvia.Core.Pipeline;

/// <summary>One launchable item of a package: its title and launch path inside the package.</summary>
public sealed record Sco(string Identifier, string Title, string LaunchHref);

/// <summary>What the manifest step learned about a package (PIP-011, PIP-012).</summary>
public sealed record PackageManifest(ScormVersion Version, string Title, IReadOnlyList<Sco> Scos);
