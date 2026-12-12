using Kursvia.Core.Abstractions;

namespace Kursvia.Core.Pipeline.Steps;

/// <summary>Unpacks the upload safely into the work directory (PIP-004..006, PIP-017).</summary>
public sealed class ExtractionStep(IPackageExtractor extractor) : IPackagePipelineStep
{
    public string Name => "safe unpack";

    /// <summary>Where a run's unpacked files go; publishing later moves this directory into place.</summary>
    public static string ContentDirectory(PipelineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Path.Combine(context.WorkDirectory, "content");
    }

    public async Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = await extractor.ExtractAsync(context.ArchivePath, ContentDirectory(context), context.Limits, cancellationToken).ConfigureAwait(false);
        switch (result)
        {
            case ExtractionResult.Extracted e:
                foreach (var file in e.Files)
                {
                    context.Files.Add(file);
                }

                return StepOutcome.Continue;
            case ExtractionResult.Refused r:
                return StepOutcome.Reject(r.Reason);
            default:
                throw new InvalidOperationException("Unknown extraction result.");
        }
    }
}

/// <summary>Only web files, never programs or nested archives (PIP-008, PIP-009).</summary>
public sealed class FileTypeStep(IFileTypePolicy policy) : IPackagePipelineStep
{
    public string Name => "web files only";

    public async Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var header = new byte[FileTypePolicy.HeaderLength];
        foreach (var file in context.Files)
        {
            int read;
            var stream = File.OpenRead(file.FullPath);
            await using (stream.ConfigureAwait(false))
            {
                read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            }

            var verdict = policy.Evaluate(file.RelativePath, header.AsSpan(0, read));
            if (!verdict.IsAllowed)
            {
                return StepOutcome.Reject(verdict.Reason);
            }
        }

        return StepOutcome.Continue;
    }
}

/// <summary>Reads and checks imsmanifest.xml (PIP-010..012).</summary>
public sealed class ManifestStep(IManifestReader reader) : IPackagePipelineStep
{
    public string Name => "manifest";

    public Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var files = context.Files.Select(f => f.RelativePath).ToHashSet(StringComparer.Ordinal);
        StepOutcome outcome = reader.Read(ExtractionStep.ContentDirectory(context), files) switch
        {
            ManifestReadResult.Read r => Record(context, r.Manifest),
            ManifestReadResult.Refused r => StepOutcome.Reject(r.Reason),
            _ => throw new InvalidOperationException("Unknown manifest result."),
        };
        return Task.FromResult(outcome);
    }

    private static StepOutcome Record(PipelineContext context, PackageManifest manifest)
    {
        context.Manifest = manifest;
        return StepOutcome.Continue;
    }
}
