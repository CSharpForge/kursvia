using Kursvia.Core.Embeds;
using Kursvia.Core.Launch;
using Kursvia.Core.Packages;
using Kursvia.Core.Tests.Fakes;

namespace Kursvia.Core.Tests.Embeds;

/// <summary>EMB-001..008 at the service level, against in-memory stores.</summary>
public class EmbedServicesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();
    private const string AppOrigin = "https://kursvia.test";
    private const string ContentDomain = "content.kursvia.test";
    private const string AnonId = "AbCdEfGh12345678";

    private readonly InMemoryPackageStore _packages = new();
    private readonly InMemoryEmbedStore _embeds;
    private readonly FixedClock _clock = new(Now);
    private readonly LaunchTokens _tokens = new(new LaunchSigningKey(new byte[32]));
    private readonly EmbedService _service;
    private readonly EmbedLauncher _launcher;
    private readonly Tracker _tracker;
    private readonly EmbedResults _results;

    public EmbedServicesTests()
    {
        _embeds = new InMemoryEmbedStore(_packages);
        var options = new EmbedOptions(AppOrigin, ContentDomain, "https", TimeSpan.FromHours(2), TimeSpan.FromHours(12));
        _service = new EmbedService(_packages, _embeds, _clock, options);
        _launcher = new EmbedLauncher(_embeds, _packages, _tokens, _clock, options);
        _tracker = new Tracker(_embeds, _embeds, _embeds, _packages, _tokens, _clock, options);
        _results = new EmbedResults(_embeds, _embeds);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (Package Package, PackageVersion Version) LivePackage(string title = "Fire & safety <basics>", ScormVersion scorm = ScormVersion.Scorm12)
    {
        var package = Package.Create(Guid.NewGuid(), Owner, title, Now);
        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, Now);
        version.RecordChunk(0, 4);
        version.MarkQueued(Now);
        version.StartProcessing();
        version.Publish(ContentLabel.New(new SystemSecureRandom()), scorm, "story/index_lms.html", 10, Now);
        package.MakeLive(version.Id);
        _packages.Add(package);
        _packages.Add(version);
        return (package, version);
    }

    private async Task<EmbedView> CreatedAsync(Package package, params string[] sites) =>
        (await _service.CreateAsync(Owner, package.Id, "Intranet", sites.Length == 0 ? ["https://intranet.example.com"] : sites, Ct)).Value!;

    private static string LabelOrigin(PackageVersion v) => $"https://{v.Label}.{ContentDomain}";

    private async Task<string> TokenFromLaunchAsync(Guid embedId, string? learner = null)
    {
        var launch = await _launcher.LaunchAsync(embedId, learner, Ct);
        return Uri.UnescapeDataString(launch.Url!.Split("?t=")[1]);
    }

    [Fact]
    public async Task Creating_an_embed_gives_its_launch_url_and_a_safe_snippet()
    {
        var (package, _) = LivePackage();

        var outcome = await _service.CreateAsync(Owner, package.Id, "Intranet", ["https://Intranet.example.com/"], Ct);

        Assert.Equal(EmbedOutcomeKind.Ok, outcome.Kind);
        var view = outcome.Value!;
        Assert.Equal($"{AppOrigin}/e/{view.Id}", view.LaunchUrl);
        Assert.Equal(["https://intranet.example.com"], view.AllowedSites);
        Assert.Equal($"<iframe src=\"{view.LaunchUrl}\" title=\"Fire &amp; safety &lt;basics&gt;\" width=\"100%\" height=\"600\" allow=\"fullscreen\" loading=\"lazy\"></iframe>", view.Snippet);
    }

    [Fact]
    public async Task Bad_sites_are_invalid_and_someone_elses_package_is_not_found()
    {
        var (package, _) = LivePackage();

        Assert.Equal(EmbedOutcomeKind.Invalid, (await _service.CreateAsync(Owner, package.Id, null, ["http://evil.example"], Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.CreateAsync(Guid.NewGuid(), package.Id, null, ["https://a.example"], Ct)).Kind);
        Assert.Empty(_embeds.Embeds);
    }

    [Fact]
    public async Task Embeds_are_listed_changed_and_deleted_only_by_their_owner()
    {
        var (package, _) = LivePackage();
        var view = await CreatedAsync(package);
        var stranger = Guid.NewGuid();

        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.ListAsync(stranger, package.Id, Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.UpdateAsync(stranger, view.Id, null, ["https://a.example"], Ct)).Kind);
        Assert.Equal(EmbedOutcomeKind.NotFound, (await _service.DeleteAsync(stranger, view.Id, Ct)).Kind);

        var changed = await _service.UpdateAsync(Owner, view.Id, "LMS", ["https://lms.example.edu"], Ct);
        Assert.Equal(["https://lms.example.edu"], changed.Value!.AllowedSites);
        Assert.Single((await _service.ListAsync(Owner, package.Id, Ct)).Value!);
        Assert.Equal(EmbedOutcomeKind.Ok, (await _service.DeleteAsync(Owner, view.Id, Ct)).Kind);
        Assert.Empty(_embeds.Embeds);
    }

    [Fact]
    public async Task A_launch_redirects_to_the_live_versions_player_with_a_signed_token_and_counts()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);

        var launch = await _launcher.LaunchAsync(view.Id, null, Ct);

        Assert.Equal(LaunchKind.Redirect, launch.Kind);
        Assert.StartsWith($"https://{version.Label}.{ContentDomain}/_p/launch.html?t=", launch.Url, StringComparison.Ordinal);
        var grant = _tokens.Verify(Uri.UnescapeDataString(launch.Url!.Split("?t=")[1]), version.Label!.Value, Now);
        Assert.NotNull(grant);
        Assert.Equal(LaunchMode.Embed, grant.Mode);
        Assert.Equal(view.Id, grant.SourceId);
        Assert.Equal("story/index_lms.html", grant.LaunchHref);
        Assert.Equal(AppOrigin, grant.AppOrigin);
        Assert.Equal(Now.AddHours(2), grant.ExpiresAt);
        Assert.Equal(1, _embeds.Embeds.Single().LaunchCount);
    }

    [Fact]
    public async Task A_customers_learner_value_travels_inside_the_token()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);

        var token = await TokenFromLaunchAsync(view.Id, "employee-4711");

        Assert.Equal("employee-4711", _tokens.Verify(token, version.Label!.Value, Now)!.Learner);
        Assert.Equal(LaunchKind.InvalidLearner, (await _launcher.LaunchAsync(view.Id, "bad\nvalue", Ct)).Kind);
    }

    [Fact]
    public async Task Launching_what_is_not_there_is_unavailable_and_still_frameable_by_the_sites()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package, "https://lms.example.edu");

        var unknown = await _launcher.LaunchAsync(Guid.NewGuid(), null, Ct);
        version.Disable("Abuse report");
        var disabled = await _launcher.LaunchAsync(view.Id, null, Ct);

        Assert.Equal((LaunchKind.Unavailable, 404, "'none'"), (unknown.Kind, unknown.Status, unknown.FrameAncestors));
        Assert.Equal((LaunchKind.Unavailable, 410, "https://lms.example.edu"), (disabled.Kind, disabled.Status, disabled.FrameAncestors));
    }

    [Fact]
    public async Task A_commit_is_stored_per_learner_and_read_back_for_resume()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var token = await TokenFromLaunchAsync(view.Id);
        const string cmi = """{"cmi":{"core":{"lesson_status":"incomplete","lesson_location":"p3"},"suspend_data":"xyz"}}""";

        var commit = await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), AnonId, cmi, Ct);
        var load = await _tracker.LoadAsync(view.Id, token, LabelOrigin(version), AnonId, Ct);
        var otherLearner = await _tracker.LoadAsync(view.Id, token, LabelOrigin(version), "ZyXwVuTs98765432", Ct);

        Assert.Equal(TrackingKind.Ok, commit.Kind);
        Assert.Equal(LabelOrigin(version), commit.AllowedOrigin);
        Assert.Equal(cmi, load.CmiJson);
        Assert.Equal("{}", otherLearner.CmiJson);
        var attempt = Assert.Single(_embeds.Attempts);
        Assert.Equal("a:" + AnonId, attempt.LearnerKey);
        Assert.Equal(version.Id, attempt.VersionId);
    }

    [Fact]
    public async Task The_tokens_learner_wins_over_the_anonymous_id()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var token = await TokenFromLaunchAsync(view.Id, "employee-4711");

        await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), AnonId, """{"cmi":{"core":{}}}""", Ct);

        Assert.Equal("u:employee-4711", _embeds.Attempts.Single().LearnerKey);
    }

    [Fact]
    public async Task Commits_with_the_wrong_origin_token_or_embed_are_forbidden()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var other = await CreatedAsync(package);
        var token = await TokenFromLaunchAsync(view.Id);
        const string cmi = """{"cmi":{"core":{}}}""";

        Assert.Equal(TrackingKind.Forbidden, (await _tracker.CommitAsync(view.Id, token, "https://evil.example", AnonId, cmi, Ct)).Kind);
        Assert.Equal(TrackingKind.Forbidden, (await _tracker.CommitAsync(view.Id, token, $"https://zzzzzzzzzzzzzzzzzzzzzzzzzz.{ContentDomain}", AnonId, cmi, Ct)).Kind);
        Assert.Equal(TrackingKind.Forbidden, (await _tracker.CommitAsync(other.Id, token, LabelOrigin(version), AnonId, cmi, Ct)).Kind);
        Assert.Equal(TrackingKind.Forbidden, (await _tracker.CommitAsync(view.Id, "forged.token", LabelOrigin(version), AnonId, cmi, Ct)).Kind);
        Assert.Equal(TrackingKind.Forbidden, (await _tracker.CommitAsync(view.Id, token, null, AnonId, cmi, Ct)).Kind);
        Assert.Empty(_embeds.Attempts);
    }

    [Fact]
    public async Task Tokens_are_accepted_for_twelve_hours_past_expiry_and_not_after()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var token = await TokenFromLaunchAsync(view.Id);
        const string cmi = """{"cmi":{"core":{}}}""";

        _clock.UtcNow = Now.AddHours(2 + 11);
        Assert.Equal(TrackingKind.Ok, (await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), AnonId, cmi, Ct)).Kind);
        _clock.UtcNow = Now.AddHours(2 + 13);
        Assert.Equal(TrackingKind.Forbidden, (await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), AnonId, cmi, Ct)).Kind);
    }

    [Fact]
    public async Task A_missing_learner_or_a_body_that_is_not_cmi_is_invalid()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var token = await TokenFromLaunchAsync(view.Id);

        Assert.Equal(TrackingKind.Invalid, (await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), null, """{"cmi":{}}""", Ct)).Kind);
        Assert.Equal(TrackingKind.Invalid, (await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), AnonId, "not json", Ct)).Kind);
    }

    [Fact]
    public async Task Results_sum_up_attempts_and_the_csv_defuses_formulas()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var passed = await TokenFromLaunchAsync(view.Id, "=HYPERLINK(\"http://evil\")");
        var failed = await TokenFromLaunchAsync(view.Id);
        await _tracker.CommitAsync(view.Id, passed, LabelOrigin(version), null, """{"cmi":{"core":{"lesson_status":"passed","score":{"raw":"90"}}}}""", Ct);
        await _tracker.CommitAsync(view.Id, failed, LabelOrigin(version), AnonId, """{"cmi":{"core":{"lesson_status":"failed","score":{"raw":"40"}}}}""", Ct);

        var results = (await _results.GetAsync(Owner, view.Id, Ct))!;
        var csv = (await _results.CsvAsync(Owner, view.Id, Ct))!;

        Assert.Equal((2, 2, 2, 1, 1, 65m), (results.Launches, results.Attempts, results.Completed, results.Passed, results.Failed, results.AverageScore));
        Assert.Equal(2, results.Recent.Count);
        Assert.StartsWith("learner,completion,success,score,started,updated", csv, StringComparison.Ordinal);
        Assert.Contains("\"'=HYPERLINK(\"\"http://evil\"\")\"", csv, StringComparison.Ordinal);
        Assert.Contains("anonymous AbCdEf", csv, StringComparison.Ordinal);
        Assert.Null(await _results.GetAsync(Guid.NewGuid(), view.Id, Ct));
        Assert.Null(await _results.CsvAsync(Guid.NewGuid(), view.Id, Ct));
    }

    [Fact]
    public async Task Deleting_an_embed_deletes_its_attempts()
    {
        var (package, version) = LivePackage();
        var view = await CreatedAsync(package);
        var token = await TokenFromLaunchAsync(view.Id);
        await _tracker.CommitAsync(view.Id, token, LabelOrigin(version), AnonId, """{"cmi":{"core":{}}}""", Ct);

        await _service.DeleteAsync(Owner, view.Id, Ct);

        Assert.Empty(_embeds.Attempts);
    }
}
