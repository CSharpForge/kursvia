using Kursvia.Core.Packages;

namespace Kursvia.Core.Abstractions;

/// <summary>Where published package versions live, one directory per content label.</summary>
public interface IContentStore
{
    /// <summary>Moves a checked directory into place under the label in one step, so a label is complete or absent (PIP-013).</summary>
    Task PublishAsync(string checkedDirectory, ContentLabel label, CancellationToken cancellationToken);

    bool Exists(ContentLabel label);

    /// <summary>Every published file of a label: its path inside the package and on disk (for rescans, PIP-015).</summary>
    IReadOnlyList<(string RelativePath, string FullPath)> ListFiles(ContentLabel label);

    /// <summary>Takes a label out of service at once but keeps its files for review (PIP-020, ABU-002).</summary>
    Task SuspendAsync(ContentLabel label, CancellationToken cancellationToken);

    /// <summary>Takes a label out of service at once, then deletes its files.</summary>
    Task RemoveAsync(ContentLabel label, CancellationToken cancellationToken);
}
