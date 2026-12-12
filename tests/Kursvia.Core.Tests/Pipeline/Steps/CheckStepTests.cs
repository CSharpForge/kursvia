using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Pipeline;
using Kursvia.Core.Pipeline.Steps;
using NSubstitute;

namespace Kursvia.Core.Tests.Pipeline.Steps;

/// <summary>The extraction, file-type and manifest steps pass on what their collaborators decide (PIP-004..006, PIP-008..012).</summary>
public sealed class CheckStepTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));

    public CheckStepTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private PipelineContext Context() => new(Guid.NewGuid(), Path.Combine(_dir, "upload.zip"), _dir, PipelineLimits.Default);

    [Fact]
    public async Task Extraction_unpacks_into_the_work_directory_and_records_the_files()
    {
        var extractor = Substitute.For<IPackageExtractor>();
        var files = new[] { new PackageFile("index.html", "/x/index.html", 5) };
        extractor.ExtractAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PipelineLimits>(), Arg.Any<CancellationToken>())
            .Returns(new ExtractionResult.Extracted(files));
        var context = Context();

        var outcome = await new ExtractionStep(extractor).RunAsync(context, TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.Passed>(outcome);
        Assert.Equal(files, context.Files);
        await extractor.Received(1).ExtractAsync(context.ArchivePath, ExtractionStep.ContentDirectory(context), context.Limits, Arg.Any<CancellationToken>());
        Assert.StartsWith(_dir, ExtractionStep.ContentDirectory(context), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_extraction_rejects_with_the_extractors_reason()
    {
        var extractor = Substitute.For<IPackageExtractor>();
        extractor.ExtractAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PipelineLimits>(), Arg.Any<CancellationToken>())
            .Returns(new ExtractionResult.Refused("story_content/link is a link to another file."));

        var outcome = await new ExtractionStep(extractor).RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal("story_content/link is a link to another file.", Assert.IsType<StepOutcome.Rejected>(outcome).Reason);
    }

    [Fact]
    public async Task The_file_type_step_reads_each_files_first_bytes_and_stops_at_the_first_refusal()
    {
        var context = Context();
        var exe = Path.Combine(_dir, "intro.js");
        await File.WriteAllBytesAsync(exe, [0x4D, 0x5A, 0x90, 0x00, 0x03], TestContext.Current.CancellationToken);
        var page = Path.Combine(_dir, "index.html");
        await File.WriteAllTextAsync(page, "<!doctype html>", TestContext.Current.CancellationToken);
        context.Files.Add(new PackageFile("index.html", page, 15));
        context.Files.Add(new PackageFile("media/intro.js", exe, 5));

        var outcome = await new FileTypeStep(new FileTypePolicy()).RunAsync(context, TestContext.Current.CancellationToken);

        var rejected = Assert.IsType<StepOutcome.Rejected>(outcome);
        Assert.Contains("media/intro.js is a program file", rejected.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_manifest_step_records_what_the_reader_found()
    {
        var reader = Substitute.For<IManifestReader>();
        var manifest = new PackageManifest(ScormVersion.Scorm12, "Forklift basics", [new Sco("i1", "Forklift basics", "index_lms.html")]);
        reader.Read(Arg.Any<string>(), Arg.Any<IReadOnlySet<string>>()).Returns(new ManifestReadResult.Read(manifest));
        var context = Context();
        context.Files.Add(new PackageFile("imsmanifest.xml", "/x/imsmanifest.xml", 10));

        var outcome = await new ManifestStep(reader).RunAsync(context, TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.Passed>(outcome);
        Assert.Same(manifest, context.Manifest);
        reader.Received(1).Read(ExtractionStep.ContentDirectory(context), Arg.Is<IReadOnlySet<string>>(s => s.Contains("imsmanifest.xml")));
    }

    [Fact]
    public async Task A_refused_manifest_rejects_with_the_readers_reason()
    {
        var reader = Substitute.For<IManifestReader>();
        reader.Read(Arg.Any<string>(), Arg.Any<IReadOnlySet<string>>()).Returns(new ManifestReadResult.Refused("The package has no imsmanifest.xml."));

        var outcome = await new ManifestStep(reader).RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal("The package has no imsmanifest.xml.", Assert.IsType<StepOutcome.Rejected>(outcome).Reason);
    }

    [Fact]
    public void Steps_have_the_names_the_owner_sees()
    {
        Assert.Equal("safe unpack", new ExtractionStep(Substitute.For<IPackageExtractor>()).Name);
        Assert.Equal("file scan", new FileScanStep(Substitute.For<IVirusScanner>()).Name);
        Assert.Equal("web files only", new FileTypeStep(new FileTypePolicy()).Name);
        Assert.Equal("manifest", new ManifestStep(Substitute.For<IManifestReader>()).Name);
    }
}
