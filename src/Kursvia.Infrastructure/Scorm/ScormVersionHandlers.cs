using System.Xml.Linq;
using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;

namespace Kursvia.Infrastructure.Scorm;

internal static class ManifestXml
{
    public static string? SchemaVersion(XDocument manifest) =>
        manifest.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "schemaversion")?.Value.Trim();

    public static bool DeclaresNamespace(XDocument manifest, string uri) =>
        manifest.Root?.Attributes().Any(a => a.IsNamespaceDeclaration && a.Value == uri) == true;
}

/// <summary>SCORM 1.2: schemaversion "1.2" or the adlcp_rootv1p2 namespace.</summary>
public sealed class Scorm12Handler : IScormVersionHandler
{
    private static readonly XNamespace Adlcp = "http://www.adlnet.org/xsd/adlcp_rootv1p2";

    public ScormVersion? Identify(XDocument manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return ManifestXml.SchemaVersion(manifest) == "1.2" || ManifestXml.DeclaresNamespace(manifest, Adlcp.NamespaceName)
            ? ScormVersion.Scorm12
            : null;
    }
}

/// <summary>SCORM 2004: the adlcp_v1p3 namespace; the edition comes from schemaversion (3rd edition when it is absent).</summary>
public sealed class Scorm2004Handler : IScormVersionHandler
{
    private static readonly XNamespace Adlcp = "http://www.adlnet.org/xsd/adlcp_v1p3";

    public ScormVersion? Identify(XDocument manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var schemaVersion = ManifestXml.SchemaVersion(manifest);
        if (!ManifestXml.DeclaresNamespace(manifest, Adlcp.NamespaceName) && schemaVersion is not ("CAM 1.3" or "2004 3rd Edition" or "2004 4th Edition"))
        {
            return null;
        }

        return schemaVersion switch
        {
            "CAM 1.3" => ScormVersion.Scorm2004Edition2,
            "2004 3rd Edition" or null or "" => ScormVersion.Scorm2004Edition3,
            "2004 4th Edition" => ScormVersion.Scorm2004Edition4,
            _ => null,
        };
    }
}
