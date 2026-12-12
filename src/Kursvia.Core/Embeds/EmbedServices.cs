using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Kursvia.Core.Abstractions;
using Kursvia.Core.Launch;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Embeds;

/// <param name="AppOrigin">Kursvia's own origin, for launch URLs and the player's tracking calls.</param>
/// <param name="ContentDomain">The content-only domain; each label is a host under it.</param>
/// <param name="ContentScheme">"https" in production.</param>
/// <param name="TokenLifetime">How long a launch token opens the player (PLY-004).</param>
/// <param name="TrackingGrace">How long after expiry tracking still accepts a token (EMB-003).</param>
public sealed record EmbedOptions(string AppOrigin, string ContentDomain, string ContentScheme, TimeSpan TokenLifetime, TimeSpan TrackingGrace);

public enum EmbedOutcomeKind
{
    Ok,
    NotFound,
    Invalid,
}

public sealed record EmbedOutcome<T>(EmbedOutcomeKind Kind, T? Value = default, string? Message = null);

public sealed record EmbedView(Guid Id, Guid PackageId, string? Name, IReadOnlyList<string> AllowedSites, int Launches, string LaunchUrl, string Snippet);

/// <summary>Owner-scoped management of embeds (EMB-001, EMB-002 snippet, EMB-006).</summary>
public sealed class EmbedService(IPackageRepository packages, IEmbedRepository embeds, IClock clock, EmbedOptions options)
{
    public async Task<EmbedOutcome<EmbedView>> CreateAsync(Guid ownerId, Guid packageId, string? name, IEnumerable<string>? sites, CancellationToken cancellationToken)
    {
        var package = await packages.FindPackageAsync(ownerId, packageId, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        Embed embed;
        try
        {
            embed = Embed.Create(Guid.NewGuid(), package.Id, name, AllowedSites.Parse(sites), clock.UtcNow);
        }
        catch (ArgumentException ex)
        {
            return new(EmbedOutcomeKind.Invalid, Message: ex.Message);
        }

        embeds.Add(embed);
        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, View(embed, package));
    }

