namespace Kursvia.Core.Abstractions;

/// <summary>The current time, injected so time-dependent rules can be tested.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
