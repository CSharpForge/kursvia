using Kursvia.Core.Packages;

namespace Kursvia.Core.Abstractions;

/// <summary>Looks up the state of the version a content label belongs to (CNT-005).</summary>
public interface ILabelDirectory
{
    Task<PackageState?> FindStateAsync(ContentLabel label, CancellationToken cancellationToken);

    Task<PackageVersion?> FindVersionAsync(ContentLabel label, CancellationToken cancellationToken);
}

/// <summary>Which sites may frame a label besides the app itself: embed allowed sites, or "*" for open dispatches (CNT-006).</summary>
public interface IEmbeddersReader
{
    Task<IReadOnlyList<string>> AllowedOriginsAsync(ContentLabel label, CancellationToken cancellationToken);
}
