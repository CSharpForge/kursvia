using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Launch;

public enum LaunchMode
{
    Dispatch,
    Embed,
}

/// <summary>What a launch token allows: open this label's player in this mode, for this source, until it expires.</summary>
public sealed record LaunchGrant(ContentLabel Label, LaunchMode Mode, Guid SourceId, ScormVersion Version, string LaunchHref, string AppOrigin, string? Learner, DateTimeOffset ExpiresAt, string? ParentOrigin = null);

/// <summary>The secret launch tokens are signed with (<c>Launch:SigningKey</c>, at least 32 bytes).</summary>
public sealed class LaunchSigningKey
{
    public const int MinimumBytes = 32;

    public LaunchSigningKey(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < MinimumBytes)
        {
            throw new ArgumentException($"The launch signing key must be at least {MinimumBytes} bytes.", nameof(key));
        }

        Bytes = (byte[])key.Clone();
    }

    internal byte[] Bytes { get; }
}

public interface ILaunchTokens
{
    string Issue(LaunchGrant grant);

    /// <summary>The grant, or null when the token is malformed, forged, expired or for another label.</summary>
    LaunchGrant? Verify(string token, ContentLabel label, DateTimeOffset now);
}

/// <summary><c>base64url(payload).base64url(HMAC-SHA256(payload))</c> (PLY-009).</summary>
public sealed class LaunchTokens(LaunchSigningKey key) : ILaunchTokens
{
    public string Issue(LaunchGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new Payload(
            grant.Label.Value, grant.Mode, grant.SourceId, grant.Version, grant.LaunchHref, grant.AppOrigin, grant.Learner, grant.ExpiresAt.ToUnixTimeSeconds(), grant.ParentOrigin));
        return $"{Base64Url(payload)}.{Base64Url(HMACSHA256.HashData(key.Bytes, payload))}";
    }

    public LaunchGrant? Verify(string token, ContentLabel label, DateTimeOffset now)
    {
        var parts = (token ?? string.Empty).Split('.');
        if (parts.Length != 2 || !TryDecode(parts[0], out var payload) || !TryDecode(parts[1], out var signature))
        {
            return null;
        }

        if (!CryptographicOperations.FixedTimeEquals(signature, HMACSHA256.HashData(key.Bytes, payload)))
        {
            return null;
        }

        Payload? p;
        try
        {
            p = JsonSerializer.Deserialize<Payload>(payload);
        }
        catch (JsonException)
        {
            return null;
        }

        if (p is null || !ContentLabel.TryParse(p.Label, out var tokenLabel) || tokenLabel != label)
        {
            return null;
        }

        var expires = DateTimeOffset.FromUnixTimeSeconds(p.Expires);
        return expires <= now ? null : new LaunchGrant(tokenLabel, p.Mode, p.Source, p.Version, p.Href, p.App, p.Learner, expires, p.Parent);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryDecode(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length == 0 || text.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            return false;
        }

        var padded = text.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - (padded.Length % 4)) % 4);
        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed record Payload(
        [property: JsonPropertyName("l")] string Label,
        [property: JsonPropertyName("m"), JsonConverter(typeof(JsonStringEnumConverter<LaunchMode>))] LaunchMode Mode,
        [property: JsonPropertyName("s")] Guid Source,
        [property: JsonPropertyName("v"), JsonConverter(typeof(JsonStringEnumConverter<ScormVersion>))] ScormVersion Version,
        [property: JsonPropertyName("h")] string Href,
        [property: JsonPropertyName("a")] string App,
        [property: JsonPropertyName("u"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Learner,
        [property: JsonPropertyName("x")] long Expires,
        [property: JsonPropertyName("p"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Parent);
}
