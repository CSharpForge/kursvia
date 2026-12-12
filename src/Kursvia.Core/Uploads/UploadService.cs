using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Quotas;

namespace Kursvia.Core.Uploads;

public sealed record StartUploadRequest(string? Title, string? FileName, long Size, Guid? PackageId);

public enum UploadOutcomeKind
{
    Ok,
    Accepted,
    Invalid,
    NotFound,
    Conflict,
    LimitReached,
}

public sealed record UploadStatus(
    Guid UploadId, Guid PackageId, PackageState State, int ChunkSize, int ChunkCount, int ChunksReceived, string? Reason, string? FailedStep)
{
    public static UploadStatus Of(PackageVersion v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new(v.Id, v.PackageId, v.State, v.ChunkSize, v.ChunkCount, v.ChunksReceived, v.StatusReason, v.FailedStep);
    }
}

/// <summary>What happened to an upload request; the web layer maps <see cref="Kind"/> to a status code (UPL-010).</summary>
public sealed record UploadOutcome(UploadOutcomeKind Kind, UploadStatus? Status = null, string? Message = null, int? ExpectedIndex = null)
{
    public static UploadOutcome NotFound { get; } = new(UploadOutcomeKind.NotFound, Message: "There is no such upload.");
}

public sealed record UploadOptions
{
    public const int MaxChunkSize = 8 * 1024 * 1024;

    public UploadOptions(int chunkSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chunkSize, MaxChunkSize);
        ChunkSize = chunkSize;
    }

    public static UploadOptions Default { get; } = new(MaxChunkSize);

    public int ChunkSize { get; }
}

/// <summary>
/// Receives uploads in exact, ordered chunks into quarantine and queues complete zips for checking (uploads.md).
/// Every lookup is scoped to the owner, so another account's upload is simply not found (UPL-001, UPL-012).
/// </summary>
public sealed class UploadService(
    IPackageRepository repository,
    IUsageReader usage,
    IQuotaPolicy quota,
    IQuarantine quarantine,
    IClock clock,
    UploadOptions options)
{
    public async Task<UploadOutcome> StartAsync(Guid ownerId, StartUploadRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Size <= 0)
        {
            return Invalid("The file size must be given and greater than zero.");
        }

        Package? package = null;
        if (request.PackageId is { } packageId)
        {
            package = await repository.FindPackageAsync(ownerId, packageId, cancellationToken).ConfigureAwait(false);
            if (package is null)
            {
                return UploadOutcome.NotFound;
            }
        }

        var now = clock.UtcNow;
        if (package is null)
        {
            try
            {
                package = Package.Create(Guid.NewGuid(), ownerId, request.Title!, now);
            }
            catch (ArgumentException ex)
            {
                return Invalid(ex.Message);
            }
        }

        var decision = quota.CheckUpload(
            await usage.GetUsageAsync(ownerId, now, cancellationToken).ConfigureAwait(false),
            request.Size,
            newPackage: request.PackageId is null);
        if (!decision.IsAllowed)
        {
            return new UploadOutcome(UploadOutcomeKind.LimitReached, Message: decision.Message);
        }

        if (request.PackageId is null)
        {
            repository.Add(package);
        }

        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, request.FileName ?? string.Empty, request.Size, options.ChunkSize, now);
        repository.Add(version);
        await quarantine.CreateAsync(version.Id, cancellationToken).ConfigureAwait(false);
        await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Ok(version);
    }

    public async Task<UploadOutcome> AppendChunkAsync(Guid ownerId, Guid uploadId, int index, Stream data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        var version = await repository.FindVersionAsync(ownerId, uploadId, cancellationToken).ConfigureAwait(false);
        if (version is null)
        {
            return UploadOutcome.NotFound;
        }

        if (version.State != PackageState.Uploading || version.IsUploadComplete)
        {
            return new UploadOutcome(UploadOutcomeKind.Conflict, UploadStatus.Of(version), "Every part of this upload has already arrived.");
        }

        if (index != version.ChunksReceived)
        {
            return new UploadOutcome(UploadOutcomeKind.Conflict, UploadStatus.Of(version),
                $"Part {index} arrived out of order; part {version.ChunksReceived} was expected.", version.ChunksReceived);
        }

        var expected = version.ExpectedChunkLength(index);
        var received = await quarantine.ReceiveChunkAsync(uploadId, data, expected, cancellationToken).ConfigureAwait(false);
        try
        {
            version.RecordChunk(index, received);
        }
        catch (ChunkRejectedException ex)
        {
            await quarantine.DiscardChunkAsync(uploadId, cancellationToken).ConfigureAwait(false);
            return new UploadOutcome(UploadOutcomeKind.Invalid, UploadStatus.Of(version), ex.Message, ex.ExpectedIndex);
        }

        await quarantine.AcceptChunkAsync(uploadId, cancellationToken).ConfigureAwait(false);
        await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Ok(version);
    }

    public async Task<UploadOutcome> CompleteAsync(Guid ownerId, Guid uploadId, CancellationToken cancellationToken)
    {
        var version = await repository.FindVersionAsync(ownerId, uploadId, cancellationToken).ConfigureAwait(false);
        if (version is null)
        {
            return UploadOutcome.NotFound;
        }

        if (version.State != PackageState.Uploading)
        {
            return new UploadOutcome(UploadOutcomeKind.Conflict, UploadStatus.Of(version), "This upload is already complete.");
        }

        if (!version.IsUploadComplete)
        {
            return new UploadOutcome(UploadOutcomeKind.Conflict, UploadStatus.Of(version),
                $"Parts are missing; part {version.ChunksReceived} is next.", version.ChunksReceived);
        }

        var header = await quarantine.FinishAsync(uploadId, ZipSignature.Length, cancellationToken).ConfigureAwait(false);
        if (!ZipSignature.Matches(header))
        {
            await DiscardAsync(version, cancellationToken).ConfigureAwait(false);
            return Invalid("The file is not a zip. Export your course as a SCORM package (a .zip file) and upload that.");
        }

        version.MarkQueued(clock.UtcNow);
        await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new UploadOutcome(UploadOutcomeKind.Accepted, UploadStatus.Of(version));
    }

    public async Task<UploadOutcome> GetAsync(Guid ownerId, Guid uploadId, CancellationToken cancellationToken)
    {
        var version = await repository.FindVersionAsync(ownerId, uploadId, cancellationToken).ConfigureAwait(false);
        return version is null ? UploadOutcome.NotFound : Ok(version);
    }

    /// <summary>Deletes an upload's files and record, and its package when nothing else is in it (UPL-005, UPL-007).</summary>
    internal static async Task DiscardUploadAsync(IPackageRepository repository, IQuarantine quarantine, PackageVersion version, CancellationToken cancellationToken)
    {
        await quarantine.DeleteAsync(version.Id, cancellationToken).ConfigureAwait(false);

        // Count before removing: a store may or may not reflect the removal before saving.
        var versionsInPackage = await repository.CountVersionsAsync(version.PackageId, cancellationToken).ConfigureAwait(false);
        repository.Remove(version);
        if (versionsInPackage <= 1)
        {
            repository.Remove(await repository.GetPackageAsync(version.PackageId, cancellationToken).ConfigureAwait(false));
        }

        await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task DiscardAsync(PackageVersion version, CancellationToken cancellationToken) =>
        DiscardUploadAsync(repository, quarantine, version, cancellationToken);

    private static UploadOutcome Ok(PackageVersion version) => new(UploadOutcomeKind.Ok, UploadStatus.Of(version));

    private static UploadOutcome Invalid(string message) => new(UploadOutcomeKind.Invalid, Message: message);
}
