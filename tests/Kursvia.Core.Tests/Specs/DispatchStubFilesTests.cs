namespace Kursvia.Core.Tests.Specs;

/// <summary>
/// dispatch.md checks on the stub and the player's dispatch side: DSP-003 (API discovery, exact origin, failure
/// message) and DSP-004 (the player sends only to the LMS origin in the token).
/// </summary>
public class DispatchStubFilesTests
{
    private static string Stub() => File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "dispatch", "stub.js"));

    private static string Player() => File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "content", "player", "player.js"));

    [Fact]
    public void The_stub_finds_the_lms_api_for_both_versions_including_through_the_opener()
    {
        var stub = Stub();

        Assert.Contains("'API'", stub, StringComparison.Ordinal);
        Assert.Contains("'API_1484_11'", stub, StringComparison.Ordinal);
        Assert.Contains("window.opener", stub, StringComparison.Ordinal);
    }

    [Fact]
    public void The_stub_asks_kursvia_without_cookies_and_trusts_only_the_returned_label_origin()
    {
        var stub = Stub();

        Assert.Contains("/launch'", stub, StringComparison.Ordinal);
        Assert.Contains("credentials: 'omit'", stub, StringComparison.Ordinal);
        Assert.Contains("isLabelOrigin(", stub, StringComparison.Ordinal);
        Assert.Contains("new window.CrossFrameLMS(api, launch.origin)", stub, StringComparison.Ordinal);
        Assert.DoesNotContain("CrossFrameLMS(api, '*')", stub, StringComparison.Ordinal);
    }

    [Fact]
    public void The_stub_explains_failures_instead_of_leaving_a_blank_frame()
    {
        Assert.Contains("This course is hosted by Kursvia and could not be reached.", Stub(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_player_relays_only_to_the_lms_origin_from_the_token()
    {
        Assert.Contains("new window.CrossFrameAPI(grant.p || '*', window.parent)", Player(), StringComparison.Ordinal);
    }
}
