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

/// <summary>One uploaded zip of a package and its way through the pipeline (UPL-006).</summary>
public sealed class PackageVersion
{
    private PackageVersion(Guid id, Guid packageId)
    {
        Id = id;
        PackageId = packageId;
        State = PackageState.Uploading;
    }

    public Guid Id { get; }

    public Guid PackageId { get; }

    public PackageState State { get; private set; }

    public ContentLabel? Label { get; private set; }

    public ScormVersion? ScormVersion { get; private set; }

    /// <summary>Why the version was rejected, disabled or sent back to the queue; shown to the owner.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>How many times processing had to stop because the scanner could not be used (PIP-003).</summary>
    public int ScanAttempts { get; private set; }

    public static PackageVersion StartUpload(Guid id, Guid packageId) => new(id, packageId);

    public void MarkQueued() => Move(PackageState.Uploading, PackageState.Queued, "queued");

    public void StartProcessing() => Move(PackageState.Queued, PackageState.Processing, "processed");

    public void ReturnToQueue(string reason)
    {
        Move(PackageState.Processing, PackageState.Queued, "returned to the queue", reason);
        ScanAttempts++;
    }

    public void Publish(ContentLabel label, ScormVersion version)
    {
        Move(PackageState.Processing, PackageState.Ready, "published");
        Label = label;
        ScormVersion = version;
    }

    public void Reject(string reason) => Move(PackageState.Processing, PackageState.Rejected, "rejected", Required(reason));

    public void Disable(string reason) => Move(PackageState.Ready, PackageState.Disabled, "disabled", Required(reason));

    public void Reenable() => Move(PackageState.Disabled, PackageState.Ready, "re-enabled");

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
}
