using System.Xml;
using System.Xml.Linq;
using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Pipeline;

namespace Kursvia.Infrastructure.Scorm;

/// <summary>
/// Reads <c>imsmanifest.xml</c> safely (no DTDs, no resolver, 1 MB cap: PIP-010), identifies the SCORM version through
/// the registered handlers (PIP-011, PIP-016) and checks that every launch file and listed file is in the package,
/// with exactly matching names, and that nothing points outside it (PIP-012).
/// </summary>
public sealed class ManifestReader(IEnumerable<IScormVersionHandler> handlers) : IManifestReader
{
    public const string FileName = "imsmanifest.xml";
    public const long MaxBytes = 1024 * 1024;

    private static readonly XName XmlBase = XNamespace.Xml + "base";
    private readonly List<IScormVersionHandler> _handlers = handlers.ToList();

    public ManifestReadResult Read(string packageRoot, IReadOnlySet<string> files)
    {
        ArgumentException.ThrowIfNullOrEmpty(packageRoot);
        ArgumentNullException.ThrowIfNull(files);

        if (!files.Contains(FileName))
        {
            return Refuse(files.Any(f => f.EndsWith("/" + FileName, StringComparison.Ordinal))
                ? "imsmanifest.xml must be at the top level of the zip, not inside a folder. Zip the contents of the course folder, not the folder itself."
                : "The package has no imsmanifest.xml, so it is not a SCORM package.");
        }

        var path = Path.Combine(packageRoot, FileName);
        if (new FileInfo(path).Length > MaxBytes)
        {
            return Refuse("imsmanifest.xml is larger than 1 MB, which no real course needs.");
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * MaxBytes };
            using var reader = XmlReader.Create(path, settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return Refuse("imsmanifest.xml could not be read: it is not well-formed XML, or it uses a document type declaration, which Kursvia does not allow.");
        }

        foreach (var handler in _handlers)
        {
            if (handler.Identify(document) is { } version)
            {
                return ReadStructure(document, version, files);
            }
        }

        return Refuse("imsmanifest.xml does not declare SCORM 1.2 or 2004, the versions Kursvia hosts.");
    }

    private static ManifestReadResult ReadStructure(XDocument document, ScormVersion version, IReadOnlySet<string> files)
    {
        var root = document.Root!;
        var ns = root.Name.Namespace;
        var rootBase = (string?)root.Attribute(XmlBase) ?? string.Empty;

        var resourcesElement = root.Element(ns + "resources");
        var resourcesBase = rootBase + ((string?)resourcesElement?.Attribute(XmlBase) ?? string.Empty);
        var resources = resourcesElement?.Elements(ns + "resource")
            .Where(r => r.Attribute("identifier") is not null)
            .GroupBy(r => (string)r.Attribute("identifier")!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal) ?? [];

        // Every file a resource lists must be in the zip.
        foreach (var resource in resources.Values)
        {
            var resourceBase = resourcesBase + ((string?)resource.Attribute(XmlBase) ?? string.Empty);
            foreach (var file in resource.Elements(ns + "file"))
            {
                var problem = CheckInside(resourceBase + (string?)file.Attribute("href"), files, out _);
                if (problem is not null)
                {
                    return Refuse(problem);
                }
            }
        }

        var organizations = root.Element(ns + "organizations");
        var defaultId = (string?)organizations?.Attribute("default");
        var organization = organizations?.Elements(ns + "organization").FirstOrDefault(o => (string?)o.Attribute("identifier") == defaultId)
            ?? organizations?.Elements(ns + "organization").FirstOrDefault();

        var scos = new List<Sco>();
        foreach (var item in organization?.Descendants(ns + "item") ?? [])
        {
            var resourceId = (string?)item.Attribute("identifierref");
            if (resourceId is null || !resources.TryGetValue(resourceId, out var resource) || (string?)resource.Attribute("href") is not { Length: > 0 } href)
            {
                continue;
            }

            var launch = resourcesBase + ((string?)resource.Attribute(XmlBase) ?? string.Empty) + href;
            var problem = CheckInside(launch, files, out _);
            if (problem is not null)
            {
                return Refuse(problem);
            }

            var title = item.Element(ns + "title")?.Value.Trim();
            scos.Add(new Sco((string?)item.Attribute("identifier") ?? resourceId, string.IsNullOrEmpty(title) ? "Untitled" : title, launch));
        }

        if (scos.Count == 0)
        {
            return Refuse("The manifest has nothing to launch: no item points to a resource with a launch file.");
        }

        var courseTitle = organization?.Element(ns + "title")?.Value.Trim();
        return new ManifestReadResult.Read(new PackageManifest(version, string.IsNullOrEmpty(courseTitle) ? "Untitled course" : courseTitle, scos));
    }

    /// <summary>Checks that a manifest href is a relative path inside the package and names an existing file.</summary>
    private static string? CheckInside(string href, IReadOnlySet<string> files, out string path)
    {
        path = string.Empty;
        var outside = $"imsmanifest.xml points outside the package ({Shorten(href)}). Every file must be inside the zip.";

        if (href.StartsWith("//", StringComparison.Ordinal) || href.StartsWith('/') || Uri.TryCreate(href, UriKind.Absolute, out _)
            || href.Split('/')[0].Contains(':', StringComparison.Ordinal))
        {
            return outside;
        }

        var cut = href.IndexOfAny(['?', '#']);
        var raw = cut >= 0 ? href[..cut] : href;
        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(raw);
        }
        catch (UriFormatException)
        {
            return outside;
        }

        var segments = decoded.Split('/').Where(s => s is not ("" or ".")).ToList();
        if (segments.Count == 0 || segments.Contains(".."))
        {
            return outside;
        }

        path = string.Join('/', segments);
        return files.Contains(path)
            ? null
            : $"{path} is named in imsmanifest.xml but is not in the zip. File names must match exactly, including upper and lower case.";
    }

    private static string Shorten(string text) => text.Length <= 120 ? text : text[..120] + "…";

    private static ManifestReadResult.Refused Refuse(string reason) => new(reason);
}
