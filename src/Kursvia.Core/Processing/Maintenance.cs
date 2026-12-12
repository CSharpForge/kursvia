using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Uploads;

namespace Kursvia.Core.Processing;

/// <summary>Removes uploads nobody finished within a day, releasing their reserved storage (UPL-007).</summary>
public sealed class UploadJanitor(IVersionWorklist worklist, IPackageRepository repository, IQuarantine quarantine, IClock clock)
{
    public static readonly TimeSpan AbandonAfter = TimeSpan.FromHours(24);

    public async Task<int> RemoveAbandonedAsync(CancellationToken cancellationToken)
    {
        var abandoned = await worklist.FindAbandonedUploadsAsync(clock.UtcNow - AbandonAfter, cancellationToken).ConfigureAwait(false);
        foreach (var version in abandoned)
        {
            await UploadService.DiscardUploadAsync(repository, quarantine, version, cancellationToken).ConfigureAwait(false);
        }

        return abandoned.Count;
    }
}

public sealed record RescanReport(int Scanned, int Disabled, bool Deferred);

/// <summary>
/// Scans published files again with fresh signatures at least weekly (PIP-015). A hit takes the label offline and
/// disables the version (PIP-020); an unusable scanner ends the run and leaves everything as it was.
/// </summary>
public sealed class Rescanner(IVersionWorklist worklist, IPackageRepository repository, IContentStore content, IVirusScanner scanner, IClock clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    public async Task<RescanReport> RescanDueAsync(int max, CancellationToken cancellationToken)
    {
        var due = await worklist.FindDueForRescanAsync(clock.UtcNow - Interval, max, cancellationToken).ConfigureAwait(false);
        int scanned = 0, disabled = 0;

        foreach (var version in due)
        {
            if (version.Label is not { } label)
            {
                continue;
            }

            var verdict = await ScanLabelAsync(label, cancellationToken).ConfigureAwait(false);
            switch (verdict)
            {
                case (null, null):
                    version.MarkRescanned(clock.UtcNow);
                    scanned++;
                    break;
                case ({ } file, { } signature):
                    await content.SuspendAsync(label, cancellationToken).ConfigureAwait(false);
                    version.Disable($"A later virus scan flagged {file} ({signature}). The course was taken offline.");
                    scanned++;
                    disabled++;
                    break;
                default:
                    await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return new RescanReport(scanned, disabled, Deferred: true);
            }

            await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return new RescanReport(scanned, disabled, Deferred: false);
    }

    /// <summary>(null, null) clean; (file, signature) infected; (file, null) the scan could not be done.</summary>
    private async Task<(string? File, string? Signature)> ScanLabelAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        foreach (var (relative, full) in content.ListFiles(label))
        {
            ScanResult result;
            var stream = File.OpenRead(full);
            await using (stream.ConfigureAwait(false))
            {
                result = await scanner.ScanAsync(stream, cancellationToken).ConfigureAwait(false);
            }

            switch (result)
            {
                case ScanResult.Infected i:
                    return (relative, i.Signature);
                case ScanResult.CleanResult:
                    continue;
                default:
                    return (relative, null);
            }
        }

        return (null, null);
    }
}
