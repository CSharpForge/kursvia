using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Testcontainers.MsSql;

namespace Kursvia.Web.Tests;

/// <summary>Signs a request in as the user id in the <c>X-Test-User</c> header; no header means signed out.</summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string Header = "X-Test-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var user))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

/// <summary>The real app against a real SQL Server (migrated at startup) and temporary storage folders.</summary>
public sealed class KursviaFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "kursvia-web-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Settings applied after the defaults below (for example a real ClamAV address).</summary>
    public Dictionary<string, string?> ExtraSettings { get; } = [];

    /// <summary>Every setting the app gets, so the worker can be started with the same ones.</summary>
    public Dictionary<string, string?> Settings
    {
        get
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Kursvia"] = _sql.GetConnectionString().Replace("Database=master", "Database=KursviaWebTests", StringComparison.Ordinal),
                ["Database:MigrateOnStartup"] = "true",
                ["Storage:QuarantineRoot"] = Path.Combine(StorageRoot, "quarantine"),
                ["Storage:WorkRoot"] = Path.Combine(StorageRoot, "work"),
                ["Content:Root"] = Path.Combine(StorageRoot, "content"),
                ["Uploads:ChunkSize"] = "4",
                ["Quotas:PackageBytes"] = "1000",
                ["Content:Domain"] = "content.kursvia.test",
                ["App:Origin"] = "https://app.kursvia.test",
                ["Internal:Port"] = "8090",
                ["Content:Scheme"] = "https",
                ["Launch:SigningKey"] = Convert.ToBase64String(new byte[32]),
                ["Mailgate:BaseAddress"] = "https://mail.kursvia.test/",
                ["Mailgate:ApiKey"] = "test-key-not-real",
            };
            foreach (var (key, value) in ExtraSettings)
            {
                settings[key] = value;
            }

            return settings;
        }
    }

    public HttpClient ClientFor(Guid? user)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (user is { } id)
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.Header, id.ToString());
        }

        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
            services.AddAuthentication(TestAuthHandler.SchemeName).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { }));
    }

    public async ValueTask InitializeAsync() => await _sql.StartAsync();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _sql.DisposeAsync();
        if (Directory.Exists(StorageRoot))
        {
            Directory.Delete(StorageRoot, recursive: true);
        }
    }
}
