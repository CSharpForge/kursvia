using Kursvia.Core.Packages;
using Kursvia.Core.Quotas;

namespace Kursvia.Core.Abstractions;

/// <summary>Packages and versions. Owner-scoped lookups are the only way the web side finds them (UPL-012, DSH-005).</summary>
public interface IPackageRepository
{
    Task<Package?> FindPackageAsync(Guid ownerId, Guid packageId, CancellationToken cancellationToken);

    /// <summary>A version, only if its package belongs to <paramref name="ownerId"/>.</summary>
    Task<PackageVersion?> FindVersionAsync(Guid ownerId, Guid versionId, CancellationToken cancellationToken);

    Task<Package> GetPackageAsync(Guid packageId, CancellationToken cancellationToken);

    /// <summary>Any version by id; for launches, never for the customer's API (which uses <see cref="FindVersionAsync"/>).</summary>
    Task<PackageVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken);

    Task<int> CountVersionsAsync(Guid packageId, CancellationToken cancellationToken);

    void Add(Package package);

    void Add(PackageVersion version);

    void Remove(Package package);

    void Remove(PackageVersion version);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>What the quota policy needs to know about an account (QTA-002).</summary>
public interface IUsageReader
{
    Task<AccountUsage> GetUsageAsync(Guid ownerId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>The worker's view of the versions table (PIP-018, UPL-007, PIP-015).</summary>
public interface IVersionWorklist
{
    /// <summary>Moves the oldest due queued version to Processing and returns it; never the same version to two callers.</summary>
    Task<PackageVersion?> ClaimNextAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<PackageVersion>> FindInterruptedAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<PackageVersion>> FindAbandonedUploadsAsync(DateTimeOffset startedBefore, CancellationToken cancellationToken);

    Task<IReadOnlyList<PackageVersion>> FindDueForRescanAsync(DateTimeOffset scannedBefore, int max, CancellationToken cancellationToken);
}
