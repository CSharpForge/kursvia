using System.Net;
using Kursvia.Core.Launch;
using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Kursvia.Web.Tests.Content;

/// <summary>CNT-011 and CNT-012 through the real app: internal port only, never via a proxy, answers nginx can act on.</summary>
[Trait("Category", "Docker")]
public sealed class ContentAuthEndpointTests(KursviaFactory app) : IClassFixture<KursviaFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ContentLabel> PublishedAsync(bool disabled = false)
    {
        using var scope = app.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<EfPackageStore>();
        var package = Package.Create(Guid.NewGuid(), Guid.NewGuid(), "Course", DateTimeOffset.UtcNow);
        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, DateTimeOffset.UtcNow);
        version.RecordChunk(0, 4);
        version.MarkQueued(DateTimeOffset.UtcNow);
        version.StartProcessing();
        var label = ContentLabel.New(new Infrastructure.SystemSecureRandom());
        version.Publish(label, ScormVersion.Scorm12, "index.html", 10, DateTimeOffset.UtcNow);
        if (disabled)
        {
            version.Disable("Abuse report");
        }

        store.Add(package);
        store.Add(version);
        await store.SaveChangesAsync(Ct);
        return label;
    }

    private static HttpRequestMessage Ask(string host, string uri, int port = 8090)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"http://web:{port}/internal/content-auth"));
        request.Headers.Add("X-Original-Host", host);
        request.Headers.Add("X-Original-URI", uri);
        return request;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request) => await app.ClientFor(null).SendAsync(request, Ct);

    private static string? Header(HttpResponseMessage r, string name) => r.Headers.TryGetValues(name, out var v) ? v.Single() : null;

    [Fact]
    public async Task A_live_label_is_allowed_with_its_frame_ancestors()
    {
        var label = await PublishedAsync();

        var response = await Send(Ask($"{label}.content.kursvia.test", "/index.html"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("https://app.kursvia.test", Header(response, "X-Frame-Ancestors"));
    }

    [Fact]
    public async Task Unknown_and_disabled_labels_are_denied_with_the_status_nginx_must_send()
    {
        var disabled = await PublishedAsync(disabled: true);

        var unknown = await Send(Ask("zzzzzzzzzzzzzzzzzzzzzzzzzz.content.kursvia.test", "/index.html"));
        var gone = await Send(Ask($"{disabled}.content.kursvia.test", "/index.html"));

        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        Assert.Equal("404", Header(unknown, "X-Content-Status"));
        Assert.Equal(HttpStatusCode.Forbidden, gone.StatusCode);
        Assert.Equal("410", Header(gone, "X-Content-Status"));
    }

    [Fact]
    public async Task The_player_page_without_a_valid_token_is_403()
    {
        var label = await PublishedAsync();
        string token;
        using (var scope = app.Services.CreateScope())
        {
            token = scope.ServiceProvider.GetRequiredService<ILaunchTokens>().Issue(
                new LaunchGrant(label, LaunchMode.Embed, Guid.NewGuid(), ScormVersion.Scorm12, "index.html", "https://app.kursvia.test", null, DateTimeOffset.UtcNow.AddHours(1)));
        }

        var without = await Send(Ask($"{label}.content.kursvia.test", "/_p/launch.html"));
        var with = await Send(Ask($"{label}.content.kursvia.test", "/_p/launch.html?t=" + token));

        Assert.Equal("403", Header(without, "X-Content-Status"));
        Assert.Equal(HttpStatusCode.NoContent, with.StatusCode);
    }

    [Fact]
    public async Task The_public_port_does_not_answer()
    {
        var label = await PublishedAsync();

        var response = await Send(Ask($"{label}.content.kursvia.test", "/index.html", port: 8080));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_request_that_came_through_a_proxy_does_not_answer()
    {
        var label = await PublishedAsync();
        var request = Ask($"{label}.content.kursvia.test", "/index.html");
        request.Headers.Add("X-Forwarded-For", "203.0.113.9");

        var response = await Send(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
