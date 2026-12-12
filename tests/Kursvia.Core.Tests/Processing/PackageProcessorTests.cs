using Kursvia.Core.Packages;
using Kursvia.Core.Pipeline;
using Kursvia.Core.Pipeline.Steps;
using Kursvia.Core.Processing;
using Kursvia.Core.Tests.Fakes;

namespace Kursvia.Core.Tests.Processing;

/// <summary>PIP-003 (retry schedule), PIP-014 (clean-up on rejection), PIP-018 (claiming, recovery), PIP-019 (publishing).</summary>
public class PackageProcessorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private readonly InMemoryPackageStore _store = new();
    private readonly MemoryQuarantine _quarantine = new();
    private readonly MemoryContentStore _content = new();
    private readonly RecordingWorkArea _work = new();
    private readonly FixedClock _clock = new(Now);

    private sealed class FakeStep(string name, Func<PipelineContext, StepOutcome> run) : IPackagePipelineStep
    {
        public string Name => name;

        public Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken) => Task.FromResult(run(context));
    }

    private static FakeStep Passing() => new("manifest", c =>
    {
        c.Files.Add(new PackageFile("index.html", "/x/index.html", 300));
        c.Files.Add(new PackageFile("media/clip.mp4", "/x/clip.mp4", 700));
        c.Manifest = new PackageManifest(ScormVersion.Scorm2004Edition4, "Course", [new Sco("i", "Course", "index.html")]);
        return StepOutcome.Continue;
    });

    private PackageProcessor Processor(params IPackagePipelineStep[] steps) =>
        new(_store, _store, new PackagePipeline(steps), _content, _quarantine, _work, new FixedRandom(0x11), _clock, PipelineLimits.Default);

    private PackageVersion Queued(DateTimeOffset? at = null, Package? package = null)
    {
        package ??= Package.Create(Guid.NewGuid(), Guid.NewGuid(), "Course", Now);
        if (!_store.Packages.Contains(package))
        {
            _store.Add(package);
        }

        var v = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, Now);
        v.RecordChunk(0, 4);
        v.MarkQueued(at ?? Now);
        _store.Add(v);
        _quarantine.Uploads[v.Id] = new MemoryStream([0x50, 0x4B, 0x03, 0x04]);
        return v;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Nothing_due_means_nothing_happens()
    {
        Queued(at: Now.AddMinutes(5));

        Assert.Null(await Processor(Passing()).ProcessNextAsync(Ct));
    }

    [Fact]
    public async Task A_passing_version_is_published_live_and_its_scratch_files_removed()
    {
        var v = Queued();

        var report = await Processor(Passing()).ProcessNextAsync(Ct);

        Assert.IsType<PipelineResult.Passed>(report!.Result);
        Assert.Equal(PackageState.Ready, v.State);
        Assert.Equal(ScormVersion.Scorm2004Edition4, v.ScormVersion);
        Assert.Equal(1_000, v.ExtractedBytes);
        Assert.Equal("index.html", v.LaunchHref);
        var (source, label) = Assert.Single(_content.Published);
        Assert.Equal(v.Label, label);
        Assert.Equal(ExtractionStep.ContentDirectory(new PipelineContext(v.Id, "", $"/work/{v.Id:N}", PipelineLimits.Default)), source);
        Assert.Equal(v.Id, _store.Packages.Single().LiveVersionId);
        Assert.False(_quarantine.Uploads.ContainsKey(v.Id));
        Assert.Contains(v.Id, _work.Deleted);
    }

    [Fact]
    public async Task A_new_version_does_not_replace_the_live_one_by_itself()
    {
        var first = Queued();
        await Processor(Passing()).ProcessNextAsync(Ct);
        var package = _store.Packages.Single();

        Queued(package: package);
        await Processor(Passing()).ProcessNextAsync(Ct);

        Assert.Equal(first.Id, package.LiveVersionId);
    }

    [Fact]
    public async Task A_rejected_version_keeps_the_reason_and_step_and_its_files_are_deleted()
    {
        var v = Queued();

        await Processor(
            new FakeStep("archive scan", _ => StepOutcome.Continue),
            new FakeStep("web files only", _ => StepOutcome.Reject("media/intro.exe is a program file."))).ProcessNextAsync(Ct);

        Assert.Equal(PackageState.Rejected, v.State);
        Assert.Equal("media/intro.exe is a program file.", v.StatusReason);
        Assert.Equal("web files only", v.FailedStep);
        Assert.False(_quarantine.Uploads.ContainsKey(v.Id));
        Assert.Contains(v.Id, _work.Deleted);
        Assert.Empty(_content.Published);
    }

    [Fact]
    public async Task A_retry_requeues_on_the_schedule_and_keeps_the_upload()
    {
        var v = Queued();
        var processor = Processor(new FakeStep("archive scan", _ => StepOutcome.Retry("The virus scanner could not be reached.")));

        await processor.ProcessNextAsync(Ct);
        Assert.Equal(PackageState.Queued, v.State);
        Assert.Equal(Now.AddMinutes(1), v.NextAttemptAt);

        _clock.UtcNow = Now.AddMinutes(1);
        await processor.ProcessNextAsync(Ct);
        Assert.Equal(Now.AddMinutes(1 + 5), v.NextAttemptAt);

        Assert.True(_quarantine.Uploads.ContainsKey(v.Id));
        Assert.Equal(2, v.ScanAttempts);
    }

    [Fact]
    public async Task An_unexpected_error_requeues_the_version_and_is_rethrown()
    {
        var v = Queued();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Processor(new FakeStep("safe unpack", _ => throw new InvalidOperationException("disk full"))).ProcessNextAsync(Ct));

        Assert.Equal(PackageState.Queued, v.State);
        Assert.Equal(Now.AddMinutes(1), v.NextAttemptAt);
        Assert.Contains(v.Id, _work.Deleted);
    }

    [Fact]
    public async Task Versions_interrupted_mid_run_go_back_to_the_queue_at_startup()
    {
        var v = Queued();
        v.StartProcessing();

        var recovered = await Processor(Passing()).RecoverInterruptedAsync(Ct);

        Assert.Equal(1, recovered);
        Assert.Equal(PackageState.Queued, v.State);
        Assert.Equal(Now, v.NextAttemptAt);
        Assert.Contains(v.Id, _work.Deleted);
    }
}
