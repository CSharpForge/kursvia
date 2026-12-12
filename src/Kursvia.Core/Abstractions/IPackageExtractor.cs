using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Abstractions;

/// <summary>How an extraction ended: every file written, or the package refused with a reason for the owner.</summary>
public abstract record ExtractionResult
{
    public sealed record Extracted(IReadOnlyList<PackageFile> Files) : ExtractionResult;

    public sealed record Refused(string Reason) : ExtractionResult;
}

/// <summary>Unpacks an uploaded zip into a new directory, refusing anything that could escape it or exhaust the disk.</summary>
public interface IPackageExtractor
{
    Task<ExtractionResult> ExtractAsync(string archivePath, string destination, PipelineLimits limits, CancellationToken cancellationToken);
}
