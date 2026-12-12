using Kursvia.Core.Abstractions;
using Kursvia.Core.Launch;
using Kursvia.Core.Packages;
using Kursvia.Core.Tests.Fakes;

namespace Kursvia.Core.Tests.Launch;

/// <summary>CNT-002, CNT-005, CNT-006, CNT-012: what nginx is told about a request for a label's page.</summary>
public class ContentAccessTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly ContentLabel Live = ContentLabel.Parse("abcdefghijklmnopqrstuvwxyz");
    private static readonly ContentLabel Off = ContentLabel.Parse("bbbbbbbbbbbbbbbbbbbbbbbbbb");
    private static readonly ContentLabel Processing = ContentLabel.Parse("cccccccccccccccccccccccccc");

    private sealed class FakeLabels : ILabelDirectory, IEmbeddersReader
    {
        public Task<PackageState?> FindStateAsync(ContentLabel label, CancellationToken cancellationToken) =>
            Task.FromResult<PackageState?>(label == Live ? PackageState.Ready : label == Off ? PackageState.Disabled : label == Processing ? PackageState.Processing : null);

        public Task<PackageVersion?> FindVersionAsync(ContentLabel label, CancellationToken cancellationToken) => Task.FromResult<PackageVersion?>(null);

        public List<string> Origins { get; } = [];

        public Task<IReadOnlyList<string>> AllowedOriginsAsync(ContentLabel label, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(Origins);
    }

    private readonly FakeLabels _labels = new();
    private readonly LaunchTokens _tokens = new(new LaunchSigningKey(new byte[32]));
    private readonly ContentAccess _access;

    public ContentAccessTests() =>
        _access = new ContentAccess(_labels, _labels, _tokens, new FixedClock(Now), new ContentAccessOptions("kursvia-content.test", "https://kursvia.test"));

    private Task<ContentAccessDecision> Check(string host, string uri) => _access.CheckAsync(host, uri, TestContext.Current.CancellationToken);

    private string TokenFor(ContentLabel label) =>
        _tokens.Issue(new LaunchGrant(label, LaunchMode.Embed, Guid.NewGuid(), ScormVersion.Scorm12, "index.html", "https://kursvia.test", null, Now.AddHours(1)));

    [Fact]
    public async Task A_live_labels_page_is_allowed_and_frameable_by_the_app()
    {
        var decision = await Check($"{Live}.kursvia-content.test", "/story/index.html");

        Assert.Equal(ContentAccessStatus.Allowed, decision.Status);
        Assert.Equal("https://kursvia.test", decision.FrameAncestors);
    }

    [Fact]
    public async Task Allowed_sites_are_added_to_the_frame_ancestors()
    {
        _labels.Origins.AddRange(["https://lms.example.edu", "https://intranet.example.com"]);

        var decision = await Check($"{Live}.kursvia-content.test", "/index.html");

        Assert.Equal("https://kursvia.test https://lms.example.edu https://intranet.example.com", decision.FrameAncestors);
    }

    [Theory]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ.kursvia-content.test:443")]
    [InlineData("abcdefghijklmnopqrstuvwxyz.KURSVIA-CONTENT.TEST")]
    public async Task Host_case_and_port_do_not_matter(string host)
    {
        Assert.Equal(ContentAccessStatus.Allowed, (await Check(host, "/index.html")).Status);
    }

    [Theory]
    [InlineData("kursvia-content.test")]
    [InlineData("abcdefghijklmnopqrstuvwxyz.kursvia.test")]
    [InlineData("abcdefghijklmnopqrstuvwxyz.kursvia-content.test.evil.example")]
    [InlineData("x.abcdefghijklmnopqrstuvwxyz.kursvia-content.test")]
    [InlineData("not-a-label.kursvia-content.test")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzz.kursvia-content.test")]
    [InlineData("")]
    public async Task Hosts_that_are_not_a_known_label_are_not_found(string host)
    {
        Assert.Equal(ContentAccessStatus.NotFound, (await Check(host, "/index.html")).Status);
    }

    [Fact]
    public async Task A_disabled_label_is_gone()
    {
        Assert.Equal(ContentAccessStatus.Gone, (await Check($"{Off}.kursvia-content.test", "/index.html")).Status);
    }

    [Fact]
    public async Task A_label_that_is_not_ready_is_not_found()
    {
        Assert.Equal(ContentAccessStatus.NotFound, (await Check($"{Processing}.kursvia-content.test", "/index.html")).Status);
    }

    [Fact]
    public async Task The_player_page_needs_a_token_for_this_label()
    {
        var host = $"{Live}.kursvia-content.test";

        Assert.Equal(ContentAccessStatus.Forbidden, (await Check(host, "/_p/launch.html")).Status);
        Assert.Equal(ContentAccessStatus.Forbidden, (await Check(host, "/_p/launch.html?t=" + TokenFor(Off))).Status);
        Assert.Equal(ContentAccessStatus.Allowed, (await Check(host, "/_p/launch.html?t=" + TokenFor(Live))).Status);
        Assert.Equal(ContentAccessStatus.Allowed, (await Check(host, "/_p/launch.html?sco=1&t=" + TokenFor(Live))).Status);
    }
}
