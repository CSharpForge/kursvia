using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml;
using System.Xml.Linq;
using Kursvia.Core.Abstractions;
using Kursvia.Core.Embeds;
using Kursvia.Core.Launch;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Dispatches;

public sealed record DispatchView(
    Guid Id, Guid PackageId, string? Name, DateTimeOffset? ExpiresAt, int? LaunchCap, IReadOnlyList<string>? AllowedOrigins, bool Enabled, int Launches, string PackageUrl);

public sealed record DispatchZip(string FileName, byte[] Bytes);

/// <summary>Owner-scoped management of dispatches and their zips (DSP-001, DSP-002, DSP-005).</summary>
public sealed class DispatchService(IPackageRepository packages, IDispatchRepository dispatches, IDispatchAssets assets, IClock clock, EmbedOptions options)
{
    public async Task<EmbedOutcome<DispatchView>> CreateAsync(Guid ownerId, Guid packageId, DispatchSettings settings, CancellationToken cancellationToken)
    {
        var package = await packages.FindPackageAsync(ownerId, packageId, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        Dispatch dispatch;
        try
        {
            dispatch = Dispatch.Create(Guid.NewGuid(), package.Id, settings, clock.UtcNow);
        }
        catch (ArgumentException ex)
        {
            return new(EmbedOutcomeKind.Invalid, Message: ex.Message);
        }

        dispatches.Add(dispatch);
        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, View(dispatch));
    }

    public async Task<EmbedOutcome<IReadOnlyList<DispatchView>>> ListAsync(Guid ownerId, Guid packageId, CancellationToken cancellationToken)
    {
        var package = await packages.FindPackageAsync(ownerId, packageId, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        var list = await dispatches.ListForPackageAsync(package.Id, cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, list.Select(View).ToList());
    }

    public async Task<EmbedOutcome<DispatchView>> UpdateAsync(Guid ownerId, Guid dispatchId, DispatchSettings settings, CancellationToken cancellationToken)
    {
        var dispatch = await dispatches.FindOwnedAsync(ownerId, dispatchId, cancellationToken).ConfigureAwait(false);
        if (dispatch is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        try
        {
            dispatch.Change(settings, clock.UtcNow);
        }
        catch (ArgumentException ex)
        {
            return new(EmbedOutcomeKind.Invalid, Message: ex.Message);
        }

        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, View(dispatch));
    }

    public async Task<EmbedOutcome<bool>> DeleteAsync(Guid ownerId, Guid dispatchId, CancellationToken cancellationToken)
    {
        var dispatch = await dispatches.FindOwnedAsync(ownerId, dispatchId, cancellationToken).ConfigureAwait(false);
        if (dispatch is null)
        {
            return new(EmbedOutcomeKind.NotFound);
        }

        dispatches.Remove(dispatch);
        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(EmbedOutcomeKind.Ok, true);
    }

    /// <summary>The dispatch zip for the live version's SCORM version, or null when not the owner's or nothing is live.</summary>
    public async Task<DispatchZip?> ZipAsync(Guid ownerId, Guid dispatchId, CancellationToken cancellationToken)
    {
        var dispatch = await dispatches.FindOwnedAsync(ownerId, dispatchId, cancellationToken).ConfigureAwait(false);
        if (dispatch is null)
        {
            return null;
        }

        var package = await packages.GetPackageAsync(dispatch.PackageId, cancellationToken).ConfigureAwait(false);
        var version = package.LiveVersionId is { } live ? await packages.GetVersionAsync(live, cancellationToken).ConfigureAwait(false) : null;
        if (version?.ScormVersion is not { } scorm)
        {
            return null;
        }

        return new DispatchZip($"kursvia-dispatch-{Slug(package.Title)}.zip", DispatchPackage.Build(dispatch.Id, package.Title, scorm, options, assets));
    }

    private static DispatchView View(Dispatch d) =>
        new(d.Id, d.PackageId, d.Name, d.ExpiresAt, d.LaunchCap, d.AllowedOrigins?.Origins, d.Enabled, d.LaunchCount, $"/api/dispatches/{d.Id}/package.zip");

    private static string Slug(string title)
    {
        var slug = new string(title.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        slug = slug.Trim('-');
        return slug.Length == 0 ? "course" : slug[..Math.Min(40, slug.Length)].TrimEnd('-');
    }
}

/// <summary>Builds a dispatch zip: a one-SCO manifest, the stub page, the stub script and scorm-again's CrossFrameLMS (DSP-002).</summary>
public static class DispatchPackage
{
    public static byte[] Build(Guid dispatchId, string title, ScormVersion scorm, EmbedOptions options, IDispatchAssets assets)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(assets);

        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "imsmanifest.xml", Encoding.UTF8.GetBytes(Manifest(dispatchId, title, scorm)));
            Add(archive, "index.html", Encoding.UTF8.GetBytes(Page(dispatchId, title, scorm, options)));
            Add(archive, "stub.js", assets.StubScript);
            Add(archive, "cross-frame-lms.min.js", assets.CrossFrameLms);
        }

