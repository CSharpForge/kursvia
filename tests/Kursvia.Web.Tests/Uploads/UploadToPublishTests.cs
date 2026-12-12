using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Kursvia.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Kursvia.Web.Tests.Uploads;

/// <summary>The web app, the real worker host, SQL Server and the official ClamAV image together.</summary>
public sealed class FullStackFixture : IAsyncLifetime
{
    private readonly IContainer _clamav = new ContainerBuilder("clamav/clamav:1.5")
        .WithPortBinding(3310, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("socket found, clamd started"))
        .Build();

    private IHost? _worker;

    public KursviaFactory Web { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_clamav.StartAsync(), Web.InitializeAsync().AsTask());
        Web.ExtraSettings["ClamAv:Host"] = _clamav.Hostname;
        Web.ExtraSettings["ClamAv:Port"] = _clamav.GetMappedPublicPort(3310).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Web.ExtraSettings["Uploads:ChunkSize"] = "65536";
        Web.ExtraSettings["Quotas:PackageBytes"] = "10000000";
        Web.ExtraSettings["Pipeline:IdleSeconds"] = "1";
        _ = Web.Server; // starts the app, which migrates the database

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(Web.Settings);
        WorkerSetup.Configure(builder);
        _worker = builder.Build();
        await _worker.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_worker is not null)
        {
            await _worker.StopAsync();
            _worker.Dispose();
        }

        await Web.DisposeAsync();
        await _clamav.DisposeAsync();
    }
}

/// <summary>
/// Upload to published, end to end: PIP-018 (the worker takes queued work), PIP-019 (published, quarantine cleared),
/// PIP-014 (rejected with reason and step, quarantine cleared).
/// </summary>
[Trait("Category", "Docker")]
public sealed class UploadToPublishTests(FullStackFixture stack) : IClassFixture<FullStackFixture>
{
    private const string Manifest = """
        <?xml version="1.0" encoding="UTF-8"?>
        <manifest identifier="forklift" version="1.0" xmlns="http://www.imsproject.org/xsd/imscp_rootv1p1p2" xmlns:adlcp="http://www.adlnet.org/xsd/adlcp_rootv1p2">
          <metadata><schema>ADL SCORM</schema><schemaversion>1.2</schemaversion></metadata>
          <organizations default="o"><organization identifier="o"><title>Forklift basics</title>
            <item identifier="i" identifierref="r"><title>Forklift basics</title></item></organization></organizations>
          <resources><resource identifier="r" type="webcontent" adlcp:scormtype="sco" href="index_lms.html"><file href="index_lms.html"/></resource></resources>
        </manifest>
        """;

    private static readonly string Eicar = "X5O!P%@AP[4\\PZX54(P^)7CC)7}$" + "EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] Package(params (string Name, string Text)[] files)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return zip.ToArray();
    }

    private async Task<(HttpClient Client, Guid Id)> UploadAsync(byte[] zip)
    {
        var client = stack.Web.ClientFor(Guid.NewGuid());
        var start = await client.PostAsJsonAsync("/api/uploads", new { title = "Forklift basics", fileName = "forklift.zip", size = zip.Length }, Ct);
        var id = JsonDocument.Parse(await start.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetGuid();

        for (int offset = 0, index = 0; offset < zip.Length; offset += 65536, index++)
        {
            var part = new ByteArrayContent(zip[offset..Math.Min(zip.Length, offset + 65536)]);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/uploads/{id}/chunks/{index}", part, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync($"/api/uploads/{id}/complete", null, Ct)).StatusCode);
        return (client, id);
    }

    private static async Task<JsonElement> WaitUntilCheckedAsync(HttpClient client, Guid id)
    {
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (DateTime.UtcNow < deadline)
        {
            var body = JsonDocument.Parse(await client.GetStringAsync(new Uri($"/api/uploads/{id}", UriKind.Relative), Ct)).RootElement;
            if (body.GetProperty("state").GetString() is "Ready" or "Rejected")
            {
                return body;
            }

            await Task.Delay(500, Ct);
        }

        throw new TimeoutException("The worker did not finish checking the upload in time.");
    }

    [Fact]
    public async Task A_good_package_is_checked_and_published_by_the_worker()
    {
        var (client, id) = await UploadAsync(Package(("imsmanifest.xml", Manifest), ("index_lms.html", "<!doctype html><title>Forklift</title>")));

        var result = await WaitUntilCheckedAsync(client, id);

        Assert.Equal("Ready", result.GetProperty("state").GetString());
        var labels = Directory.GetDirectories(Path.Combine(stack.Web.StorageRoot, "content")).Select(Path.GetFileName).Where(n => n!.Length == 26).ToList();
        Assert.Contains(labels, l => File.Exists(Path.Combine(stack.Web.StorageRoot, "content", l!, "index_lms.html")));
        Assert.False(Directory.Exists(Path.Combine(stack.Web.StorageRoot, "quarantine", id.ToString("N"))));
    }

    [Fact]
    public async Task A_package_with_malware_is_rejected_with_the_reason_and_check()
    {
        var (client, id) = await UploadAsync(Package(("imsmanifest.xml", Manifest), ("index_lms.html", "<p>hi</p>"), ("story_content/notes.txt", Eicar)));

        var result = await WaitUntilCheckedAsync(client, id);

        Assert.Equal("Rejected", result.GetProperty("state").GetString());
        Assert.Equal("archive scan", result.GetProperty("failedStep").GetString());
        Assert.Contains("virus scanner flagged", result.GetProperty("reason").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(stack.Web.StorageRoot, "quarantine", id.ToString("N"))));
    }
}
