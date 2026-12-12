using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Quotas;

/// <summary>The free plan's limits (QTA-001). Bound from configuration section <c>Quotas</c>.</summary>
public sealed record QuotaLimits(long StorageBytes, long PackageBytes, int MaxPackages, int UploadsPerDay, int LaunchesPerMonth)
{
    public static QuotaLimits Default { get; } = new(2L * 1024 * 1024 * 1024, 500L * 1024 * 1024, 50, 20, 10_000);
}

/// <summary>What an account uses now: stored and reserved bytes (QTA-002), packages, uploads started today (UTC).</summary>
public sealed record AccountUsage(long StorageBytes, int Packages, int UploadsToday);

public sealed record QuotaDecision(bool IsAllowed, string Message)
{
    public static QuotaDecision Allowed { get; } = new(true, string.Empty);

    public static QuotaDecision Refused(string message) => new(false, message);
}

/// <summary>Every quota check goes through here (QTA-006).</summary>
public interface IQuotaPolicy
{
    QuotaDecision CheckUpload(AccountUsage usage, long declaredBytes, bool newPackage);
}

/// <summary>Refuses up front, naming the limit and the current use (QTA-003).</summary>
public sealed class QuotaPolicy(QuotaLimits limits) : IQuotaPolicy
{
    public QuotaDecision CheckUpload(AccountUsage usage, long declaredBytes, bool newPackage)
    {
        ArgumentNullException.ThrowIfNull(usage);

        if (declaredBytes > limits.PackageBytes)
        {
            return QuotaDecision.Refused($"Packages can be at most {ByteSize.Format(limits.PackageBytes)}; this one is {ByteSize.Format(declaredBytes)}.");
        }

        if (usage.UploadsToday >= limits.UploadsPerDay)
        {
            return QuotaDecision.Refused($"You have reached {limits.UploadsPerDay} uploads a day, the most an account can make. Try again after midnight UTC.");
        }

        if (newPackage && usage.Packages >= limits.MaxPackages)
        {
            return QuotaDecision.Refused($"You have {usage.Packages} packages, the most an account can have. Delete one, or upload a new version of an existing package.");
        }

        if (usage.StorageBytes + declaredBytes > limits.StorageBytes)
        {
            return QuotaDecision.Refused($"This upload would go over your {ByteSize.Format(limits.StorageBytes)} of storage: you use {ByteSize.Format(usage.StorageBytes)} and the upload is {ByteSize.Format(declaredBytes)}. Delete a package or an old version first.");
        }

        return QuotaDecision.Allowed;
    }
}
