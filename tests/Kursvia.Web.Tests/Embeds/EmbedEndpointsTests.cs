using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Kursvia.Web.Tests.Embeds;

/// <summary>
/// EMB-001..008 through the real app and SQL Server: owner-only management, the public launch URL, cross-origin
/// tracking from the label origin only, resume, results and CSV.
/// </summary>
[Trait("Category", "Docker")]
public sealed class EmbedEndpointsTests(KursviaFactory app) : IClassFixture<KursviaFactory>
{
    private const string ContentDomain = "content.kursvia.test";
    private const string AnonId = "AbCdEfGh12345678";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(Guid Owner, Guid PackageId, ContentLabel Label)> LivePackageAsync()
    {
        var owner = Guid.NewGuid();
        using var scope = app.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<EfPackageStore>();
        var package = Package.Create(Guid.NewGuid(), owner, "Forklift basics", DateTimeOffset.UtcNow);
        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, DateTimeOffset.UtcNow);
        version.RecordChunk(0, 4);
        version.MarkQueued(DateTimeOffset.UtcNow);
        version.StartProcessing();
        var label = ContentLabel.New(new Infrastructure.SystemSecureRandom());
        version.Publish(label, ScormVersion.Scorm12, "story/index_lms.html", 10, DateTimeOffset.UtcNow);
        package.MakeLive(version.Id);
        store.Add(package);
        store.Add(version);
        await store.SaveChangesAsync(Ct);
        return (owner, package.Id, label);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct)).RootElement;

    private async Task<(HttpClient Owner, Guid EmbedId, ContentLabel Label)> EmbedAsync(params string[] sites)
    {
        var (owner, packageId, label) = await LivePackageAsync();
        var client = app.ClientFor(owner);
        var response = await client.PostAsJsonAsync($"/api/packages/{packageId}/embeds", new { name = "Intranet", allowedSites = sites.Length == 0 ? ["https://intranet.example.com"] : sites }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (client, (await Json(response)).GetProperty("id").GetGuid(), label);
    }

    private async Task<string> LaunchTokenAsync(Guid embedId, string query = "")
    {
        var response = await app.ClientFor(null).GetAsync(new Uri($"/e/{embedId}{query}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return Uri.UnescapeDataString(response.Headers.Location!.Query.Split("t=")[1]);
    }

    private static HttpRequestMessage Tracking(HttpMethod method, Guid embedId, string token, ContentLabel label, string? body = null, string? origin = null)
    {
        var request = new HttpRequestMessage(method, new Uri($"/api/tracking/{embedId}?t={Uri.EscapeDataString(token)}&learner={AnonId}", UriKind.Relative));
        request.Headers.Add("Origin", origin ?? $"https://{label}.{ContentDomain}");
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "text/plain");
        }

        return request;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request) => await app.ClientFor(null).SendAsync(request, Ct);

    [Fact]
    public async Task Creating_and_listing_embeds_is_for_the_owner_only()
    {
        var (owner, packageId, _) = await LivePackageAsync();
        var client = app.ClientFor(owner);

        var created = await client.PostAsJsonAsync($"/api/packages/{packageId}/embeds", new { name = "Intranet", allowedSites = new[] { "https://intranet.example.com" } }, Ct);
        var body = await Json(created);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Contains("<iframe src=\"https://app.kursvia.test/e/", body.GetProperty("snippet").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, (await Json(await client.GetAsync(new Uri($"/api/packages/{packageId}/embeds", UriKind.Relative), Ct))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await app.ClientFor(Guid.NewGuid()).GetAsync(new Uri($"/api/packages/{packageId}/embeds", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.ClientFor(null).GetAsync(new Uri($"/api/packages/{packageId}/embeds", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/packages/{packageId}/embeds", new { allowedSites = new[] { "http://evil.example" } }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Changing_and_deleting_are_for_the_owner_only()
    {
        var (owner, embedId, _) = await EmbedAsync();
        var stranger = app.ClientFor(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync($"/api/embeds/{embedId}", new { allowedSites = new[] { "https://a.example" } }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/embeds/{embedId}", UriKind.Relative), Ct)).StatusCode);
        var changed = await owner.PutAsJsonAsync($"/api/embeds/{embedId}", new { name = "LMS", allowedSites = new[] { "https://lms.example.edu" } }, Ct);
        Assert.Equal("https://lms.example.edu", (await Json(changed)).GetProperty("allowedSites")[0].GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(new Uri($"/api/embeds/{embedId}", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task The_launch_url_redirects_to_the_labels_player_without_caching()
    {
        var (_, embedId, label) = await EmbedAsync();

        var response = await app.ClientFor(null).GetAsync(new Uri($"/e/{embedId}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith($"https://{label}.{ContentDomain}/_p/launch.html?t=", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_embed_is_a_404_page_nobody_may_frame()
    {
        var response = await app.ClientFor(null).GetAsync(new Uri($"/e/{Guid.NewGuid()}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("This course is not available", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bad_learner_value_is_400_and_still_frameable_by_the_allowed_site()
    {
        var (_, embedId, _) = await EmbedAsync("https://lms.example.edu");

        var response = await app.ClientFor(null).GetAsync(new Uri($"/e/{embedId}?learner=bad%0Avalue", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("frame-ancestors https://lms.example.edu", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tracking_answers_preflights_for_label_origins_only()
    {
        var (_, embedId, label) = await EmbedAsync();
        var token = await LaunchTokenAsync(embedId);

        var preflight = Tracking(HttpMethod.Options, embedId, token, label);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type");
        var allowed = await Send(preflight);
        var evil = Tracking(HttpMethod.Options, embedId, token, label, origin: "https://evil.example");
        evil.Headers.Add("Access-Control-Request-Method", "POST");
        var refused = await Send(evil);

        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal($"https://{label}.{ContentDomain}", allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("content-type", allowed.Headers.GetValues("Access-Control-Allow-Headers").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.False(refused.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task A_commit_is_saved_resumed_and_counted_in_the_results()
    {
        var (owner, embedId, label) = await EmbedAsync();
        var token = await LaunchTokenAsync(embedId);
        const string cmi = """{"cmi":{"core":{"lesson_status":"passed","lesson_location":"p7","score":{"raw":"91"}},"suspend_data":"s=7"}}""";

        var commit = await Send(Tracking(HttpMethod.Post, embedId, token, label, cmi));
        var load = await Send(Tracking(HttpMethod.Get, embedId, token, label));
        var results = await Json(await owner.GetAsync(new Uri($"/api/embeds/{embedId}/results", UriKind.Relative), Ct));
        var csv = await owner.GetAsync(new Uri($"/api/embeds/{embedId}/results.csv", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        Assert.Equal("""{"result":true,"errorCode":0}""", await commit.Content.ReadAsStringAsync(Ct));
        Assert.Equal($"https://{label}.{ContentDomain}", commit.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(cmi, await load.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1, results.GetProperty("launches").GetInt32());
        Assert.Equal(1, results.GetProperty("passed").GetInt32());
        Assert.Equal(91m, results.GetProperty("averageScore").GetDecimal());
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains("anonymous AbCdEf,completed,passed,91,", await csv.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ClientFor(Guid.NewGuid()).GetAsync(new Uri($"/api/embeds/{embedId}/results", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Commits_from_another_origin_with_a_bad_token_or_too_big_are_refused()
    {
        var (_, embedId, label) = await EmbedAsync();
        var token = await LaunchTokenAsync(embedId);
        const string cmi = """{"cmi":{"core":{}}}""";

        var otherOrigin = await Send(Tracking(HttpMethod.Post, embedId, token, label, cmi, origin: "https://evil.example"));
        var badToken = await Send(Tracking(HttpMethod.Post, embedId, "forged.token", label, cmi));
        var tooBig = await Send(Tracking(HttpMethod.Post, embedId, token, label, "{\"cmi\":{\"suspend_data\":\"" + new string('x', 140_000) + "\"}}"));
        var notCmi = await Send(Tracking(HttpMethod.Post, embedId, token, label, "not json"));

        Assert.Equal(HttpStatusCode.Forbidden, otherOrigin.StatusCode);
        Assert.False(otherOrigin.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal(HttpStatusCode.Forbidden, badToken.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notCmi.StatusCode);
        Assert.Equal("""{"result":false,"errorCode":101}""", await notCmi.Content.ReadAsStringAsync(Ct));
    }
}
