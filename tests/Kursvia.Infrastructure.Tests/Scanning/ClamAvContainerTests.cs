using System.IO.Compression;
using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Kursvia.Core.Abstractions;
using Kursvia.Infrastructure.Scanning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Tests.Scanning;

/// <summary>Starts the official clamav/clamav image once for the class; signatures load in about a minute.</summary>
public sealed class ClamAvContainerFixture : IAsyncLifetime
{
    public IContainer Container { get; } = new ContainerBuilder("clamav/clamav:1.5")
        .WithPortBinding(3310, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("socket found, clamd started"))
        .Build();

    public ClamAvScanner Scanner() => new(
        Options.Create(new ClamAvOptions { Host = Container.Hostname, Port = Container.GetMappedPublicPort(3310), TimeoutMs = 30_000 }),
        NullLogger<ClamAvScanner>.Instance);

    public async ValueTask InitializeAsync() => await Container.StartAsync().ConfigureAwait(false);

    public async ValueTask DisposeAsync() => await Container.DisposeAsync().ConfigureAwait(false);
}

/// <summary>PIP-002 and PIP-007 against the real scanner, with the EICAR test file (harmless by design).</summary>
[Trait("Category", "Docker")]
public class ClamAvContainerTests(ClamAvContainerFixture clamav) : IClassFixture<ClamAvContainerFixture>
{
    // The standard EICAR anti-virus test string, split so this source file itself is not flagged.
    internal static readonly string Eicar = "X5O!P%@AP[4\\PZX54(P^)7CC)7}$" + "EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";

    [Fact]
    public async Task Eicar_is_found()
    {
        using var content = new MemoryStream(Encoding.ASCII.GetBytes(Eicar));

        var result = await clamav.Scanner().ScanAsync(content, TestContext.Current.CancellationToken);

        var infected = Assert.IsType<ScanResult.Infected>(result);
        Assert.Contains("Eicar", infected.Signature, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_ordinary_page_is_clean()
    {
        using var content = new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><title>Lesson 1</title><p>Welcome.</p>"));

        var result = await clamav.Scanner().ScanAsync(content, TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.CleanResult>(result);
    }

    [Fact]
    public async Task Eicar_deep_inside_a_zip_is_found_by_the_archive_scan()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using var page = await archive.CreateEntry("index.html").OpenAsync(TestContext.Current.CancellationToken);
            await page.WriteAsync("<!doctype html>"u8.ToArray(), TestContext.Current.CancellationToken);
            await page.DisposeAsync();
            await using var hidden = await archive.CreateEntry("story_content/media/a/b/c/note.txt").OpenAsync(TestContext.Current.CancellationToken);
            await hidden.WriteAsync(Encoding.ASCII.GetBytes(Eicar), TestContext.Current.CancellationToken);
        }

        zip.Position = 0;
        var result = await clamav.Scanner().ScanAsync(zip, TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.Infected>(result);
    }
}
