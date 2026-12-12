using System.Globalization;
using System.Text.Json;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Embeds;

/// <summary>
/// The sites that may frame an embed (EMB-001): 1 to 20 plain origins, https only (http for localhost), no paths,
/// wildcards or anything that could change the meaning of the CSP header they end up in.
/// </summary>
public sealed class AllowedSites
{
    public const int Max = 20;

    private AllowedSites(IReadOnlyList<string> origins) => Origins = origins;

    public IReadOnlyList<string> Origins { get; }

    public static AllowedSites Parse(IEnumerable<string>? sites)
    {
        var origins = new List<string>();
        foreach (var site in sites ?? [])
        {
            var origin = Normalise(site);
            if (!origins.Contains(origin, StringComparer.Ordinal))
            {
                origins.Add(origin);
            }
        }

        if (origins.Count is 0 or > Max)
        {
            throw new ArgumentException($"Give between 1 and {Max} sites.", nameof(sites));
        }

        return new AllowedSites(origins);
    }

    public override string ToString() => string.Join(' ', Origins);

    private static string Normalise(string? site)
    {
        var text = (site ?? string.Empty).Trim();
        var refused = new ArgumentException($"\"{text}\" is not a site address such as https://lms.example.edu.", nameof(site));

        if (text.Length is 0 or > 253 || text.Any(c => char.IsWhiteSpace(c) || c is '*' or ';' or ',' or '\'' or '"' or '\\'))
        {
            throw refused;
        }

        // At most one trailing slash, and nothing path-like after the host.
        var body = text.EndsWith('/') ? text[..^1] : text;
        var hostStart = body.IndexOf("://", StringComparison.Ordinal);
        if (hostStart < 0 || body[(hostStart + 3)..].Contains('/', StringComparison.Ordinal)
            || !Uri.TryCreate(body, UriKind.Absolute, out var uri)
            || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            throw refused;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        var secure = uri.Scheme == Uri.UriSchemeHttps;
        if (!(secure || (uri.Scheme == Uri.UriSchemeHttp && host == "localhost")))
        {
            throw refused;
        }

        return uri.IsDefaultPort
            ? $"{uri.Scheme}://{host}"
            : string.Create(CultureInfo.InvariantCulture, $"{uri.Scheme}://{host}:{uri.Port}");
    }
}

/// <summary>A plain iframe embed of a package (iframe-embed.md).</summary>
public sealed class Embed
{
    public const int MaxNameLength = 80;

    private Embed()
    {
        AllowedSites = AllowedSites.Parse(["https://placeholder.invalid"]);
    }

    public Guid Id { get; private set; }

    public Guid PackageId { get; private set; }

    public string? Name { get; private set; }

    public AllowedSites AllowedSites { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public int LaunchCount { get; private set; }

    public static Embed Create(Guid id, Guid packageId, string? name, AllowedSites sites, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sites);
        return new Embed { Id = id, PackageId = packageId, Name = CleanName(name), AllowedSites = sites, CreatedAt = now };
    }

    public void ChangeSites(AllowedSites sites) => AllowedSites = sites ?? throw new ArgumentNullException(nameof(sites));

    public void Rename(string? name) => Name = CleanName(name);

    public void RecordLaunch() => LaunchCount++;

    private static string? CleanName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > MaxNameLength || trimmed.Any(char.IsControl)
            ? throw new ArgumentException($"A name is up to {MaxNameLength} characters of ordinary text.", nameof(name))
            : trimmed;
    }
}

/// <summary>Who an attempt belongs to (EMB-004): a customer-given value ("u:") or the player's anonymous id ("a:").</summary>
public static class LearnerKey
{
    public static bool TryFromCustomer(string? value, out string key)
    {
        key = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Length > 100 || value.Any(char.IsControl))
        {
            return false;
        }

        key = "u:" + value;
        return true;
    }

    public static bool TryFromAnonymous(string? value, out string key)
    {
        key = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Length is < 16 or > 64 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return false;
        }

        key = "a:" + value;
        return true;
    }
}

/// <summary>One learner's progress in one embed and version (EMB-008): the last committed CMI data and what it says.</summary>
public sealed class Attempt
{
    private Attempt()
    {
        LearnerKey = CmiJson = Completion = Success = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid EmbedId { get; private set; }

    public Guid VersionId { get; private set; }

    public string LearnerKey { get; private set; }

    public string CmiJson { get; private set; }

    public string Completion { get; private set; }

    public string Success { get; private set; }

    public decimal? Score { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Attempt Start(Guid id, Guid embedId, Guid versionId, string learnerKey, DateTimeOffset now) => new()
    {
        Id = id,
        EmbedId = embedId,
        VersionId = versionId,
        LearnerKey = learnerKey,
        CmiJson = "{}",
        Completion = "not attempted",
        Success = "unknown",
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>Keeps a commit from the player and reads completion, success and score from it.</summary>
    public void Record(string cmiJson, ScormVersion version, DateTimeOffset now)
    {
        JsonElement cmi;
        try
        {
            using var document = JsonDocument.Parse(cmiJson ?? string.Empty);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("cmi", out var found) || found.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("A commit must be a JSON object with a \"cmi\" object.", nameof(cmiJson));
            }

            cmi = found.Clone();
        }
        catch (JsonException)
        {
            throw new ArgumentException("A commit must be JSON.", nameof(cmiJson));
        }

        if (version == ScormVersion.Scorm12)
        {
            var core = cmi.TryGetProperty("core", out var c) ? c : default;
            (Completion, Success) = Text(core, "lesson_status") switch
            {
                "passed" => ("completed", "passed"),
                "failed" => ("completed", "failed"),
                "completed" => ("completed", "unknown"),
                "incomplete" or "browsed" => ("incomplete", "unknown"),
                "not attempted" => ("not attempted", "unknown"),
                _ => ("unknown", "unknown"),
            };
            Score = Number(core, "score");
        }
        else
        {
            Completion = Text(cmi, "completion_status") ?? "unknown";
            Success = Text(cmi, "success_status") ?? "unknown";
            Score = Number(cmi, "score");
        }

        CmiJson = cmiJson!;
        UpdatedAt = now;
    }

    private static string? Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static decimal? Number(JsonElement parent, string scoreName)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(scoreName, out var score) || score.ValueKind != JsonValueKind.Object
            || !score.TryGetProperty("raw", out var raw))
        {
            return null;
        }

        return raw.ValueKind switch
        {
            JsonValueKind.Number when raw.TryGetDecimal(out var n) => n,
            JsonValueKind.String when decimal.TryParse(raw.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) => s,
            _ => null,
        };
    }
}
