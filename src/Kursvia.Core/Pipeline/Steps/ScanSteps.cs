using Kursvia.Core.Abstractions;

namespace Kursvia.Core.Pipeline.Steps;

/// <summary>Scans the whole upload before it is opened (PIP-002). An unusable scanner means "try later" (PIP-003).</summary>
public sealed class ArchiveScanStep(IVirusScanner scanner) : IPackagePipelineStep
{
    public string Name => "archive scan";

    public async Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Bigger than the scanner takes in one stream: every file inside is scanned on its own instead (PIP-002, PIP-007).
        if (new FileInfo(context.ArchivePath).Length > context.Limits.MaxFileBytes)
        {
            return StepOutcome.Continue;
        }

        var archive = File.OpenRead(context.ArchivePath);
        await using (archive.ConfigureAwait(false))
        {
            return await scanner.ScanAsync(archive, cancellationToken).ConfigureAwait(false) switch
            {
                ScanResult.CleanResult => StepOutcome.Continue,
                ScanResult.Infected i => StepOutcome.Reject($"A virus scanner flagged this file ({i.Signature}). It was not published."),
                ScanResult.Failed f => StepOutcome.Retry(f.Reason),
                _ => StepOutcome.Retry("The virus scanner refused the upload as too large; its limit is lower than Kursvia expects."),
            };
        }
    }
}

/// <summary>Scans every unpacked file on its own; refuses files the scanner cannot take whole (PIP-007).</summary>
public sealed class FileScanStep(IVirusScanner scanner) : IPackagePipelineStep
{
    public string Name => "file scan";

    public async Task<StepOutcome> RunAsync(PipelineContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var tooLarge = $"is larger than {ByteSize.Format(context.Limits.MaxFileBytes)}, the most the virus scanner checks in one file. Split or compress it.";
        foreach (var file in context.Files)
        {
            if (file.Length > context.Limits.MaxFileBytes)
            {
                return StepOutcome.Reject($"{file.RelativePath} {tooLarge}");
            }

            ScanResult result;
            var stream = File.OpenRead(file.FullPath);
            await using (stream.ConfigureAwait(false))
            {
                result = await scanner.ScanAsync(stream, cancellationToken).ConfigureAwait(false);
            }

            switch (result)
            {
                case ScanResult.Infected i:
                    return StepOutcome.Reject($"A virus scanner flagged {file.RelativePath} ({i.Signature}). The package was not published.");
                case ScanResult.TooLarge:
                    return StepOutcome.Reject($"{file.RelativePath} {tooLarge}");
                case ScanResult.Failed f:
                    return StepOutcome.Retry(f.Reason);
            }
        }

        return StepOutcome.Continue;
    }
}
