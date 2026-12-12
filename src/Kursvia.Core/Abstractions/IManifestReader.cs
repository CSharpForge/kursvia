using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Abstractions;

public abstract record ManifestReadResult
{
    public sealed record Read(PackageManifest Manifest) : ManifestReadResult;

    public sealed record Refused(string Reason) : ManifestReadResult;
}

/// <summary>Reads and checks an unpacked package's imsmanifest.xml (PIP-010..012).</summary>
public interface IManifestReader
{
    ManifestReadResult Read(string packageRoot, IReadOnlySet<string> files);
}
