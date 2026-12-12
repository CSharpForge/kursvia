using System.Net;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Kursvia.Content.Tests;

/// <summary>
/// The real content nginx (deploy/content) hardened as in production, serving a temporary content root, with a stand-in
/// for the app's content-auth endpoint running in the test process.
/// </summary>
public sealed class ContentServerFixture : IAsyncLifetime
{
    public const string Domain = "content.kursvia.test";
    public const string Live = "aaaaaaaaaaaaaaaaaaaaaaaaaa";
    public const string Disabled = "bbbbbbbbbbbbbbbbbbbbbbbbbb";
    public const string OtherLive = "cccccccccccccccccccccccccc";
    public const string GoodToken = "good-token";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "kursvia-content-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _auth;
    private IContainer? _nginx;

    public HttpClient Client { get; } = new();

    public Uri BaseAddress { get; private set; } = new("http://localhost");

    /// <summary>Did a request reach content-auth carrying a Cookie header (it must not, CNT-004)?</summary>
    public bool AuthSawCookie { get; private set; }

    public string ContentRoot => Path.Combine(_root, "content");

    public string PlayerRoot => Path.Combine(_root, "player");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(ContentRoot, Live, "story"));
        Directory.CreateDirectory(Path.Combine(ContentRoot, OtherLive));
        Directory.CreateDirectory(PlayerRoot);
        await File.WriteAllTextAsync(Path.Combine(ContentRoot, Live, "index.html"), "<!doctype html><title>Lesson</title>");
        await File.WriteAllTextAsync(Path.Combine(ContentRoot, Live, "story", "user.js"), "var a = 1;");
        await File.WriteAllTextAsync(Path.Combine(ContentRoot, Live, "story", "style.css"), "body{}");
        await File.WriteAllTextAsync(Path.Combine(ContentRoot, Live, "shell.php"), "<?php echo 1;");
        await File.WriteAllTextAsync(Path.Combine(ContentRoot, Live, "captions.vtt"), "WEBVTT");
        await File.WriteAllTextAsync(Path.Combine(ContentRoot, OtherLive, "index.html"), "<!doctype html><title>Other</title>");
        await File.WriteAllTextAsync(Path.Combine(PlayerRoot, "launch.html"), "<!doctype html><title>Player</title>");
        await File.WriteAllTextAsync(Path.Combine(PlayerRoot, "player.js"), "var p = 1;");

        var port = await StartAuthAsync();
        await TestcontainersSettings.ExposeHostPortsAsync((ushort)port);

        var templates = Path.Combine(RepoRoot(), "deploy", "content", "templates");
        _nginx = new ContainerBuilder("nginxinc/nginx-unprivileged:1.30-alpine")
            .WithBindMount(templates, "/etc/nginx/templates", AccessMode.ReadOnly)
            .WithBindMount(ContentRoot, "/srv/content", AccessMode.ReadOnly)
            .WithBindMount(PlayerRoot, "/usr/share/kursvia/_p", AccessMode.ReadOnly)
            .WithEnvironment("CONTENT_DOMAIN", Domain)
            .WithEnvironment("APP_ORIGIN", "https://app.kursvia.test")
            .WithEnvironment("AUTH_URL", $"http://host.testcontainers.internal:{port}/internal/content-auth")
            .WithCreateParameterModifier(p =>
            {
                p.HostConfig ??= new Docker.DotNet.Models.HostConfig();
                p.HostConfig.ReadonlyRootfs = true;

                // The image runs as nginx (uid 101): its writable scratch must belong to it, as in docker-compose.yml.
                p.HostConfig.Tmpfs = new Dictionary<string, string>
                {
                    ["/tmp"] = "uid=101,gid=101,mode=0700",
                    ["/etc/nginx/conf.d"] = "uid=101,gid=101,mode=0700",
                };
                p.HostConfig.CapDrop = ["ALL"];
                p.HostConfig.SecurityOpt = ["no-new-privileges:true"];
            })
            .WithPortBinding(8080, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                r => r.ForPort(8080).ForStatusCode(HttpStatusCode.NotFound),
                o => o.WithTimeout(TimeSpan.FromMinutes(1))))
            .Build();
        await _nginx.StartAsync();
        BaseAddress = new Uri($"http://{_nginx.Hostname}:{_nginx.GetMappedPublicPort(8080)}");
    }

    public async Task<HttpResponseMessage> GetAsync(string host, string path, HttpMethod? method = null, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, new Uri(BaseAddress, path));
        request.Headers.Host = host;
        configure?.Invoke(request);
        return await Client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        if (_nginx is not null)
        {
            await _nginx.DisposeAsync();
        }

        if (_auth is not null)
        {
            await _auth.DisposeAsync();
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task<int> StartAuthAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://0.0.0.0:0");
        _auth = builder.Build();
        _auth.MapGet("/internal/content-auth", (HttpContext c) =>
        {
            AuthSawCookie |= c.Request.Headers.ContainsKey("Cookie");
            var host = c.Request.Headers["X-Original-Host"].ToString();
            var uri = c.Request.Headers["X-Original-URI"].ToString();
            var label = host.Split('.')[0];

            if (uri.StartsWith("/_p/launch.html", StringComparison.Ordinal) && !uri.Contains("t=" + GoodToken, StringComparison.Ordinal))
            {
                return Deny(c, "403");
            }

            if (label is Live or OtherLive)
            {
                c.Response.Headers["X-Frame-Ancestors"] = "https://app.kursvia.test https://lms.example.edu";
                return Results.NoContent();
            }

            return Deny(c, label == Disabled ? "410" : "404");
        });
        await _auth.StartAsync();
        return new Uri(_auth.Urls.First()).Port;
    }

    private static IResult Deny(HttpContext c, string status)
    {
        c.Response.Headers["X-Content-Status"] = status;
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kursvia.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