    public async Task<EmbedOutcome<IReadOnlyList<EmbedView>>> ListAsync(Guid ownerId, Guid packageId, CancellationToken cancellationToken)
    {
        var package = await packages.FindPackageAsync(ownerId, packageId, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        var list = await embeds.ListForPackageAsync(package.Id, cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, list.Select(e => View(e, package)).ToList());
    }

    public async Task<EmbedOutcome<EmbedView>> UpdateAsync(Guid ownerId, Guid embedId, string? name, IEnumerable<string>? sites, CancellationToken cancellationToken)
    {
        var embed = await embeds.FindOwnedAsync(ownerId, embedId, cancellationToken).ConfigureAwait(false);
        if (embed is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        try
        {
            embed.ChangeSites(AllowedSites.Parse(sites));
            embed.Rename(name);
        }
        catch (ArgumentException ex)
        {
            return new(EmbedOutcomeKind.Invalid, Message: ex.Message);
        }

        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, View(embed, await packages.GetPackageAsync(embed.PackageId, cancellationToken).ConfigureAwait(false)));
    }

    public async Task<EmbedOutcome<bool>> DeleteAsync(Guid ownerId, Guid embedId, CancellationToken cancellationToken)
    {
        var embed = await embeds.FindOwnedAsync(ownerId, embedId, cancellationToken).ConfigureAwait(false);
        if (embed is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        embeds.Remove(embed);
        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, true);
    }

    private EmbedView View(Embed embed, Package package)
    {
        var url = $"{options.AppOrigin}/e/{embed.Id}";
        var title = HtmlEncoder.Default.Encode(package.Title);
        var snippet = $"<iframe src=\"{url}\" title=\"{title}\" width=\"100%\" height=\"600\" allow=\"fullscreen\" loading=\"lazy\"></iframe>";
        return new EmbedView(embed.Id, embed.PackageId, embed.Name, embed.AllowedSites.Origins, embed.LaunchCount, url, snippet);
    }
}

public enum LaunchKind
{
    Redirect,
    Unavailable,
    InvalidLearner,
}

/// <param name="Status">The HTTP status for an unavailable or invalid launch.</param>
/// <param name="FrameAncestors">Who may frame the "not available" page: the embed's sites, or 'none'.</param>
public sealed record LaunchResult(LaunchKind Kind, string? Url = null, int Status = 302, string? FrameAncestors = null);

/// <summary>Turns <c>/e/{embed}</c> into the live version's player with a fresh token (EMB-002, EMB-004).</summary>
public sealed class EmbedLauncher(IEmbedRepository embeds, IPackageRepository packages, ILaunchTokens tokens, IClock clock, EmbedOptions options)
{
    public async Task<LaunchResult> LaunchAsync(Guid embedId, string? learner, CancellationToken cancellationToken)
    {
        var embed = await embeds.FindAsync(embedId, cancellationToken).ConfigureAwait(false);
        if (embed is null)
        {
            return new(LaunchKind.Unavailable, Status: 404, FrameAncestors: "'none'");
        }

        var frame = embed.AllowedSites.ToString();
        if (learner is not null && !LearnerKey.TryFromCustomer(learner, out _))
        {
            return new(LaunchKind.InvalidLearner, Status: 400, FrameAncestors: frame);
        }

        var package = await packages.GetPackageAsync(embed.PackageId, cancellationToken).ConfigureAwait(false);
        var version = package.LiveVersionId is { } live ? await packages.GetVersionAsync(live, cancellationToken).ConfigureAwait(false) : null;
        if (version is null || version.State != PackageState.Ready || version.Label is not { } label)
        {
            return new(LaunchKind.Unavailable, Status: version?.State == PackageState.Disabled ? 410 : 404, FrameAncestors: frame);
        }

        var now = clock.UtcNow;
        var token = tokens.Issue(new LaunchGrant(
            label, LaunchMode.Embed, embed.Id, version.ScormVersion!.Value, version.LaunchHref!, options.AppOrigin, learner, now + options.TokenLifetime));
        embed.RecordLaunch();
        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new(LaunchKind.Redirect, $"{options.ContentScheme}://{label}.{options.ContentDomain}/_p/launch.html?t={Uri.EscapeDataString(token)}");
    }
}

public enum TrackingKind
{
    Ok,
    Forbidden,
    Invalid,
}

/// <param name="AllowedOrigin">The label origin the response may be shared with (CORS), when the request was allowed.</param>
public sealed record TrackingResult(TrackingKind Kind, string? CmiJson = null, string? AllowedOrigin = null)
{
    public static TrackingResult Forbidden { get; } = new(TrackingKind.Forbidden);
}

/// <summary>Stores and returns learners' progress for embeds (EMB-003, EMB-004, EMB-007, EMB-008).</summary>
public sealed class Tracker(
    IEmbedRepository embeds,
    IAttemptRepository attempts,
    ILabelDirectory labels,
    IPackageRepository packages,
    ILaunchTokens tokens,
    IClock clock,
    EmbedOptions options)
{
    private const string Empty = "{}";

    public async Task<TrackingResult> CommitAsync(Guid embedId, string? token, string? origin, string? anonymousLearner, string body, CancellationToken cancellationToken)
    {
        var access = await AuthorizeAsync(embedId, token, origin, cancellationToken).ConfigureAwait(false);
        if (access is not { } a)
        {
            return TrackingResult.Forbidden;
        }

        if (Learner(a.Grant, anonymousLearner) is not { } learnerKey)
        {
            return new(TrackingKind.Invalid, AllowedOrigin: a.Origin);
        }

        var attempt = await attempts.FindAsync(embedId, a.Version.Id, learnerKey, cancellationToken).ConfigureAwait(false);
        var isNew = attempt is null;
        attempt ??= Attempt.Start(Guid.NewGuid(), embedId, a.Version.Id, learnerKey, clock.UtcNow);
        try
        {
            attempt.Record(body, a.Version.ScormVersion!.Value, clock.UtcNow);
        }
        catch (ArgumentException)
        {
            return new(TrackingKind.Invalid, AllowedOrigin: a.Origin);
        }

        if (isNew)
        {
            attempts.Add(attempt);
        }

        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(TrackingKind.Ok, AllowedOrigin: a.Origin);
    }

    public async Task<TrackingResult> LoadAsync(Guid embedId, string? token, string? origin, string? anonymousLearner, CancellationToken cancellationToken)
    {
        var access = await AuthorizeAsync(embedId, token, origin, cancellationToken).ConfigureAwait(false);
        if (access is not { } a)
        {
            return TrackingResult.Forbidden;
        }

        if (Learner(a.Grant, anonymousLearner) is not { } learnerKey)
        {
            return new(TrackingKind.Invalid, AllowedOrigin: a.Origin);
        }

        var attempt = await attempts.FindAsync(embedId, a.Version.Id, learnerKey, cancellationToken).ConfigureAwait(false);
        return new(TrackingKind.Ok, attempt?.CmiJson ?? Empty, a.Origin);
    }

    private static string? Learner(LaunchGrant grant, string? anonymous)
    {
        if (grant.Learner is { } customer)
        {
            return LearnerKey.TryFromCustomer(customer, out var key) ? key : null;
        }

        return LearnerKey.TryFromAnonymous(anonymous, out var anonymousKey) ? anonymousKey : null;
    }

    private async Task<(LaunchGrant Grant, PackageVersion Version, string Origin)?> AuthorizeAsync(
        Guid embedId, string? token, string? origin, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != options.ContentScheme
            || uri.AbsolutePath != "/" || uri.Query.Length > 0)
        {
            return null;
        }

        var host = uri.Host.ToLowerInvariant();
        var suffix = "." + options.ContentDomain;
        if (!host.EndsWith(suffix, StringComparison.Ordinal) || !ContentLabel.TryParse(host[..^suffix.Length], out var label))
        {
            return null;
        }

        var grant = tokens.Verify(token ?? string.Empty, label, clock.UtcNow - options.TrackingGrace);
        if (grant is null || grant.Mode != LaunchMode.Embed || grant.SourceId != embedId)
        {
            return null;
        }

        var embed = await embeds.FindAsync(embedId, cancellationToken).ConfigureAwait(false);
        var version = await labels.FindVersionAsync(label, cancellationToken).ConfigureAwait(false);
        if (embed is null || version is null || version.State != PackageState.Ready || version.PackageId != embed.PackageId)
        {
            return null;
        }

        var normalised = uri.IsDefaultPort ? $"{uri.Scheme}://{host}" : string.Create(CultureInfo.InvariantCulture, $"{uri.Scheme}://{host}:{uri.Port}");
        return (grant, version, normalised);
    }
}

