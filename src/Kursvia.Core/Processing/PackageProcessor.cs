using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Pipeline;
using Kursvia.Core.Pipeline.Steps;

namespace Kursvia.Core.Processing;

public sealed record ProcessingReport(Guid VersionId, PipelineResult Result);

/// <summary>
/// Takes the next due version, runs the checks and acts on the result: publish (PIP-019), reject and clean up
/// (PIP-014), or wait and try again (PIP-003). Fails closed: an unexpected error puts the version back in the queue.
/// </summary>
public sealed class PackageProcessor(
    IVersionWorklist worklist,
    IPackageRepository repository,
    PackagePipeline pipeline,
    IContentStore content,
    IQuarantine quarantine,
    IWorkArea work,
    ISecureRandom random,
    IClock clock,
    PipelineLimits limits)
{
    public async Task<ProcessingReport?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var version = await worklist.ClaimNextAsync(clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (version is null)
        {
            return null;
        }

        var context = new PipelineContext(version.Id, quarantine.ArchivePath(version.Id), work.Prepare(version.Id), limits);
        PipelineResult result;
        try
        {
            result = await pipeline.RunAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            await RequeueAsync(version, "Checking stopped unexpectedly; it will be tried again.", cancellationToken).ConfigureAwait(false);
            throw;
        }

        switch (result)
        {
            case PipelineResult.Passed:
                await PublishAsync(version, context, cancellationToken).ConfigureAwait(false);
                break;
            case PipelineResult.Rejected r:
                version.Reject(r.Reason, r.Step);
                await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await quarantine.DeleteAsync(version.Id, cancellationToken).ConfigureAwait(false);
                work.Delete(version.Id);
                break;
            case PipelineResult.RetryLater r:
                await RequeueAsync(version, r.Reason, cancellationToken).ConfigureAwait(false);
                break;
        }

        return new ProcessingReport(version.Id, result);
    }

    /// <summary>At startup, versions left in Processing by a stopped worker go back to the queue (PIP-018).</summary>
    public async Task<int> RecoverInterruptedAsync(CancellationToken cancellationToken)
    {
        var interrupted = await worklist.FindInterruptedAsync(cancellationToken).ConfigureAwait(false);
        foreach (var version in interrupted)
        {
            version.ReturnToQueue("Checking was interrupted; it will start again.", clock.UtcNow);
            work.Delete(version.Id);
        }

        if (interrupted.Count > 0)
        {
            await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return interrupted.Count;
    }

    private async Task PublishAsync(PackageVersion version, PipelineContext context, CancellationToken cancellationToken)
    {
        var manifest = context.Manifest ?? throw new InvalidOperationException("The pipeline passed without reading the manifest.");
        var label = ContentLabel.New(random);

        // Files first: if saving fails afterwards, an unreferenced label directory is left, never a record without files.
        await content.PublishAsync(ExtractionStep.ContentDirectory(context), label, cancellationToken).ConfigureAwait(false);

        version.Publish(label, manifest.Version, manifest.Scos[0].LaunchHref, context.Files.Sum(f => f.Length), clock.UtcNow);
        var package = await repository.GetPackageAsync(version.PackageId, cancellationToken).ConfigureAwait(false);
        if (package.LiveVersionId is null)
        {
            package.MakeLive(version.Id);
        }

        await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await quarantine.DeleteAsync(version.Id, cancellationToken).ConfigureAwait(false);
        work.Delete(version.Id);
    }

    private async Task RequeueAsync(PackageVersion version, string reason, CancellationToken cancellationToken)
    {
        version.ReturnToQueue(reason, clock.UtcNow + RetrySchedule.DelayAfter(version.ScanAttempts + 1));
        await repository.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        work.Delete(version.Id);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
