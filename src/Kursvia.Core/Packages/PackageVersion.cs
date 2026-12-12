namespace Kursvia.Core.Packages;

public enum PackageState
{
    Uploading,
    Queued,
    Processing,
    Ready,
    Rejected,
    Disabled,
}

public enum ScormVersion
{
    Scorm12,
    Scorm2004Edition2,
    Scorm2004Edition3,
    Scorm2004Edition4,
}

public sealed class InvalidPackageStateTransitionException(PackageState from, string action)
    : InvalidOperationException($"A package version that is {from} cannot be {action}.")
{
    public PackageState From { get; } = from;
}

/// <summary>A chunk was refused (UPL-001, UPL-003, UPL-011); <see cref="ExpectedIndex"/> tells the client where to resume.</summary>
public sealed class ChunkRejectedException(int expectedIndex, string message) : InvalidOperationException(message)
{
    public int ExpectedIndex { get; } = expectedIndex;
}

/// <summary>One uploaded zip of a package: its upload progress and its way through the pipeline (UPL-006).</summary>
public sealed class PackageVersion
{
    private PackageVersion()
    {
        OriginalFileName = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid PackageId { get; private set; }

    public PackageState State { get; private set; }

    /// <summary>The customer's file name, for display only (UPL-009); never used in a path (UPL-004).</summary>
    public string OriginalFileName { get; private set; }

    public long DeclaredBytes { get; private set; }

    public int ChunkSize { get; private set; }

    public int ChunksReceived { get; private set; }

    public long BytesReceived { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the worker may take this version (PIP-003, PIP-018).</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    public ContentLabel? Label { get; private set; }

    public ScormVersion? ScormVersion { get; private set; }

    /// <summary>Where the first SCO starts, inside the package (PIP-019); what launches open (EMB-002).</summary>
    public string? LaunchHref { get; private set; }

    /// <summary>Size of the published files, counted against storage (QTA-002, PIP-019).</summary>
    public long ExtractedBytes { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public DateTimeOffset? LastScannedAt { get; private set; }

    /// <summary>Why the version was rejected, disabled or sent back to the queue; shown to the owner.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>The check that stopped a rejected version, shown to the owner ("web files only").</summary>
    public string? FailedStep { get; private set; }

    /// <summary>How many times processing had to stop and wait (PIP-003).</summary>
    public int ScanAttempts { get; private set; }

    public int ChunkCount => (int)((DeclaredBytes + ChunkSize - 1) / ChunkSize);

    public bool IsUploadComplete => ChunksReceived == ChunkCount;

    public static PackageVersion StartUpload(Guid id, Guid packageId, string originalFileName, long declaredBytes, int chunkSize, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(declaredBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);

        return new PackageVersion
        {
            Id = id,
            PackageId = packageId,
            State = PackageState.Uploading,
            OriginalFileName = DisplayName(originalFileName),
            DeclaredBytes = declaredBytes,
            ChunkSize = chunkSize,
            CreatedAt = now,
        };
    }

    /// <summary>Accepts the next chunk only if it is the expected one with exactly the expected length (UPL-011).</summary>
    public void RecordChunk(int index, long length)
    {
        if (State != PackageState.Uploading)
        {
            throw new InvalidPackageStateTransitionException(State, "sent more data");
        }

        if (IsUploadComplete)
        {
            throw new ChunkRejectedException(ChunksReceived, "Every part of this upload has already arrived.");
        }

        if (index != ChunksReceived)
        {
            throw new ChunkRejectedException(ChunksReceived, $"Part {index} arrived out of order; part {ChunksReceived} was expected.");
        }

        var expected = ExpectedChunkLength(index);
        if (length != expected)
        {
            throw new ChunkRejectedException(ChunksReceived, $"Part {index} should be {expected} bytes but was {length}.");
        }

        ChunksReceived++;
        BytesReceived += length;
    }

    public void MarkQueued(DateTimeOffset now)
    {
        if (State == PackageState.Uploading && !IsUploadComplete)
        {
            throw new InvalidPackageStateTransitionException(State, "queued before every part has arrived");
        }

        Move(PackageState.Uploading, PackageState.Queued, "queued");
        NextAttemptAt = now;
    }

    public void StartProcessing() => Move(PackageState.Queued, PackageState.Processing, "processed");

    public void ReturnToQueue(string reason, DateTimeOffset nextAttemptAt)
    {
        Move(PackageState.Processing, PackageState.Queued, "returned to the queue", reason);
        ScanAttempts++;
        NextAttemptAt = nextAttemptAt;
    }

    public void Publish(ContentLabel label, ScormVersion version, string launchHref, long extractedBytes, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launchHref);
        ArgumentOutOfRangeException.ThrowIfNegative(extractedBytes);
        Move(PackageState.Processing, PackageState.Ready, "published");
        Label = label;
        ScormVersion = version;
        LaunchHref = launchHref;
        ExtractedBytes = extractedBytes;
        PublishedAt = now;
        LastScannedAt = now;
        NextAttemptAt = null;
    }

    public void Reject(string reason, string? failedStep = null)
    {
        Move(PackageState.Processing, PackageState.Rejected, "rejected", Required(reason));
        FailedStep = failedStep;
        NextAttemptAt = null;
    }

    /// <summary>How long the chunk at <paramref name="index"/> must be (UPL-011).</summary>
    public long ExpectedChunkLength(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, ChunkCount);
        return index == ChunkCount - 1 ? DeclaredBytes - ((long)index * ChunkSize) : ChunkSize;
    }

    public void Disable(string reason) => Move(PackageState.Ready, PackageState.Disabled, "disabled", Required(reason));

    public void Reenable() => Move(PackageState.Disabled, PackageState.Ready, "re-enabled");

    /// <summary>A rescan found nothing (PIP-015).</summary>
    public void MarkRescanned(DateTimeOffset now)
    {
        if (State != PackageState.Ready)
        {
            throw new InvalidPackageStateTransitionException(State, "rescanned");
        }

        LastScannedAt = now;
    }

    private void Move(PackageState from, PackageState to, string action, string? reason = null)
    {
        if (State != from)
        {
            throw new InvalidPackageStateTransitionException(State, action);
        }

        State = to;
        StatusReason = reason;
    }

    private static string Required(string reason) =>
        string.IsNullOrWhiteSpace(reason) ? throw new ArgumentException("A reason is required.", nameof(reason)) : reason.Trim();

    private static string DisplayName(string? fileName)
    {
        var name = (fileName ?? string.Empty).Split('/', '\\')[^1];
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length > 255)
        {
            name = name[^255..];
        }

        return name.Length == 0 ? "upload.zip" : name;
    }
}
