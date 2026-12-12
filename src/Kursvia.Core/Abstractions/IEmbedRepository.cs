using Kursvia.Core.Embeds;

namespace Kursvia.Core.Abstractions;

/// <summary>Embeds. Owner-scoped lookups for the customer's API; unscoped ones only for public launches and tracking.</summary>
public interface IEmbedRepository
{
    Task<Embed?> FindAsync(Guid embedId, CancellationToken cancellationToken);

    Task<Embed?> FindOwnedAsync(Guid ownerId, Guid embedId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Embed>> ListForPackageAsync(Guid packageId, CancellationToken cancellationToken);

    void Add(Embed embed);

    /// <summary>Removes the embed and its attempts (EMB-006).</summary>
    void Remove(Embed embed);
}

/// <summary>Learners' attempts in embeds (EMB-008).</summary>
public interface IAttemptRepository
{
    Task<Attempt?> FindAsync(Guid embedId, Guid versionId, string learnerKey, CancellationToken cancellationToken);

    void Add(Attempt attempt);

    /// <summary>Newest first; all of them when <paramref name="max"/> is null.</summary>
    Task<IReadOnlyList<Attempt>> ListForEmbedAsync(Guid embedId, int? max, CancellationToken cancellationToken);
}
