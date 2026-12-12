using System.Net;

namespace Kursvia.Content.Tests;

/// <summary>
/// content-serving.md against the real nginx: CNT-001..004, CNT-006..010, CNT-013. CNT-009's hardening is how the
/// fixture runs the container (read-only root, no capabilities, no-new-privileges, read-only content).
/// </summary>
[Trait("Category", "Docker")]
public sealed class ContentServerTests(ContentServerFixture server) : IClassFixture<ContentServerFixture>
{
    private const string Live = ContentServerFixture.Live + "." + ContentServerFixture.Domain;

    private static string? Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var v) ? string.Join(",", v)
        : r.Content.Headers.TryGetValues(name, out var c) ? string.Join(",", c) : null;

    [Fact]
    public async Task A_live_labels_page_is_served_with_its_frame_ancestors_and_csp()
    {
        var response = await server.GetAsync(Live, "/index.html");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var csp = Header(response, "Content-Security-Policy")!;
        // 'self': the course page's parent is the player on the same origin (found in a browser check).
        Assert.Contains("frame-ancestors 'self' https://app.kursvia.test https://lms.example.edu;", csp, StringComparison.Ordinal);
        Assert.Contains("connect-src 'self' https://app.kursvia.test;", csp, StringComparison.Ordinal);
        Assert.Contains("form-action 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("base-uri 'self'", csp, StringComparison.Ordinal);
        Assert.Equal("text/html; charset=utf-8", Header(response, "Content-Type"));
    }

    [Theory]
    [InlineData("/index.html")]
    [InlineData("/story/user.js")]
    [InlineData("/does-not-exist.css")]
    public async Task Every_response_carries_the_safety_headers_and_no_cookie(string path)
    {
        var response = await server.GetAsync(Live, path);

        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Contains("camera=()", Header(response, "Permissions-Policy"), StringComparison.Ordinal);
        Assert.Null(Header(response, "Set-Cookie"));
        Assert.Null(Header(response, "Server") is { } s && s.Contains('/', StringComparison.Ordinal) ? s : null);
    }

    [Fact]
    public async Task Assets_are_served_with_their_fixed_types_without_asking_the_app()
    {
        var js = await server.GetAsync(Live, "/story/user.js");
        var vtt = await server.GetAsync(Live, "/captions.vtt");

        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
        Assert.StartsWith("text/javascript", Header(js, "Content-Type"), StringComparison.Ordinal);
        Assert.StartsWith("text/vtt", Header(vtt, "Content-Type"), StringComparison.Ordinal);
        Assert.Null(Header(js, "Content-Security-Policy"));
    }

    [Theory]
    [InlineData("/shell.php")]
    [InlineData("/")]
    [InlineData("/story/")]
    [InlineData("/story")]
    [InlineData("/../../etc/passwd")]
    [InlineData("/%2e%2e/%2e%2e/etc/passwd")]
    public async Task Other_extensions_directories_and_traversal_are_404(string path)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await server.GetAsync(Live, path)).StatusCode);
    }

    [Theory]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzz." + ContentServerFixture.Domain, "/index.html")]
    [InlineData(ContentServerFixture.Live + ".kursvia.test", "/index.html")]
    [InlineData(ContentServerFixture.Live + "." + ContentServerFixture.Domain + ".evil.example", "/index.html")]
    [InlineData(ContentServerFixture.Domain, "/index.html")]
    [InlineData("not-a-label." + ContentServerFixture.Domain, "/index.html")]
    public async Task Hosts_that_are_not_a_live_label_are_404(string host, string path)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await server.GetAsync(host, path)).StatusCode);
    }

    [Fact]
    public async Task A_disabled_labels_page_is_410_and_its_files_404()
    {
        var host = ContentServerFixture.Disabled + "." + ContentServerFixture.Domain;
        Directory.CreateDirectory(Path.Combine(server.ContentRoot, ContentServerFixture.Disabled));
        await File.WriteAllTextAsync(Path.Combine(server.ContentRoot, ContentServerFixture.Disabled, "index.html"), "old", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Gone, (await server.GetAsync(host, "/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await server.GetAsync(host, "/story/user.js")).StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("OPTIONS")]
    public async Task Only_get_and_head_are_allowed(string method)
    {
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await server.GetAsync(Live, "/index.html", new HttpMethod(method))).StatusCode);
    }

    [Fact]
    public async Task Head_works()
    {
        Assert.Equal(HttpStatusCode.OK, (await server.GetAsync(Live, "/index.html", HttpMethod.Head)).StatusCode);
    }

    [Theory]
    [InlineData("document", HttpStatusCode.Forbidden)]
    [InlineData("script", HttpStatusCode.Forbidden)]
    [InlineData("iframe", HttpStatusCode.OK)]
    [InlineData("frame", HttpStatusCode.OK)]
    public async Task Pages_load_only_inside_a_frame(string destination, HttpStatusCode expected)
    {
        var response = await server.GetAsync(Live, "/index.html", configure: r => r.Headers.Add("Sec-Fetch-Dest", destination));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task The_apps_check_never_receives_the_visitors_cookies()
    {
        await server.GetAsync(Live, "/index.html", configure: r => r.Headers.Add("Cookie", "session=secret"));

        Assert.False(server.AuthSawCookie);
    }

    [Fact]
    public async Task The_player_page_needs_a_valid_token_and_its_script_is_shared()
    {
        var without = await server.GetAsync(Live, "/_p/launch.html");
        var with = await server.GetAsync(Live, "/_p/launch.html?t=" + ContentServerFixture.GoodToken);
        var script = await server.GetAsync(ContentServerFixture.OtherLive + "." + ContentServerFixture.Domain, "/_p/player.js");

        Assert.Equal(HttpStatusCode.Forbidden, without.StatusCode);
        Assert.Equal(HttpStatusCode.OK, with.StatusCode);
        Assert.Contains("Player", await with.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
    }

    [Fact]
    public async Task One_labels_host_never_serves_another_labels_files()
    {
        var response = await server.GetAsync(ContentServerFixture.OtherLive + "." + ContentServerFixture.Domain, "/story/user.js");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
