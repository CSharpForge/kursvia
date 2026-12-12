using System.IO.Compression;
using System.Xml.Linq;
using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Kursvia.Core.Launch;
using Kursvia.Core.Packages;
using Kursvia.Core.Tests.Fakes;

namespace Kursvia.Core.Tests.Dispatches;

/// <summary>DSP-001..008 at the service level: management, launch rules, the zip, and following the live version.</summary>
public class DispatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();
    private const string ContentDomain = "content.kursvia.test";
    private const string Lms = "https://lms.example.edu";

    private readonly InMemoryPackageStore _packages = new();
    private readonly InMemoryDispatchStore _dispatches;
    private readonly FixedClock _clock = new(Now);
    private readonly LaunchTokens _tokens = new(new LaunchSigningKey(new byte[32]));
    private readonly DispatchService _service;
    private readonly DispatchLauncher _launcher;

    public DispatchTests()
    {
        _dispatches = new InMemoryDispatchStore(_packages);
        var options = new EmbedOptions("https://kursvia.test", ContentDomain, "https", TimeSpan.FromHours(2), TimeSpan.FromHours(12));
        _service = new DispatchService(_packages, _dispatches, new FakeDispatchAssets(), _clock, options);
        _launcher = new DispatchLauncher(_dispatches, _packages, _tokens, _clock, options);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (Package Package, PackageVersion Version) LivePackage(ScormVersion scorm = ScormVersion.Scorm12, string title = "Fire & safety <basics>")
    {
        var package = Package.Create(Guid.NewGuid(), Owner, title, Now);
        var version = Published(package, scorm);
        package.MakeLive(version.Id);
        _packages.Add(package);
        return (package, version);
    }

    private PackageVersion Published(Package package, ScormVersion scorm)
    {
        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, Now);
        version.RecordChunk(0, 4);
        version.MarkQueued(Now);
        version.StartProcessing();
        version.Publish(ContentLabel.New(new SystemSecureRandom()), scorm, "story/index_lms.html", 10, Now);
        _packages.Add(version);
        return version;
    }

    private async Task<DispatchView> CreatedAsync(Package package, DispatchSettings? settings = null) =>
        (await _service.CreateAsync(Owner, package.Id, settings ?? new DispatchSettings("LMS", null, null, null, true), Ct)).Value!;

    [Fact]
    public async Task Dispatches_are_managed_by_their_owner_only()
    {
        var (package, _) = LivePackage();
        var view = await CreatedAsync(package);
        var stranger = Guid.NewGuid();

        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.CreateAsync(stranger, package.Id, new DispatchSettings(null, null, null, null, true), Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.UpdateAsync(stranger, view.Id, new DispatchSettings(null, null, null, null, false), Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.DeleteAsync(stranger, view.Id, Ct)).Kind);
        Assert.Null(await _service.ZipAsync(stranger, view.Id, Ct));
        Assert.Single((await _service.ListAsync(Owner, package.Id, Ct)).Value!);
        Assert.Equal(EmbedOutcomeKind.Ok, (await _service.DeleteAsync(Owner, view.Id, Ct)).Kind);
    }

    [Fact]
    public async Task Bad_settings_are_invalid()
    {
        var (package, _) = LivePackage();

        Assert.Equal(EmbedOutcomeKind.Invalid, (await _service.CreateAsync(Owner, package.Id, new DispatchSettings(null, null, 0, null, true), Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.Invalid, (await _service.CreateAsync(Owner, package.Id, new DispatchSettings(null, null, null, ["http://lms.example"], true), Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.Invalid, (await _service.CreateAsync(Owner, package.Id, new DispatchSettings(null, Now.AddDays(-1), null, null, true), Ct)).Kind);
    }

    [Fact]
    public async Task A_launch_gives_the_players_url_and_the_exact_label_origin_and_counts()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);

        var launch = await _launcher.LaunchAsync(view.Id, Lms, Ct);

        Assert.Equal(DispatchLaunchKind.Ok, launch.Kind);
        Assert.Equal($"https://{version.Label}.{ContentDomain}", launch.Origin);
        Assert.StartsWith(launch.Origin + "/_p/launch.html?t=", launch.Url, StringComparison.Ordinal);
        var grant = _tokens.Verify(Uri.UnescapeDataString(launch.Url!.Split("?t=")[1]), version.Label!.Value, Now)!;
        Assert.Equal(LaunchMode.Dispatch, grant.Mode);
        Assert.Equal(view.Id, grant.SourceId);
        Assert.Equal(Lms, grant.ParentOrigin);
        Assert.Equal(1, _dispatches.Dispatches.Single().LaunchCount);
    }

    [Fact]
    public async Task A_dispatch_that_is_off_expired_or_used_up_refuses_with_a_reason()
    {
        var (package, _) = LivePackage();
        var off = await CreatedAsync(package, new DispatchSettings(null, null, null, null, false));
        var expiring = await CreatedAsync(package, new DispatchSettings(null, Now.AddHours(1), null, null, true));
        var capped = await CreatedAsync(package, new DispatchSettings(null, null, 1, null, true));

        Assert.Equal(403, (await _launcher.LaunchAsync(off.Id, Lms, Ct)).Status);
        Assert.Equal(DispatchLaunchKind.Ok, (await _launcher.LaunchAsync(capped.Id, Lms, Ct)).Kind);
        var usedUp = await _launcher.LaunchAsync(capped.Id, Lms, Ct);
        _clock.UtcNow = Now.AddHours(2);
        var expired = await _launcher.LaunchAsync(expiring.Id, Lms, Ct);

        Assert.Equal((DispatchLaunchKind.Refused, 403), (usedUp.Kind, usedUp.Status));
        Assert.Contains("launch", usedUp.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((DispatchLaunchKind.Refused, 410), (expired.Kind, expired.Status));
        Assert.Equal(404, (await _launcher.LaunchAsync(Guid.NewGuid(), Lms, Ct)).Status);
    }

    [Fact]
    public async Task An_allowed_list_is_checked_against_the_requests_origin()
    {
        var (package, _) = LivePackage();
        var view = await CreatedAsync(package, new DispatchSettings(null, null, null, [Lms], true));

        Assert.Equal(DispatchLaunchKind.Ok, (await _launcher.LaunchAsync(view.Id, "https://LMS.example.edu", Ct)).Kind);
        Assert.Equal(403, (await _launcher.LaunchAsync(view.Id, "https://other.example", Ct)).Status);
        Assert.Equal(403, (await _launcher.LaunchAsync(view.Id, null, Ct)).Status);
    }

    [Fact]
    public async Task A_dispatch_follows_the_live_version_and_refuses_when_it_is_disabled()
    {
        var (package, first) = LivePackage();
        var view = await CreatedAsync(package);
        var second = Published(package, ScormVersion.Scorm12);

        package.MakeLive(second.Id);
        var launch = await _launcher.LaunchAsync(view.Id, Lms, Ct);
        second.Disable("Abuse report");
        var disabled = await _launcher.LaunchAsync(view.Id, Lms, Ct);

        Assert.Contains(second.Label!.Value.Value, launch.Origin, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Label!.Value.Value, launch.Url, StringComparison.Ordinal);
        Assert.Equal(410, disabled.Status);
    }

    [Theory]
    [InlineData(ScormVersion.Scorm12, "1.2", "http://www.adlnet.org/xsd/adlcp_rootv1p2", "scormtype")]
    [InlineData(ScormVersion.Scorm2004Edition3, "2004 3rd Edition", "http://www.adlnet.org/xsd/adlcp_v1p3", "scormType")]
    [InlineData(ScormVersion.Scorm2004Edition4, "2004 4th Edition", "http://www.adlnet.org/xsd/adlcp_v1p3", "scormType")]
    public async Task The_zip_is_a_one_sco_package_of_the_live_versions_scorm_version(ScormVersion scorm, string schemaVersion, string adlcp, string typeAttribute)
    {
        var (package, _) = LivePackage(scorm);
        var view = await CreatedAsync(package);

        var zip = (await _service.ZipAsync(Owner, view.Id, Ct))!;
        using var archive = new ZipArchive(new MemoryStream(zip.Bytes));
        var manifest = XDocument.Load(archive.GetEntry("imsmanifest.xml")!.Open());
        XNamespace a = adlcp;

        Assert.Equal(["cross-frame-lms.min.js", "imsmanifest.xml", "index.html", "stub.js"], archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(schemaVersion, manifest.Descendants().Single(e => e.Name.LocalName == "schemaversion").Value);
        var resource = manifest.Descendants().Single(e => e.Name.LocalName == "resource");
        Assert.Equal("sco", (string?)resource.Attribute(a + typeAttribute));
        Assert.Equal("index.html", (string?)resource.Attribute("href"));
        Assert.Equal("Fire & safety <basics>", manifest.Descendants().First(e => e.Name.LocalName == "title").Value);
        Assert.EndsWith(".zip", zip.FileName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_stub_page_carries_the_dispatch_configuration_safely_encoded()
    {
        var (package, _) = LivePackage();
        var view = await CreatedAsync(package);

        var zip = (await _service.ZipAsync(Owner, view.Id, Ct))!;
        using var archive = new ZipArchive(new MemoryStream(zip.Bytes));
        using var reader = new StreamReader(archive.GetEntry("index.html")!.Open());
        var page = await reader.ReadToEndAsync(Ct);

        Assert.Contains($"data-dispatch=\"{view.Id}\"", page, StringComparison.Ordinal);
        Assert.Contains("data-app=\"https://kursvia.test\"", page, StringComparison.Ordinal);
        Assert.Contains($"data-content-domain=\"{ContentDomain}\"", page, StringComparison.Ordinal);
        Assert.Contains("data-version=\"1.2\"", page, StringComparison.Ordinal);
        Assert.Contains("<title>Fire &amp; safety &lt;basics&gt;</title>", page, StringComparison.Ordinal);
        Assert.Contains("<script src=\"cross-frame-lms.min.js\"></script>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task There_is_no_zip_without_a_live_version()
    {
        var package = Package.Create(Guid.NewGuid(), Owner, "Empty", Now);
        _packages.Add(package);
        var view = await CreatedAsync(package);

        Assert.Null(await _service.ZipAsync(Owner, view.Id, Ct));
    }
}
