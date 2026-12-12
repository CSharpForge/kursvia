using System.Text;
using Kursvia.Core.Packages;
using Kursvia.Core.Pipeline;
using Kursvia.Core.Pipeline.Steps;
using Kursvia.Infrastructure.Packages;
using Kursvia.Infrastructure.Scorm;
using Kursvia.Infrastructure.Tests.Packages;
using Kursvia.Infrastructure.Tests.Scanning;
using Kursvia.Infrastructure.Tests.Scorm;

namespace Kursvia.Infrastructure.Tests.Pipeline;

/// <summary>
/// The real steps in the real order against the official ClamAV image: a good package passes with its manifest read,
/// and malware or a program file stops it at the right check (PIP-001, PIP-002, PIP-007, PIP-008, PIP-011).
/// </summary>
[Trait("Category", "Docker")]
public sealed class PipelineEndToEndTests(ClamAvContainerFixture clamav) : IClassFixture<ClamAvContainerFixture>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private PackagePipeline Pipeline()
    {
        var scanner = clamav.Scanner();
        return new PackagePipeline([
            new ArchiveScanStep(scanner),
            new ExtractionStep(new SafeZipExtractor()),
            new FileScanStep(scanner),
            new FileTypeStep(new FileTypePolicy()),
            new ManifestStep(new ManifestReader([new Scorm12Handler(), new Scorm2004Handler()])),
        ]);
    }

    private static ZipBuilder Scorm12Package() => new ZipBuilder()
        .Add("imsmanifest.xml", Manifests.Scorm12)
        .Add("index_lms.html", "<!doctype html><title>Forklift basics</title>")
        .Add("story_content/user.js", "var player = GetPlayer();");

    private async Task<(PipelineResult Result, PipelineContext Context)> Run(ZipBuilder zip, PipelineLimits? limits = null)
    {
        var archive = zip.WriteTo(Path.Combine(_root, "quarantine"));
        var context = new PipelineContext(Guid.NewGuid(), archive, Path.Combine(_root, "work"), limits ?? PipelineLimits.Default);
        return (await Pipeline().RunAsync(context, TestContext.Current.CancellationToken), context);
    }

    [Fact]
    public async Task A_good_package_passes_every_check_and_its_manifest_is_read()
    {
        var (result, context) = await Run(Scorm12Package());

        var passed = Assert.IsType<PipelineResult.Passed>(result);
        Assert.Equal(["archive scan", "safe unpack", "file scan", "web files only", "manifest"], passed.Steps);
        Assert.Equal(ScormVersion.Scorm12, context.Manifest!.Version);
        Assert.Equal(3, context.Files.Count);
    }

    [Fact]
    public async Task Malware_is_stopped_by_the_archive_scan()
    {
        var (result, _) = await Run(Scorm12Package().Add("story_content/notes.txt", ClamAvContainerTests.Eicar));

        var rejected = Assert.IsType<PipelineResult.Rejected>(result);
        Assert.Equal("archive scan", rejected.Step);
    }

    [Fact]
    public async Task Malware_in_an_archive_too_big_to_scan_whole_is_stopped_by_the_file_scan()
    {
        // Random padding keeps the archive bigger than any single file, so the limit can sit between the two.
        var padding = new byte[4_000];
        new Random(3).NextBytes(padding);
        var zip = Scorm12Package().Add("story_content/notes.txt", Encoding.ASCII.GetBytes(ClamAvContainerTests.Eicar)).Add("media/noise.txt", padding);
        var probe = zip.WriteTo(Path.Combine(_root, "probe"));
        var archiveBytes = new FileInfo(probe).Length;
        var limit = archiveBytes - 1;
        Assert.True(limit >= padding.Length, "The test needs an archive larger than its largest file.");

        var (result, _) = await Run(zip, PipelineLimits.Default with { MaxFileBytes = limit });

        var rejected = Assert.IsType<PipelineResult.Rejected>(result);
        Assert.Equal("file scan", rejected.Step);
        Assert.Contains("story_content/notes.txt", rejected.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_file_is_stopped_by_the_file_rules()
    {
        var (result, _) = await Run(Scorm12Package().Add("media/intro.exe", [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00]));

        var rejected = Assert.IsType<PipelineResult.Rejected>(result);
        Assert.Equal("web files only", rejected.Step);
        Assert.Contains("media/intro.exe", rejected.Reason, StringComparison.Ordinal);
    }
}
