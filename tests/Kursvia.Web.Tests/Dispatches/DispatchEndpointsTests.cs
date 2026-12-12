using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Kursvia.Web.Tests.Dispatches;

/// <summary>DSP-001, DSP-002, DSP-004 through the real app and SQL Server.</summary>
[Trait("Category", "Docker")]
public sealed class DispatchEndpointsTests(KursviaFactory app) : IClassFixture<KursviaFactory>
{
    private const string Lms = "https://lms.example.edu";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct)).RootElement;

    private async Task<(HttpClient Owner, Guid PackageId, ContentLabel Label)> LivePackageAsync()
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
        version.Publish(label, ScormVersion.Scorm2004Edition4, "index.html", 10, DateTimeOffset.UtcNow);
        package.MakeLive(version.Id);
        store.Add(package);
        store.Add(version);
        await store.SaveChangesAsync(Ct);
        return (app.ClientFor(owner), package.Id, label);
    }

    private async Task<HttpResponseMessage> LaunchAsync(Guid dispatchId, string? origin = Lms)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/dispatches/{dispatchId}/launch", UriKind.Relative));
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return await app.ClientFor(null).SendAsync(request, Ct);
    }

    [Fact]
    public async Task Dispatches_are_managed_by_their_owner_only()
    {
        var (owner, packageId, _) = await LivePackageAsync();

        var created = await owner.PostAsJsonAsync($"/api/packages/{packageId}/dispatches", new { name = "Moodle", enabled = true }, Ct);
        var id = (await Json(created)).GetProperty("id").GetGuid();
        var stranger = app.ClientFor(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/packages/{packageId}/dispatches", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/dispatches/{id}/package.zip", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/dispatches/{id}", new { launchCap = 0, enabled = true }, Ct)).StatusCode);
        var off = await owner.PutAsJsonAsync($"/api/dispatches/{id}", new { name = "Moodle", enabled = false }, Ct);
        Assert.False((await Json(off)).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(new Uri($"/api/dispatches/{id}", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task The_owner_downloads_a_scorm_2004_dispatch_zip()
    {
        var (owner, packageId, _) = await LivePackageAsync();
        var id = (await Json(await owner.PostAsJsonAsync($"/api/packages/{packageId}/dispatches", new { enabled = true }, Ct))).GetProperty("id").GetGuid();

        var response = await owner.GetAsync(new Uri($"/api/dispatches/{id}/package.zip", UriKind.Relative), Ct);
        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));

        Assert.Equal("application/zip", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("kursvia-dispatch-forklift-basics.zip", response.Content.Headers.ContentDisposition!.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName);
        Assert.Equal(["cross-frame-lms.min.js", "imsmanifest.xml", "index.html", "stub.js"], archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_launch_answers_any_origin_with_the_player_and_its_label_origin()
    {
        var (owner, packageId, label) = await LivePackageAsync();
        var id = (await Json(await owner.PostAsJsonAsync($"/api/packages/{packageId}/dispatches", new { enabled = true }, Ct))).GetProperty("id").GetGuid();

        var response = await LaunchAsync(id);
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal($"https://{label}.content.kursvia.test", body.GetProperty("origin").GetString());
        Assert.StartsWith(body.GetProperty("origin").GetString() + "/_p/launch.html?t=", body.GetProperty("url").GetString(), StringComparison.Ordinal);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refused_launches_say_why_with_the_right_status()
    {
        var (owner, packageId, _) = await LivePackageAsync();
        var off = (await Json(await owner.PostAsJsonAsync($"/api/packages/{packageId}/dispatches", new { enabled = false }, Ct))).GetProperty("id").GetGuid();
        var limited = (await Json(await owner.PostAsJsonAsync($"/api/packages/{packageId}/dispatches", new { enabled = true, allowedOrigins = new[] { Lms } }, Ct))).GetProperty("id").GetGuid();

        var switchedOff = await LaunchAsync(off);
        var otherSite = await LaunchAsync(limited, "https://other.example");
        var unknown = await LaunchAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, switchedOff.StatusCode);
        Assert.Contains("switched off", (await Json(switchedOff)).GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, otherSite.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("*", switchedOff.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(HttpStatusCode.OK, (await LaunchAsync(limited)).StatusCode);
    }
}
