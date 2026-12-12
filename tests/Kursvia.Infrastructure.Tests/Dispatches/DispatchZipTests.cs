using System.IO.Compression;
using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;
using Kursvia.Core.Abstractions;
using Kursvia.Infrastructure.Dispatches;
using Kursvia.Infrastructure.Scorm;

namespace Kursvia.Infrastructure.Tests.Dispatches;

/// <summary>DSP-002: the real stub files go into the zip, and Kursvia's own manifest reader accepts every version.</summary>
public sealed class DispatchZipTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kursvia.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine([dir!.FullName, .. parts]);
    }

    [Fact]
    public void The_embedded_assets_are_the_repositorys_stub_and_scorm_again_file()
    {
        var assets = new EmbeddedDispatchAssets();

        Assert.Equal(File.ReadAllBytes(RepoFile("deploy", "dispatch", "stub.js")), assets.StubScript);
        Assert.Equal(File.ReadAllBytes(RepoFile("deploy", "content", "player", "vendor", "scorm-again", "cross-frame-lms.min.js")), assets.CrossFrameLms);
    }

    [Theory]
    [InlineData(ScormVersion.Scorm12)]
    [InlineData(ScormVersion.Scorm2004Edition2)]
    [InlineData(ScormVersion.Scorm2004Edition3)]
    [InlineData(ScormVersion.Scorm2004Edition4)]
    public void Kursvias_own_reader_accepts_the_zip_as_the_same_version(ScormVersion scorm)
    {
        var options = new EmbedOptions("https://kursvia.test", "content.kursvia.test", "https", TimeSpan.FromHours(2), TimeSpan.FromHours(12));
        var bytes = DispatchPackage.Build(Guid.NewGuid(), "Fire & safety <basics>", scorm, options, new EmbeddedDispatchAssets());
        using (var archive = new ZipArchive(new MemoryStream(bytes)))
        {
            archive.ExtractToDirectory(_dir);
        }

        var files = Directory.EnumerateFiles(_dir).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal)!;
        var result = new ManifestReader([new Scorm12Handler(), new Scorm2004Handler()]).Read(_dir, files!);

        var manifest = Assert.IsType<ManifestReadResult.Read>(result).Manifest;
        Assert.Equal(scorm, manifest.Version);
        Assert.Equal("Fire & safety <basics>", manifest.Title);
        Assert.Equal("index.html", Assert.Single(manifest.Scos).LaunchHref);
    }
}
