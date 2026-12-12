using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Tests.Embeds;

/// <summary>EMB-001 (allowed sites), EMB-004 (learner values) and EMB-008 (what an attempt records).</summary>
public class EmbedRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("https://lms.example.edu", "https://lms.example.edu")]
    [InlineData("https://LMS.Example.edu/", "https://lms.example.edu")]
    [InlineData("https://intranet.example.com:8443", "https://intranet.example.com:8443")]
    [InlineData("https://example.com:443", "https://example.com")]
    [InlineData("http://localhost:3000", "http://localhost:3000")]
    [InlineData("https://xn--bcher-kva.example", "https://xn--bcher-kva.example")]
    public void Origins_are_accepted_and_normalised(string given, string expected)
    {
        Assert.Equal([expected], AllowedSites.Parse([given]).Origins);
    }

    [Theory]
    [InlineData("http://lms.example.edu")]
    [InlineData("https://lms.example.edu/courses")]
    [InlineData("https://*.example.edu")]
    [InlineData("*")]
    [InlineData("lms.example.edu")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pass@lms.example.edu")]
    [InlineData("https://lms.example.edu?x=1")]
    [InlineData("https://lms.example.edu#x")]
    [InlineData("https://lms example.edu")]
    [InlineData("https://lms.example.edu;script-src *")]
    [InlineData("")]
    public void Anything_but_a_plain_origin_is_refused(string given)
    {
        Assert.Throws<ArgumentException>(() => AllowedSites.Parse([given]));
    }

    [Fact]
    public void Between_1_and_20_distinct_sites_are_allowed()
    {
        Assert.Throws<ArgumentException>(() => AllowedSites.Parse([]));
        Assert.Throws<ArgumentException>(() => AllowedSites.Parse(Enumerable.Range(1, 21).Select(i => $"https://s{i}.example").ToList()));
        Assert.Equal(2, AllowedSites.Parse(["https://a.example", "https://A.example/", "https://b.example"]).Origins.Count);
    }

    [Fact]
    public void An_embed_keeps_its_sites_and_counts_launches()
    {
        var embed = Embed.Create(Guid.NewGuid(), Guid.NewGuid(), "  Intranet  ", AllowedSites.Parse(["https://intranet.example.com"]), Now);

        embed.RecordLaunch();
        embed.RecordLaunch();
        embed.ChangeSites(AllowedSites.Parse(["https://a.example", "https://b.example"]));

        Assert.Equal("Intranet", embed.Name);
        Assert.Equal(2, embed.LaunchCount);
        Assert.Equal(["https://a.example", "https://b.example"], embed.AllowedSites.Origins);
    }

    [Theory]
    [InlineData("employee-4711", true)]
    [InlineData("Jane Doe", true)]
    [InlineData("", false)]
    [InlineData("tab\there", false)]
    public void A_customer_learner_value_is_1_to_100_printable_characters(string value, bool valid)
    {
        Assert.Equal(valid, LearnerKey.TryFromCustomer(value, out _));
        Assert.False(LearnerKey.TryFromCustomer(new string('x', 101), out _));
    }

    [Theory]
    [InlineData("AbCdEfGh12345678", true)]
    [InlineData("abc_def-ghi_jkl-mno_pqr", true)]
    [InlineData("short", false)]
    [InlineData("has spaces in it ok", false)]
    [InlineData("../../../etc/passwd!", false)]
    public void An_anonymous_learner_id_is_16_to_64_url_safe_characters(string value, bool valid)
    {
        Assert.Equal(valid, LearnerKey.TryFromAnonymous(value, out _));
    }

    [Fact]
    public void Customer_and_anonymous_learners_never_collide()
    {
        LearnerKey.TryFromCustomer("AbCdEfGh12345678", out var customer);
        LearnerKey.TryFromAnonymous("AbCdEfGh12345678", out var anonymous);

        Assert.NotEqual(customer, anonymous);
    }

    [Fact]
    public void A_scorm_12_commit_gives_status_and_score()
    {
        var attempt = Attempt.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "a:AbCdEfGh12345678", Now);

        attempt.Record("""{"cmi":{"core":{"lesson_status":"passed","score":{"raw":"87","max":"100"},"lesson_location":"p4"},"suspend_data":"abc"}}""", ScormVersion.Scorm12, Now.AddMinutes(5));

        Assert.Equal("completed", attempt.Completion);
        Assert.Equal("passed", attempt.Success);
        Assert.Equal(87m, attempt.Score);
        Assert.Equal(Now.AddMinutes(5), attempt.UpdatedAt);
        Assert.Contains("suspend_data", attempt.CmiJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("completed", "completed", "unknown")]
    [InlineData("failed", "completed", "failed")]
    [InlineData("incomplete", "incomplete", "unknown")]
    [InlineData("browsed", "incomplete", "unknown")]
    [InlineData("not attempted", "not attempted", "unknown")]
    public void Scorm_12_lesson_status_splits_into_completion_and_success(string lessonStatus, string completion, string success)
    {
        var attempt = Attempt.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "a:AbCdEfGh12345678", Now);

        attempt.Record("{\"cmi\":{\"core\":{\"lesson_status\":\"" + lessonStatus + "\"}}}", ScormVersion.Scorm12, Now);

        Assert.Equal(completion, attempt.Completion);
        Assert.Equal(success, attempt.Success);
    }

    [Fact]
    public void A_scorm_2004_commit_gives_completion_success_and_score()
    {
        var attempt = Attempt.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "u:employee-4711", Now);

        attempt.Record("""{"cmi":{"completion_status":"completed","success_status":"failed","score":{"raw":"42.5","scaled":"0.425"}}}""", ScormVersion.Scorm2004Edition4, Now);

        Assert.Equal("completed", attempt.Completion);
        Assert.Equal("failed", attempt.Success);
        Assert.Equal(42.5m, attempt.Score);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"nocmi\":1}")]
    public void A_commit_that_is_not_cmi_json_is_refused(string body)
    {
        var attempt = Attempt.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "a:AbCdEfGh12345678", Now);

        Assert.Throws<ArgumentException>(() => attempt.Record(body, ScormVersion.Scorm12, Now));
    }
}
