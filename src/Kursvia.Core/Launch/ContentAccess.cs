using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Launch;

public enum ContentAccessStatus
{
    Allowed,
    NotFound,
    Gone,
    Forbidden,
}

public sealed record ContentAccessDecision(ContentAccessStatus Status, string? FrameAncestors = null)
{
    public static ContentAccessDecision NotFound { get; } = new(ContentAccessStatus.NotFound);

    public static ContentAccessDecision Gone { get; } = new(ContentAccessStatus.Gone);

    public static ContentAccessDecision Forbidden { get; } = new(ContentAccessStatus.Forbidden);
}

/// <param name="ContentDomain">The content-only domain, such as <c>kursvia-content.com</c>.</param>
/// <param name="AppOrigin">The app's origin, which may always frame content, such as <c>https://kursvia.com</c>.</param>
public sealed record ContentAccessOptions(string ContentDomain, string AppOrigin);

/// <summary>
/// Answers nginx's question before it serves a label's page (CNT-005, CNT-012): is the label live, may the player
/// start (launch token, PLY-004), and which sites may frame it (CNT-006).
/// </summary>
public sealed class ContentAccess(ILabelDirectory labels, IEmbeddersReader embedders, ILaunchTokens tokens, IClock clock, ContentAccessOptions options)
{
    public const string PlayerPath = "/_p/launch.html";

    private readonly string _suffix = "." + options.ContentDomain.ToLowerInvariant();

    public async Task<ContentAccessDecision> CheckAsync(string? host, string? uri, CancellationToken cancellationToken)
    {
        if (LabelOf(host) is not { } label)
        {
            return ContentAccessDecision.NotFound;
        }

        switch (await labels.FindStateAsync(label, cancellationToken).ConfigureAwait(false))
        {
            case PackageState.Ready:
                break;
            case PackageState.Disabled:
                return ContentAccessDecision.Gone;
            default:
                return ContentAccessDecision.NotFound;
        }

        var (path, query) = Split(uri ?? "/");
        if (string.Equals(path, PlayerPath, StringComparison.Ordinal)
            && (TokenOf(query) is not { } token || tokens.Verify(token, label, clock.UtcNow) is null))
        {
            return ContentAccessDecision.Forbidden;
        }

        var origins = await embedders.AllowedOriginsAsync(label, cancellationToken).ConfigureAwait(false);
        return new ContentAccessDecision(ContentAccessStatus.Allowed, string.Join(' ', new[] { options.AppOrigin }.Concat(origins).Distinct(StringComparer.Ordinal)));
    }

    private ContentLabel? LabelOf(string? host)
    {
        var name = (host ?? string.Empty).Trim().ToLowerInvariant();
        var colon = name.LastIndexOf(':');
        if (colon >= 0)
        {
            name = name[..colon];
        }

        if (!name.EndsWith(_suffix, StringComparison.Ordinal))
        {
            return null;
        }

        return ContentLabel.TryParse(name[..^_suffix.Length], out var label) ? label : null;
    }

    private static (string Path, string Query) Split(string uri)
    {
        var q = uri.IndexOf('?', StringComparison.Ordinal);
        return q < 0 ? (uri, string.Empty) : (uri[..q], uri[(q + 1)..]);
    }

    private static string? TokenOf(string query)
    {
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0 && pair[..eq] == "t")
            {
                return Uri.UnescapeDataString(pair[(eq + 1)..]);
            }
        }

        return null;
    }
}
