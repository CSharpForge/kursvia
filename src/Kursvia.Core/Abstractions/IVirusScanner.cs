namespace Kursvia.Core.Abstractions;

/// <summary>What a virus scan found. Only <see cref="Clean"/> lets a file through.</summary>
public abstract record ScanResult
{
    public static ScanResult Clean { get; } = new CleanResult();

    public sealed record CleanResult : ScanResult;

    /// <summary>The scanner recognised malware (PIP-002); <see cref="Signature"/> is the scanner's name for it.</summary>
    public sealed record Infected(string Signature) : ScanResult;

    /// <summary>The scanner refused the stream as too large; it was NOT scanned (PIP-007).</summary>
    public sealed record TooLarge : ScanResult;

    /// <summary>The scan could not be done (unreachable, timed out, unexpected answer); try again later (PIP-003).</summary>
    public sealed record Failed(string Reason) : ScanResult;
}

/// <summary>Scans a stream for known malware.</summary>
public interface IVirusScanner
{
    Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken);
}
