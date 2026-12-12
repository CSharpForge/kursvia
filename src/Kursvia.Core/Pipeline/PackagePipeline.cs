namespace Kursvia.Core.Pipeline;

/// <summary>Limits the pipeline enforces (package-pipeline.md, Configuration).</summary>
public sealed record PipelineLimits(int MaxEntries, long MaxTotalBytes, int MaxCompressionRatio, long MaxFileBytes)
{
    /// <summary>5,000 entries, 500 MB unpacked, 100:1 per entry, and files no larger than clamd's 100 MB stream limit.</summary>
    public static PipelineLimits Default { get; } = new(5_000, 500L * 1024 * 1024, 100, 104_857_600L);
}

/// <summary>One file of an unpacked package: its path inside the package (forward slashes) and where it is on disk.</summary>
public sealed record PackageFile(string RelativePath, string FullPath, long Length);

/// <summary>What the steps of one run share: where the upload is, where it is unpacked, and what earlier steps found.</summary>
public sealed class PipelineContext(Guid versionId, string archivePath, string workDirectory, PipelineLimits limits)
{
    public Guid VersionId { get; } = versionId;

    public string ArchivePath { get; } = archivePath;

    public string WorkDirectory { get; } = workDirectory;

    public PipelineLimits Limits { get; } = limits;

    /// <summary>Filled by the extraction step.</summary>
    public IList<PackageFile> Files { get; } = new List<PackageFile>();

    /// <summary>Filled by the manifest step.</summary>
    public PackageManifest? Manifest { get; set; }
}

/// <summary>What a step decided.</summary>
public abstract record StepOutcome
{
    public static StepOutcome Continue { get; } = new Passed();

    public static StepOutcome Reject(string reason) => new Rejected(reason);

    public static StepOutcome Retry(string reason) => new RetryLater(reason);

    public sealed record Passed : StepOutcome;

    /// <summary>The package is refused; <see cref="Reason"/> is written for the owner.</summary>
    public sealed record Rejected(string Reason) : StepOutcome;

    /// <summary>The step could not run (for example the virus scanner is unreachable); try the whole run again later.</summary>
    public sealed record RetryLater(string Reason) : StepOutcome;
}

/// <summary>One check of the package pipeline (PIP-001). Add a check by adding a step, not by editing the pipeline.</summary>
public interface IPackagePipelineStep
{
    /// <summary>The name shown to the owner, such as "archive scan".</summary>
    string Name { get; }

    Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken);
}

/// <summary>How a run ended.</summary>
public abstract record PipelineResult
{
    public sealed record Passed(IReadOnlyList<string> Steps) : PipelineResult;

    public sealed record Rejected(string Step, string Reason, IReadOnlyList<string> PassedSteps) : PipelineResult;

    public sealed record RetryLater(string Step, string Reason) : PipelineResult;
}

/// <summary>Runs the steps in order; the first rejection or retry ends the run (PIP-001).</summary>
public sealed class PackagePipeline
{
    private readonly List<IPackagePipelineStep> _steps;

    public PackagePipeline(IEnumerable<IPackagePipelineStep> steps)
    {
        _steps = steps?.ToList() ?? throw new ArgumentNullException(nameof(steps));
        if (_steps.Count == 0)
        {
            throw new ArgumentException("A pipeline needs at least one step.", nameof(steps));
        }
    }

    public async Task<PipelineResult> RunAsync(PipelineContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var passed = new List<string>();
        foreach (var step in _steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = await step.RunAsync(context, cancellationToken).ConfigureAwait(false);
            switch (outcome)
            {
                case StepOutcome.Rejected r:
                    return new PipelineResult.Rejected(step.Name, r.Reason, passed);
                case StepOutcome.RetryLater r:
                    return new PipelineResult.RetryLater(step.Name, r.Reason);
                default:
                    passed.Add(step.Name);
                    break;
            }
        }

        return new PipelineResult.Passed(passed);
    }
}
