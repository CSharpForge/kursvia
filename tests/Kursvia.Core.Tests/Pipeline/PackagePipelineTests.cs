using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Tests.Pipeline;

/// <summary>PIP-001: ordered, independent steps; the first rejection (or retry) stops the run.</summary>
public class PackagePipelineTests
{
    private sealed class RecordingStep(string name, StepOutcome outcome, List<string> log) : IPackagePipelineStep
    {
        public string Name => name;

        public Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken)
        {
            log.Add(name);
            return Task.FromResult(outcome);
        }
    }

    private static PipelineContext Context() =>
        new(Guid.NewGuid(), "/srv/quarantine/x/upload.zip", "/srv/work/x", PipelineLimits.Default);

    [Fact]
    public async Task All_steps_run_in_order_when_each_passes()
    {
        var log = new List<string>();
        var pipeline = new PackagePipeline([
            new RecordingStep("a", StepOutcome.Continue, log),
            new RecordingStep("b", StepOutcome.Continue, log),
            new RecordingStep("c", StepOutcome.Continue, log),
        ]);

        var result = await pipeline.RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b", "c"], log);
        Assert.IsType<PipelineResult.Passed>(result);
    }

    [Fact]
    public async Task The_first_rejection_stops_the_run_and_names_the_step()
    {
        var log = new List<string>();
        var pipeline = new PackagePipeline([
            new RecordingStep("archive scan", StepOutcome.Continue, log),
            new RecordingStep("web files only", StepOutcome.Reject("media/intro.exe is a program file."), log),
            new RecordingStep("manifest", StepOutcome.Continue, log),
        ]);

        var result = await pipeline.RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal(["archive scan", "web files only"], log);
        var rejected = Assert.IsType<PipelineResult.Rejected>(result);
        Assert.Equal("web files only", rejected.Step);
        Assert.Equal("media/intro.exe is a program file.", rejected.Reason);
        Assert.Equal(["archive scan"], rejected.PassedSteps);
    }

    [Fact]
    public async Task A_retry_stops_the_run_without_rejecting()
    {
        var log = new List<string>();
        var pipeline = new PackagePipeline([
            new RecordingStep("archive scan", StepOutcome.Retry("ClamAV did not answer"), log),
            new RecordingStep("safe unpack", StepOutcome.Continue, log),
        ]);

        var result = await pipeline.RunAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal(["archive scan"], log);
        var retry = Assert.IsType<PipelineResult.RetryLater>(result);
        Assert.Equal("ClamAV did not answer", retry.Reason);
    }

    [Fact]
    public void A_pipeline_needs_at_least_one_step()
    {
        Assert.Throws<ArgumentException>(() => new PackagePipeline([]));
    }

    [Fact]
    public void Default_limits_match_the_spec()
    {
        var limits = PipelineLimits.Default;

        Assert.Equal(5_000, limits.MaxEntries);
        Assert.Equal(100, limits.MaxCompressionRatio);
        Assert.Equal(500L * 1024 * 1024, limits.MaxTotalBytes);
        Assert.Equal(104_857_600L, limits.MaxFileBytes);
    }
}
