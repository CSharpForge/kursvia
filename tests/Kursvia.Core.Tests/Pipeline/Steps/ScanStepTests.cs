using Kursvia.Core.Abstractions;
using Kursvia.Core.Pipeline;
using Kursvia.Core.Pipeline.Steps;
using NSubstitute;

namespace Kursvia.Core.Tests.Pipeline.Steps;

/// <summary>PIP-002 (archive scan), PIP-003 (an unusable scanner means retry, never pass) and PIP-007 (every file, size cap).</summary>
public sealed class ScanStepTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));
    private readonly IVirusScanner _scanner = Substitute.For<IVirusScanner>();

    public ScanStepTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private PipelineContext Context(long archiveBytes = 100, PipelineLimits? limits = null)
    {
        var archive = Path.Combine(_dir, "upload.zip");
        using (var f = File.Create(archive))
        {
            f.SetLength(archiveBytes);
        }

        return new PipelineContext(Guid.NewGuid(), archive, _dir, limits ?? PipelineLimits.Default);
    }

    private PackageFile AddFile(PipelineContext context, string relativePath, long length)
    {
        var full = Path.Combine(_dir, relativePath.Replace('/', '_'));
        using (var f = File.Create(full))
        {
            f.SetLength(length);
        }

        var file = new PackageFile(relativePath, full, length);
        context.Files.Add(file);
        return file;
    }

    private void ScannerSays(ScanResult result) =>
        _scanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(result);

    [Fact]
    public async Task A_clean_archive_passes_the_archive_scan()
    {
        ScannerSays(ScanResult.Clean);

        var outcome = await new ArchiveScanStep(_scanner).RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.Passed>(outcome);
        Assert.Equal("archive scan", new ArchiveScanStep(_scanner).Name);
    }

    [Fact]
    public async Task An_infected_archive_is_rejected_with_the_signature()
    {
        ScannerSays(new ScanResult.Infected("Win.Test.EICAR_HDB-1"));

        var outcome = await new ArchiveScanStep(_scanner).RunAsync(Context(), TestContext.Current.CancellationToken);

        var rejected = Assert.IsType<StepOutcome.Rejected>(outcome);
        Assert.Contains("virus scanner flagged", rejected.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Win.Test.EICAR_HDB-1", rejected.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unusable_scanner_means_retry_for_the_archive_scan()
    {
        ScannerSays(new ScanResult.Failed("The virus scanner could not be reached."));

        var outcome = await new ArchiveScanStep(_scanner).RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.RetryLater>(outcome);
    }

    [Fact]
    public async Task An_archive_over_the_stream_limit_is_left_to_the_per_file_scan()
    {
        var outcome = await new ArchiveScanStep(_scanner).RunAsync(
            Context(archiveBytes: 2_000, limits: PipelineLimits.Default with { MaxFileBytes = 1_000 }),
            TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.Passed>(outcome);
        await _scanner.DidNotReceive().ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Every_file_is_scanned_on_its_own()
    {
        ScannerSays(ScanResult.Clean);
        var context = Context();
        AddFile(context, "index.html", 10);
        AddFile(context, "story_content/user.js", 20);
        AddFile(context, "media/clip.mp4", 30);

        var outcome = await new FileScanStep(_scanner).RunAsync(context, TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.Passed>(outcome);
        await _scanner.Received(3).ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_infected_file_is_rejected_and_named()
    {
        var context = Context();
        AddFile(context, "index.html", 10);
        AddFile(context, "story_content/payload.js", 20);
        _scanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ScanResult.Clean, new ScanResult.Infected("Js.Trojan.Test"));

        var outcome = await new FileScanStep(_scanner).RunAsync(context, TestContext.Current.CancellationToken);

        var rejected = Assert.IsType<StepOutcome.Rejected>(outcome);
        Assert.Contains("story_content/payload.js", rejected.Reason, StringComparison.Ordinal);
        Assert.Contains("Js.Trojan.Test", rejected.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_over_the_scanner_limit_is_rejected_without_being_passed_as_clean()
    {
        ScannerSays(ScanResult.Clean);
        var context = Context(limits: PipelineLimits.Default with { MaxFileBytes = 1_000 });
        AddFile(context, "media/huge.mp4", 1_001);

        var outcome = await new FileScanStep(_scanner).RunAsync(context, TestContext.Current.CancellationToken);

        var rejected = Assert.IsType<StepOutcome.Rejected>(outcome);
        Assert.Contains("media/huge.mp4", rejected.Reason, StringComparison.Ordinal);
        await _scanner.DidNotReceive().ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_too_large_answer_from_the_scanner_rejects_the_file()
    {
        ScannerSays(new ScanResult.TooLarge());
        var context = Context();
        AddFile(context, "media/clip.mp4", 500);

        var outcome = await new FileScanStep(_scanner).RunAsync(context, TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.Rejected>(outcome);
    }

    [Fact]
    public async Task An_unusable_scanner_means_retry_for_the_file_scan()
    {
        ScannerSays(new ScanResult.Failed("The virus scanner did not answer in time."));
        var context = Context();
        AddFile(context, "index.html", 10);

        var outcome = await new FileScanStep(_scanner).RunAsync(context, TestContext.Current.CancellationToken);

        Assert.IsType<StepOutcome.RetryLater>(outcome);
    }
}
