using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Quotas;
using Microsoft.EntityFrameworkCore;

namespace Kursvia.Infrastructure.Data;

/// <summary>Packages and versions in SQL Server. One instance per unit of work (a request, or one worker iteration).</summary>
public sealed class EfPackageStore(KursviaDbContext db) : IPackageRepository, IUsageReader, IVersionWorklist, ILabelDirectory, IEmbeddersReader
{
    private const int ClaimRetries = 10;

    private static readonly PackageState[] InProgress = [PackageState.Uploading, PackageState.Queued, PackageState.Processing];
    private static readonly PackageState[] Stored = [PackageState.Ready, PackageState.Disabled];

    public Task<Package?> FindPackageAsync(Guid ownerId, Guid packageId, CancellationToken cancellationToken) =>
        db.Packages.SingleOrDefaultAsync(p => p.Id == packageId && p.OwnerId == ownerId, cancellationToken);

    public Task<PackageVersion?> FindVersionAsync(Guid ownerId, Guid versionId, CancellationToken cancellationToken) =>
        db.PackageVersions
            .Where(v => v.Id == versionId && db.Packages.Any(p => p.Id == v.PackageId && p.OwnerId == ownerId))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<Package> GetPackageAsync(Guid packageId, CancellationToken cancellationToken) =>
        db.Packages.SingleAsync(p => p.Id == packageId, cancellationToken);

    public Task<PackageVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
        db.PackageVersions.SingleOrDefaultAsync(v => v.Id == versionId, cancellationToken);

    public Task<int> CountVersionsAsync(Guid packageId, CancellationToken cancellationToken) =>
        db.PackageVersions.CountAsync(v => v.PackageId == packageId, cancellationToken);

    public void Add(Package package) => db.Packages.Add(package);

    public void Add(PackageVersion version) => db.PackageVersions.Add(version);

    public void Remove(Package package) => db.Packages.Remove(package);

    public void Remove(PackageVersion version) => db.PackageVersions.Remove(version);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task<AccountUsage> GetUsageAsync(Guid ownerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var mine = db.PackageVersions.Where(v => db.Packages.Any(p => p.Id == v.PackageId && p.OwnerId == ownerId));
        var stored = await mine.Where(v => Stored.Contains(v.State)).SumAsync(v => (long?)v.ExtractedBytes, cancellationToken).ConfigureAwait(false) ?? 0;
        var reserved = await mine.Where(v => InProgress.Contains(v.State)).SumAsync(v => (long?)v.DeclaredBytes, cancellationToken).ConfigureAwait(false) ?? 0;
        var startOfDay = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var today = await mine.CountAsync(v => v.CreatedAt >= startOfDay, cancellationToken).ConfigureAwait(false);
        var packages = await db.Packages.CountAsync(p => p.OwnerId == ownerId, cancellationToken).ConfigureAwait(false);
        return new AccountUsage(stored + reserved, packages, today);
    }

    public async Task<PackageVersion?> ClaimNextAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var skipped = new HashSet<Guid>();
        for (var attempt = 0; attempt < ClaimRetries; attempt++)
        {
            var candidate = await db.PackageVersions
                .Where(v => v.State == PackageState.Queued && v.NextAttemptAt <= now && !skipped.Contains(v.Id))
                .OrderBy(v => v.NextAttemptAt)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (candidate is null)
            {
                return null;
            }

            candidate.StartProcessing();
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return candidate;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another worker claimed it first: forget our copy and look again.
                db.Entry(candidate).State = EntityState.Detached;
                skipped.Add(candidate.Id);
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<PackageVersion>> FindInterruptedAsync(CancellationToken cancellationToken) =>
        await db.PackageVersions.Where(v => v.State == PackageState.Processing).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PackageVersion>> FindAbandonedUploadsAsync(DateTimeOffset startedBefore, CancellationToken cancellationToken) =>
        await db.PackageVersions
            .Where(v => v.State == PackageState.Uploading && v.CreatedAt < startedBefore)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PackageVersion>> FindDueForRescanAsync(DateTimeOffset scannedBefore, int max, CancellationToken cancellationToken) =>
        await db.PackageVersions
            .Where(v => v.State == PackageState.Ready && v.LastScannedAt < scannedBefore)
            .OrderBy(v => v.LastScannedAt)
            .Take(max)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<PackageState?> FindStateAsync(ContentLabel label, CancellationToken cancellationToken) =>
        await db.PackageVersions.Where(v => v.Label == label).Select(v => (PackageState?)v.State)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public Task<PackageVersion?> FindVersionAsync(ContentLabel label, CancellationToken cancellationToken) =>
        db.PackageVersions.SingleOrDefaultAsync(v => v.Label == label, cancellationToken);

    /// <summary>Embeds and dispatches are not built yet (iframe-embed.md, dispatch.md): only the app may frame content.</summary>
    public Task<IReadOnlyList<string>> AllowedOriginsAsync(ContentLabel label, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}
