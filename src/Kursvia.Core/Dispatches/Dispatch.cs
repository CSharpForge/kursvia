using Kursvia.Core.Embeds;

namespace Kursvia.Core.Dispatches;

/// <summary>What a customer sets on a dispatch (DSP-001). No allowed origins means any LMS may launch it.</summary>
public sealed record DispatchSettings(string? Name, DateTimeOffset? ExpiresAt, int? LaunchCap, IReadOnlyList<string>? AllowedOrigins, bool Enabled);

/// <summary>Why a launch was refused: the HTTP status and a message for the learner.</summary>
public sealed record DispatchRefusal(int Status, string Message);

/// <summary>A dispatch zip's record in Kursvia: its rules and how often it was launched (dispatch.md).</summary>
public sealed class Dispatch
{
    public const int MaxNameLength = 80;

    private Dispatch()
    {
    }

    public Guid Id { get; private set; }

    public Guid PackageId { get; private set; }

    public string? Name { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public int? LaunchCap { get; private set; }

    /// <summary>The LMS origins allowed to launch it; null means any.</summary>
    public AllowedSites? AllowedOrigins { get; private set; }

    public bool Enabled { get; private set; }

    public int LaunchCount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Dispatch Create(Guid id, Guid packageId, DispatchSettings settings, DateTimeOffset now)
    {
        var dispatch = new Dispatch { Id = id, PackageId = packageId, CreatedAt = now };
        dispatch.Change(settings, now);
        return dispatch;
    }

    /// <summary>Applies new settings; throws <see cref="ArgumentException"/> with a message for the customer when one is invalid.</summary>
    public void Change(DispatchSettings settings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var name = settings.Name?.Trim();
        if (name is { Length: > MaxNameLength } || (name?.Any(char.IsControl) ?? false))
        {
            throw new ArgumentException($"A name is up to {MaxNameLength} characters of ordinary text.", nameof(settings));
        }

        if (settings.LaunchCap is < 1)
        {
            throw new ArgumentException("A launch limit must be at least 1.", nameof(settings));
        }

        if (settings.ExpiresAt is { } expires && expires <= now)
        {
            throw new ArgumentException("The expiry date must be in the future.", nameof(settings));
        }

        AllowedOrigins = settings.AllowedOrigins is { Count: > 0 } origins ? AllowedSites.Parse(origins) : null;
        Name = string.IsNullOrEmpty(name) ? null : name;
        ExpiresAt = settings.ExpiresAt;
        LaunchCap = settings.LaunchCap;
        Enabled = settings.Enabled;
    }

    /// <summary>Null when a launch from <paramref name="origin"/> may go ahead now (DSP-004, DSP-005).</summary>
    public DispatchRefusal? Refusal(DateTimeOffset now, string? origin)
    {
        if (!Enabled)
        {
            return new(403, "This course link has been switched off.");
        }

        if (ExpiresAt is { } expires && expires <= now)
        {
            return new(410, "This course link has expired.");
        }

        if (LaunchCap is { } cap && LaunchCount >= cap)
        {
            return new(403, "This course link has reached its launch limit.");
        }

        if (AllowedOrigins is { } allowed && (Normalise(origin) is not { } from || !allowed.Origins.Contains(from, StringComparer.Ordinal)))
        {
            return new(403, "This course link may not be used from this site.");
        }

        return null;
    }

    public void RecordLaunch() => LaunchCount++;

    /// <summary>The origin in the same form allowed sites are kept in, or null when it is not a usable origin.</summary>
    public static string? Normalise(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return null;
        }

        try
        {
            return AllowedSites.Parse([origin]).Origins[0];
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
