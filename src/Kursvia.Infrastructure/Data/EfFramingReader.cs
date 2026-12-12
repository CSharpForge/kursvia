using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Microsoft.EntityFrameworkCore;

namespace Kursvia.Infrastructure.Data;

/// <summary>
/// Which sites may frame a label (CNT-006): every allowed site of the package's embeds, and for switched-on dispatches
/// their allowed LMS origins, or any site ("*") when one of them has no list (DSP-009).
/// </summary>
public sealed class EfFramingReader(KursviaDbContext db) : IEmbeddersReader
{
    public async Task<IReadOnlyList<string>> AllowedOriginsAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        var packageId = await db.PackageVersions.Where(v => v.Label == label).Select(v => (Guid?)v.PackageId)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (packageId is null)
        {
            return [];
        }

        var embedSites = await db.Embeds.Where(e => e.PackageId == packageId).Select(e => e.AllowedSites)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var dispatchSites = await db.Dispatches.Where(d => d.PackageId == packageId && d.Enabled).Select(d => d.AllowedOrigins)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        if (dispatchSites.Any(s => s is null))
        {
            return ["*"];
        }

        return embedSites.Concat(dispatchSites).SelectMany(s => s!.Origins).Distinct(StringComparer.Ordinal).ToList();
    }
}