public sealed record AttemptRow(string Learner, string Completion, string Success, decimal? Score, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt);

public sealed record EmbedResultsView(int Launches, int Attempts, int Completed, int Passed, int Failed, decimal? AverageScore, IReadOnlyList<AttemptRow> Recent);

/// <summary>What an embed's learners did, for its owner (EMB-005).</summary>
public sealed class EmbedResults(IEmbedRepository embeds, IAttemptRepository attempts)
{
    public const int RecentCount = 50;

    public async Task<EmbedResultsView?> GetAsync(Guid ownerId, Guid embedId, CancellationToken cancellationToken)
    {
        var embed = await embeds.FindOwnedAsync(ownerId, embedId, cancellationToken).ConfigureAwait(false);
        if (embed is null)
        {
            return null;
        }

        var all = await attempts.ListForEmbedAsync(embedId, null, cancellationToken).ConfigureAwait(false);
        var scores = all.Where(a => a.Score is not null).Select(a => a.Score!.Value).ToList();
        return new EmbedResultsView(
            embed.LaunchCount,
            all.Count,
            all.Count(a => a.Completion == "completed"),
            all.Count(a => a.Success == "passed"),
            all.Count(a => a.Success == "failed"),
            scores.Count == 0 ? null : Math.Round(scores.Average(), 2),
            all.Take(RecentCount).Select(Row).ToList());
    }

    public async Task<string?> CsvAsync(Guid ownerId, Guid embedId, CancellationToken cancellationToken)
    {
        if (await embeds.FindOwnedAsync(ownerId, embedId, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        var csv = new StringBuilder("learner,completion,success,score,started,updated\n");
        foreach (var row in (await attempts.ListForEmbedAsync(embedId, null, cancellationToken).ConfigureAwait(false)).Select(Row))
        {
            csv.Append(Cell(row.Learner)).Append(',')
                .Append(Cell(row.Completion)).Append(',')
                .Append(Cell(row.Success)).Append(',')
                .Append(row.Score?.ToString("0.####", CultureInfo.InvariantCulture)).Append(',')
                .Append(row.StartedAt.ToString("O", CultureInfo.InvariantCulture)).Append(',')
                .Append(row.UpdatedAt.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
        }

        return csv.ToString();
    }

    private static AttemptRow Row(Attempt a) => new(
        a.LearnerKey.StartsWith("u:", StringComparison.Ordinal) ? a.LearnerKey[2..] : "anonymous " + a.LearnerKey[2..Math.Min(8, a.LearnerKey.Length)],
        a.Completion, a.Success, a.Score, a.CreatedAt, a.UpdatedAt);

    /// <summary>Quotes when needed and defuses spreadsheet formulas (leading = + - @).</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
