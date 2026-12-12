using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Quotas;

namespace Kursvia.Core.Tests.Fakes;

public sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}

/// <summary>Packages and versions in memory; mirrors what the EF Core store must do.</summary>
public sealed class InMemoryPackageStore : IPackageRepository, IUsageReader, IVersionWorklist
{
    public List<Package> Packages { get; } = [];

    public List<PackageVersion> Versions { get; } = [];

    public int Saves { get; private set; }

    public Task<Package?> FindPackageAsync(Guid ownerId, Guid packageId, CancellationToken cancellationToken) =>
        Task.FromResult(Packages.FirstOrDefault(p => p.Id == packageId && p.OwnerId == ownerId));

    public Task<PackageVersion?> FindVersionAsync(Guid ownerId, Guid versionId, CancellationToken cancellationToken) =>
        Task.FromResult(Versions.FirstOrDefault(v => v.Id == versionId && Packages.Any(p => p.Id == v.PackageId && p.OwnerId == ownerId)));

    public Task<Package> GetPackageAsync(Guid packageId, CancellationToken cancellationToken) =>
        Task.FromResult(Packages.Single(p => p.Id == packageId));

    public Task<PackageVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
        Task.FromResult(Versions.FirstOrDefault(v => v.Id == versionId));

    public Task<int> CountVersionsAsync(Guid packageId, CancellationToken cancellationToken) =>
        Task.FromResult(Versions.Count(v => v.PackageId == packageId));

    public void Add(Package package) => Packages.Add(package);

    public void Add(PackageVersion version) => Versions.Add(version);

    public void Remove(Package package) => Packages.Remove(package);

