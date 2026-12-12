namespace Kursvia.Core.Pipeline;

/// <summary>How long to wait before trying a version again after the scanner could not be used (PIP-003).</summary>
public static class RetrySchedule
{
    private static readonly TimeSpan[] Steps = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    public static TimeSpan DelayAfter(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        return Steps[Math.Min(attempt, Steps.Length) - 1];
    }
}
