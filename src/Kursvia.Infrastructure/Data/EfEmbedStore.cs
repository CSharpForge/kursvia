using Kursvia.Core.Abstractions;
using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;
using Microsoft.EntityFrameworkCore;

namespace Kursvia.Infrastructure.Data;

/// <summary>Embeds and attempts in SQL Server; also says which sites may frame a label (CNT-006).</summary>
public sealed class EfEmbedStore(KursviaDbContext db) : IEmbedRepository, IAttemptRepository, IEmbeddersReader
{
    public Task<Embed?> FindAsync(Guid embedId, CancellationToken cancellationToken) =>
        db.Embeds.SingleOrDefaultAsync(e => e.Id == embedId, cancellationToken);

    public Task<Embed?> FindOwnedAsync(Guid ownerId, Guid embedId, CancellationToken cancellationToken) =>
        db.Embeds.Where(e => e.Id == embedId && db.Packages.Any(p => p.Id == e.PackageId && p.OwnerId == ownerId))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Embed>> ListForPackageAsync(Guid packageId, CancellationToken cancellationToken) =>
        await db.Embeds.Where(e => e.PackageId == packageId).OrderBy(e => e.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Embed embed) => db.Embeds.Add(embed);

    /// <summary>Attempts go with it by cascade (EMB-006).</summary>
    public void Remove(Embed embed) => db.Embeds.Remove(embed);

    public Task<Attempt?> FindAsync(Guid embedId, Guid versionId, string learnerKey, CancellationToken cancellationToken) =>
        db.Attempts.SingleOrDefaultAsync(a => a.EmbedId == embedId && a.VersionId == versionId && a.LearnerKey == learnerKey, cancellationToken);

    public void Add(Attempt attempt) => db.Attempts.Add(attempt);

    public async Task<IReadOnlyList<Attempt>> ListForEmbedAsync(Guid embedId, int? max, CancellationToken cancellationToken)
    {
        var query = db.Attempts.Where(a => a.EmbedId == embedId).OrderByDescending(a => a.UpdatedAt).AsQueryable();
        if (max is { } m)
        {
            query = query.Take(m);
        }

        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> AllowedOriginsAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        var sites = await db.Embeds
            .Where(e => db.PackageVersions.Any(v => v.Label == label && v.PackageId == e.PackageId))
            .Select(e => e.AllowedSites)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return sites.SelectMany(s => s.Origins).Distinct(StringComparer.Ordinal).ToList();
    }
}