    public void Remove(PackageVersion version) => Versions.Remove(version);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }

    public Task<AccountUsage> GetUsageAsync(Guid ownerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var mine = Versions.Where(v => Packages.Any(p => p.Id == v.PackageId && p.OwnerId == ownerId)).ToList();
        var storage = mine.Sum(v => v.State switch
        {
            PackageState.Ready or PackageState.Disabled => v.ExtractedBytes,
            PackageState.Uploading or PackageState.Queued or PackageState.Processing => v.DeclaredBytes,
            _ => 0,
        });
        var today = mine.Count(v => v.CreatedAt.UtcDateTime.Date == now.UtcDateTime.Date);
        return Task.FromResult(new AccountUsage(storage, Packages.Count(p => p.OwnerId == ownerId), today));
    }

    public Task<PackageVersion?> ClaimNextAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var next = Versions.Where(v => v.State == PackageState.Queued && v.NextAttemptAt <= now).OrderBy(v => v.NextAttemptAt).FirstOrDefault();
        next?.StartProcessing();
        return Task.FromResult(next);
    }

    public Task<IReadOnlyList<PackageVersion>> FindInterruptedAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PackageVersion>>(Versions.Where(v => v.State == PackageState.Processing).ToList());

    public Task<IReadOnlyList<PackageVersion>> FindAbandonedUploadsAsync(DateTimeOffset startedBefore, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PackageVersion>>(Versions.Where(v => v.State == PackageState.Uploading && v.CreatedAt < startedBefore).ToList());

    public Task<IReadOnlyList<PackageVersion>> FindDueForRescanAsync(DateTimeOffset scannedBefore, int max, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PackageVersion>>(Versions.Where(v => v.State == PackageState.Ready && v.LastScannedAt < scannedBefore).Take(max).ToList());
}

/// <summary>Quarantine in memory: received parts per version.</summary>
public sealed class MemoryQuarantine : IQuarantine
{
    public Dictionary<Guid, MemoryStream> Uploads { get; } = [];

    public Dictionary<Guid, byte[]> Pending { get; } = [];

    public HashSet<Guid> Finished { get; } = [];

    public Task CreateAsync(Guid versionId, CancellationToken cancellationToken)
    {
        Uploads[versionId] = new MemoryStream();
        return Task.CompletedTask;
    }

    public async Task<long> ReceiveChunkAsync(Guid versionId, Stream data, long maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new MemoryStream();
        var one = new byte[8192];
        int read;
        while ((read = await data.ReadAsync(one, cancellationToken)) > 0 && buffer.Length <= maxBytes)
        {
            buffer.Write(one, 0, read);
        }

        Pending[versionId] = buffer.ToArray();
        return buffer.Length;
    }

    public Task AcceptChunkAsync(Guid versionId, CancellationToken cancellationToken)
    {
        Uploads[versionId].Write(Pending[versionId]);
        Pending.Remove(versionId);
        return Task.CompletedTask;
    }

    public Task DiscardChunkAsync(Guid versionId, CancellationToken cancellationToken)
    {
        Pending.Remove(versionId);
        return Task.CompletedTask;
    }

    public Task<byte[]> FinishAsync(Guid versionId, int headerBytes, CancellationToken cancellationToken)
    {
        Finished.Add(versionId);
        return Task.FromResult(Uploads[versionId].ToArray().Take(headerBytes).ToArray());
    }

    public string ArchivePath(Guid versionId) => $"/quarantine/{versionId:N}/upload.zip";

    public Task DeleteAsync(Guid versionId, CancellationToken cancellationToken)
    {
        Uploads.Remove(versionId);
        Pending.Remove(versionId);
        Finished.Remove(versionId);
        return Task.CompletedTask;
    }
}

public sealed class RecordingWorkArea : IWorkArea
{
    public List<Guid> Prepared { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public string Prepare(Guid versionId)
    {
        Prepared.Add(versionId);
        return $"/work/{versionId:N}";
    }

    public void Delete(Guid versionId) => Deleted.Add(versionId);
}

/// <summary>Published labels in memory, each with its files.</summary>
public sealed class MemoryContentStore : IContentStore
{
    public Dictionary<string, List<(string RelativePath, string FullPath)>> Live { get; } = [];

    public HashSet<string> Suspended { get; } = [];

    public List<(string Source, ContentLabel Label)> Published { get; } = [];

    public Task PublishAsync(string checkedDirectory, ContentLabel label, CancellationToken cancellationToken)
    {
        Published.Add((checkedDirectory, label));
        Live[label.Value] = [];
        return Task.CompletedTask;
    }

    public bool Exists(ContentLabel label) => Live.ContainsKey(label.Value);

    public IReadOnlyList<(string RelativePath, string FullPath)> ListFiles(ContentLabel label) =>
        Live.TryGetValue(label.Value, out var files) ? files : [];

    public Task SuspendAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        Live.Remove(label.Value);
        Suspended.Add(label.Value);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        Live.Remove(label.Value);
        return Task.CompletedTask;
    }
}

/// <summary>Embeds and attempts in memory, owner-scoped through the package store; removing an embed drops its attempts.</summary>
public sealed class InMemoryEmbedStore(InMemoryPackageStore packages) : IEmbedRepository, IAttemptRepository, ILabelDirectory
{
    public List<Kursvia.Core.Embeds.Embed> Embeds { get; } = [];

    public List<Kursvia.Core.Embeds.Attempt> Attempts { get; } = [];

    public Task<Kursvia.Core.Embeds.Embed?> FindAsync(Guid embedId, CancellationToken cancellationToken) =>
        Task.FromResult(Embeds.FirstOrDefault(e => e.Id == embedId));

    public Task<Kursvia.Core.Embeds.Embed?> FindOwnedAsync(Guid ownerId, Guid embedId, CancellationToken cancellationToken) =>
        Task.FromResult(Embeds.FirstOrDefault(e => e.Id == embedId && packages.Packages.Any(p => p.Id == e.PackageId && p.OwnerId == ownerId)));

    public Task<IReadOnlyList<Kursvia.Core.Embeds.Embed>> ListForPackageAsync(Guid packageId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Kursvia.Core.Embeds.Embed>>(Embeds.Where(e => e.PackageId == packageId).ToList());

    public void Add(Kursvia.Core.Embeds.Embed embed) => Embeds.Add(embed);

    public void Remove(Kursvia.Core.Embeds.Embed embed)
    {
        Embeds.Remove(embed);
        Attempts.RemoveAll(a => a.EmbedId == embed.Id);
    }

    public Task<Kursvia.Core.Embeds.Attempt?> FindAsync(Guid embedId, Guid versionId, string learnerKey, CancellationToken cancellationToken) =>
        Task.FromResult(Attempts.FirstOrDefault(a => a.EmbedId == embedId && a.VersionId == versionId && a.LearnerKey == learnerKey));

    public void Add(Kursvia.Core.Embeds.Attempt attempt) => Attempts.Add(attempt);

    public Task<IReadOnlyList<Kursvia.Core.Embeds.Attempt>> ListForEmbedAsync(Guid embedId, int? max, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Kursvia.Core.Embeds.Attempt>>(Attempts.Where(a => a.EmbedId == embedId).OrderByDescending(a => a.UpdatedAt).Take(max ?? int.MaxValue).ToList());

    public Task<PackageState?> FindStateAsync(ContentLabel label, CancellationToken cancellationToken) =>
        Task.FromResult(packages.Versions.FirstOrDefault(v => v.Label == label)?.State);

    public Task<PackageVersion?> FindVersionAsync(ContentLabel label, CancellationToken cancellationToken) =>
        Task.FromResult(packages.Versions.FirstOrDefault(v => v.Label == label));
}

/// <summary>Dispatches in memory, owner-scoped through the package store.</summary>
public sealed class InMemoryDispatchStore(InMemoryPackageStore packages) : IDispatchRepository
{
    public List<Kursvia.Core.Dispatches.Dispatch> Dispatches { get; } = [];

    public Task<Kursvia.Core.Dispatches.Dispatch?> FindAsync(Guid dispatchId, CancellationToken cancellationToken) =>
        Task.FromResult(Dispatches.FirstOrDefault(d => d.Id == dispatchId));

    public Task<Kursvia.Core.Dispatches.Dispatch?> FindOwnedAsync(Guid ownerId, Guid dispatchId, CancellationToken cancellationToken) =>
        Task.FromResult(Dispatches.FirstOrDefault(d => d.Id == dispatchId && packages.Packages.Any(p => p.Id == d.PackageId && p.OwnerId == ownerId)));

    public Task<IReadOnlyList<Kursvia.Core.Dispatches.Dispatch>> ListForPackageAsync(Guid packageId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Kursvia.Core.Dispatches.Dispatch>>(Dispatches.Where(d => d.PackageId == packageId).ToList());

    public void Add(Kursvia.Core.Dispatches.Dispatch dispatch) => Dispatches.Add(dispatch);

    public void Remove(Kursvia.Core.Dispatches.Dispatch dispatch) => Dispatches.Remove(dispatch);
}

public sealed class FakeDispatchAssets : IDispatchAssets
{
    public byte[] StubScript { get; } = "/* stub */"u8.ToArray();

    public byte[] CrossFrameLms { get; } = "/* cross-frame-lms */"u8.ToArray();
}