        return zip.ToArray();
    }

    private static void Add(ZipArchive archive, string name, byte[] bytes)
    {
        using var entry = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
        entry.Write(bytes);
    }

    private static string Manifest(Guid dispatchId, string title, ScormVersion scorm)
    {
        var is12 = scorm == ScormVersion.Scorm12;
        XNamespace cp = is12 ? "http://www.imsproject.org/xsd/imscp_rootv1p1p2" : "http://www.imsglobal.org/xsd/imscp_v1p1";
        XNamespace adlcp = is12 ? "http://www.adlnet.org/xsd/adlcp_rootv1p2" : "http://www.adlnet.org/xsd/adlcp_v1p3";
        var schemaVersion = scorm switch
        {
            ScormVersion.Scorm12 => "1.2",
            ScormVersion.Scorm2004Edition2 => "CAM 1.3",
            ScormVersion.Scorm2004Edition3 => "2004 3rd Edition",
            _ => "2004 4th Edition",
        };

        var manifest = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(cp + "manifest",
                new XAttribute("identifier", $"kursvia-dispatch-{dispatchId:N}"),
                new XAttribute("version", "1"),
                new XAttribute(XNamespace.Xmlns + "adlcp", adlcp.NamespaceName),
                new XElement(cp + "metadata",
                    new XElement(cp + "schema", "ADL SCORM"),
                    new XElement(cp + "schemaversion", schemaVersion)),
                new XElement(cp + "organizations", new XAttribute("default", "kursvia"),
                    new XElement(cp + "organization", new XAttribute("identifier", "kursvia"),
                        new XElement(cp + "title", title),
                        new XElement(cp + "item", new XAttribute("identifier", "course"), new XAttribute("identifierref", "stub"),
                            new XElement(cp + "title", title)))),
                new XElement(cp + "resources",
                    new XElement(cp + "resource",
                        new XAttribute("identifier", "stub"),
                        new XAttribute("type", "webcontent"),
                        new XAttribute(adlcp + (is12 ? "scormtype" : "scormType"), "sco"),
                        new XAttribute("href", "index.html"),
                        new XElement(cp + "file", new XAttribute("href", "index.html")),
                        new XElement(cp + "file", new XAttribute("href", "stub.js")),
                        new XElement(cp + "file", new XAttribute("href", "cross-frame-lms.min.js"))))));

        using var text = new Utf8StringWriter();
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 }))
        {
            manifest.Save(writer);
        }

        return text.ToString();
    }

    private static string Page(Guid dispatchId, string title, ScormVersion scorm, EmbedOptions options)
    {
        var e = HtmlEncoder.Default;
        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <title>{{e.Encode(title)}}</title>
            <style>html, body { height: 100%; margin: 0; } #course { display: block; width: 100%; height: 100%; border: 0; } #status { margin: 0; padding: 2em; font: 16px/1.4 system-ui, sans-serif; }</style>
            <script src="cross-frame-lms.min.js"></script>
            <script id="kursvia" src="stub.js" defer data-app="{{e.Encode(options.AppOrigin)}}" data-dispatch="{{dispatchId}}" data-content-domain="{{e.Encode(options.ContentDomain)}}" data-scheme="{{e.Encode(options.ContentScheme)}}" data-version="{{(scorm == ScormVersion.Scorm12 ? "1.2" : "2004")}}"></script>
            </head>
            <body>
            <p id="status">Loading the course&hellip;</p>
            </body>
            </html>
            """;
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public Utf8StringWriter()
            : base(System.Globalization.CultureInfo.InvariantCulture)
        {
        }

        public override Encoding Encoding => Encoding.UTF8;
    }
}

public enum DispatchLaunchKind
{
    Ok,
    Refused,
}

public sealed record DispatchLaunchResult(DispatchLaunchKind Kind, string? Url = null, string? Origin = null, int Status = 200, string? Error = null);

/// <summary>Answers the stub's launch request with the live version's player and its exact origin (DSP-004, DSP-006, DSP-008).</summary>
public sealed class DispatchLauncher(IDispatchRepository dispatches, IPackageRepository packages, ILaunchTokens tokens, IClock clock, EmbedOptions options)
{
    public async Task<DispatchLaunchResult> LaunchAsync(Guid dispatchId, string? requestOrigin, CancellationToken cancellationToken)
    {
        var dispatch = await dispatches.FindAsync(dispatchId, cancellationToken).ConfigureAwait(false);
        if (dispatch is null)
        {
            return new(DispatchLaunchKind.Refused, Status: 404, Error: "This course link is not known to Kursvia.");
        }

        var now = clock.UtcNow;
        if (dispatch.Refusal(now, requestOrigin) is { } refusal)
        {
            return new(DispatchLaunchKind.Refused, Status: refusal.Status, Error: refusal.Message);
        }

        var package = await packages.GetPackageAsync(dispatch.PackageId, cancellationToken).ConfigureAwait(false);
        var version = package.LiveVersionId is { } live ? await packages.GetVersionAsync(live, cancellationToken).ConfigureAwait(false) : null;
        if (version is null || version.State != PackageState.Ready || version.Label is not { } label)
        {
            return version?.State == PackageState.Disabled
                ? new(DispatchLaunchKind.Refused, Status: 410, Error: "This course has been taken offline.")
                : new(DispatchLaunchKind.Refused, Status: 404, Error: "This course has no published version.");
        }

        var token = tokens.Issue(new LaunchGrant(
            label, LaunchMode.Dispatch, dispatch.Id, version.ScormVersion!.Value, version.LaunchHref!, options.AppOrigin, null,
            now + options.TokenLifetime, Dispatch.Normalise(requestOrigin)));
        dispatch.RecordLaunch();
        await packages.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var origin = $"{options.ContentScheme}://{label}.{options.ContentDomain}";
        return new(DispatchLaunchKind.Ok, $"{origin}/_p/launch.html?t={Uri.EscapeDataString(token)}", origin);
    }
}
