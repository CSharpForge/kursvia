using Kursvia.Core.Dispatches;

namespace Kursvia.Core.Abstractions;

/// <summary>Dispatches. Owner-scoped lookups for the customer's API; the unscoped one only for public launches.</summary>
public interface IDispatchRepository
{
    Task<Dispatch?> FindAsync(Guid dispatchId, CancellationToken cancellationToken);

    Task<Dispatch?> FindOwnedAsync(Guid ownerId, Guid dispatchId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Dispatch>> ListForPackageAsync(Guid packageId, CancellationToken cancellationToken);

    void Add(Dispatch dispatch);

    void Remove(Dispatch dispatch);
}

/// <summary>The files every dispatch zip carries besides its manifest and page (DSP-002).</summary>
public interface IDispatchAssets
{
    /// <summary>The stub script.</summary>
    byte[] StubScript { get; }

    /// <summary>scorm-again's cross-frame-lms.min.js, unchanged.</summary>
    byte[] CrossFrameLms { get; }
}
