using Kursvia.Core.Launch;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Tests.Launch;

/// <summary>PLY-009: signed, label-bound, expiring launch tokens.</summary>
public class LaunchTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly ContentLabel Label = ContentLabel.Parse("abcdefghijklmnopqrstuvwxyz");
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    private readonly LaunchTokens _tokens = new(new LaunchSigningKey(Key));

    private static LaunchGrant Grant(DateTimeOffset? expires = null) =>
        new(Label, LaunchMode.Embed, Guid.Parse("22222222-2222-2222-2222-222222222222"), ScormVersion.Scorm12, "index_lms.html?x=1", "https://kursvia.test", null, expires ?? Now.AddHours(2));

    [Fact]
    public void A_token_round_trips_for_its_label()
    {
        var token = _tokens.Issue(Grant());

        var grant = _tokens.Verify(token, Label, Now);

        Assert.Equal(Grant(), grant);
        Assert.Matches("^[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$", token);
    }

    [Fact]
    public void A_token_for_another_label_is_refused()
    {
        var token = _tokens.Issue(Grant());

        Assert.Null(_tokens.Verify(token, ContentLabel.Parse("zzzzzzzzzzzzzzzzzzzzzzzzzz"), Now));
    }

    [Fact]
    public void An_expired_token_is_refused()
    {
        var token = _tokens.Issue(Grant(expires: Now.AddSeconds(-1)));

        Assert.Null(_tokens.Verify(token, Label, Now));
    }

    [Fact]
    public void A_token_signed_with_another_key_is_refused()
    {
        var other = new LaunchTokens(new LaunchSigningKey(Enumerable.Repeat((byte)9, 32).ToArray()));

        Assert.Null(_tokens.Verify(other.Issue(Grant()), Label, Now));
    }

    [Fact]
    public void A_tampered_payload_is_refused()
    {
        var token = _tokens.Issue(Grant());
        var parts = token.Split('.');
        var forged = _tokens.Issue(Grant(expires: Now.AddYears(5))).Split('.')[0] + "." + parts[1];

        Assert.Null(_tokens.Verify(forged, Label, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-dot")]
    [InlineData("a.b.c")]
    [InlineData("!!!.???")]
    [InlineData("eyJ9.AAAA")]
    public void Garbage_is_refused_without_throwing(string token)
    {
        Assert.Null(_tokens.Verify(token, Label, Now));
    }

    [Fact]
    public void The_payload_is_readable_json_with_text_names_for_the_player()
    {
        var payload = _tokens.Issue(Grant()).Split('.')[0].Replace('-', '+').Replace('_', '/');
        var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload + new string('=', (4 - (payload.Length % 4)) % 4)));

        Assert.Contains("\"m\":\"Embed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"v\":\"Scorm12\"", json, StringComparison.Ordinal);
        Assert.Contains("\"a\":\"https://kursvia.test\"", json, StringComparison.Ordinal);
        Assert.Contains("\"h\":\"index_lms.html?x=1\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_signing_key_must_be_at_least_32_bytes()
    {
        Assert.Throws<ArgumentException>(() => new LaunchSigningKey(new byte[31]));
    }
}
