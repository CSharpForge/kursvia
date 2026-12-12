using Kursvia.Core.Quotas;

namespace Kursvia.Core.Tests.Quotas;

/// <summary>QTA-001 (defaults), QTA-002 (storage counts reservations), QTA-003 (refused up front, naming the limit), QTA-006.</summary>
public class QuotaPolicyTests
{
    private const long MiB = 1024 * 1024;
    private readonly IQuotaPolicy _policy = new QuotaPolicy(QuotaLimits.Default);

    private static AccountUsage Usage(long storage = 0, int packages = 0, int uploadsToday = 0) => new(storage, packages, uploadsToday);

    [Fact]
    public void Defaults_match_the_spec()
    {
        var d = QuotaLimits.Default;

        Assert.Equal(2L * 1024 * MiB, d.StorageBytes);
        Assert.Equal(500 * MiB, d.PackageBytes);
        Assert.Equal(50, d.MaxPackages);
        Assert.Equal(20, d.UploadsPerDay);
        Assert.Equal(10_000, d.LaunchesPerMonth);
    }

    [Fact]
    public void An_upload_within_every_limit_is_allowed()
    {
        Assert.True(_policy.CheckUpload(Usage(storage: 100 * MiB, packages: 3, uploadsToday: 2), 200 * MiB, newPackage: true).IsAllowed);
    }

    [Fact]
    public void A_package_over_the_size_limit_is_refused_and_the_limit_named()
    {
        var decision = _policy.CheckUpload(Usage(), 500 * MiB + 1, newPackage: true);

        Assert.False(decision.IsAllowed);
        Assert.Contains("500 MB", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Storage_counts_what_is_stored_and_reserved_and_names_current_use()
    {
        var decision = _policy.CheckUpload(Usage(storage: 1900 * MiB), 200 * MiB, newPackage: false);

        Assert.False(decision.IsAllowed);
        Assert.Contains("2 GB", decision.Message, StringComparison.Ordinal);
        Assert.Contains("1.9 GB", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_package_past_the_package_count_is_refused_but_a_new_version_is_not()
    {
        Assert.False(_policy.CheckUpload(Usage(packages: 50), MiB, newPackage: true).IsAllowed);
        Assert.True(_policy.CheckUpload(Usage(packages: 50), MiB, newPackage: false).IsAllowed);
    }

    [Fact]
    public void The_daily_upload_limit_applies()
    {
        var decision = _policy.CheckUpload(Usage(uploadsToday: 20), MiB, newPackage: false);

        Assert.False(decision.IsAllowed);
        Assert.Contains("20 uploads a day", decision.Message, StringComparison.Ordinal);
    }
}
