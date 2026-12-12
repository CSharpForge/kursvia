using Kursvia.Core.Abstractions;
using Kursvia.Core.Dispatches;
using Microsoft.EntityFrameworkCore;

namespace Kursvia.Infrastructure.Data;

/// <summary>Dispatches in SQL Server.</summary>
public sealed class EfDispatchStore(KursviaDbContext db) : IDispatchRepository
{
    public Task<Dispatch?> FindAsync(Guid dispatchId, CancellationToken cancellationToken) =>
        db.Dispatches.SingleOrDefaultAsync(d => d.Id == dispatchId, cancellationToken);

    public Task<Dispatch?> FindOwnedAsync(Guid ownerId, Guid dispatchId, CancellationToken cancellationToken) =>
        db.Dispatches.Where(d => d.Id == dispatchId && db.Packages.Any(p => p.Id == d.PackageId && p.OwnerId == ownerId))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Dispatch>> ListForPackageAsync(Guid packageId, CancellationToken cancellationToken) =>
        await db.Dispatches.Where(d => d.PackageId == packageId).OrderBy(d => d.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Dispatch dispatch) => db.Dispatches.Add(dispatch);

    public void Remove(Dispatch dispatch) => db.Dispatches.Remove(dispatch);
}
