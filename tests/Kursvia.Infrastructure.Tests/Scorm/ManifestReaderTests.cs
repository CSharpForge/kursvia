using Kursvia.Core.Packages;
using Kursvia.Core.Abstractions;
using Kursvia.Infrastructure.Scorm;

namespace Kursvia.Infrastructure.Tests.Scorm;

/// <summary>
/// PIP-010 (manifest present, safe parsing, size cap), PIP-011 (version and edition), PIP-012 (launch hrefs and listed
/// files exist; no absolute launch URLs), PIP-016 (versions come from handlers).
/// </summary>
public sealed class ManifestReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));
    private readonly ManifestReader _reader = new([new Scorm12Handler(), new Scorm2004Handler()]);

    public ManifestReaderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ManifestReadResult Read(string? manifest, IEnumerable<string> files)
    {
        if (manifest is not null)
        {
            File.WriteAllText(Path.Combine(_root, "imsmanifest.xml"), manifest);
        }

        return _reader.Read(_root, files.ToHashSet(StringComparer.Ordinal));
    }

    private static string Refusal(ManifestReadResult result) => Assert.IsType<ManifestReadResult.Refused>(result).Reason;

    [Fact]
    public void A_scorm_12_package_is_read()
    {
        var manifest = Assert.IsType<ManifestReadResult.Read>(Read(Manifests.Scorm12, Manifests.Scorm12Files)).Manifest;

        Assert.Equal(ScormVersion.Scorm12, manifest.Version);
        Assert.Equal("Forklift basics", manifest.Title);
        var sco = Assert.Single(manifest.Scos);
        Assert.Equal("index_lms.html", sco.LaunchHref);
    }

    [Theory]
    [InlineData("CAM 1.3", ScormVersion.Scorm2004Edition2)]
    [InlineData("2004 3rd Edition", ScormVersion.Scorm2004Edition3)]
    [InlineData("2004 4th Edition", ScormVersion.Scorm2004Edition4)]
    public void Scorm_2004_editions_are_told_apart(string schemaVersion, ScormVersion expected)
    {
        var manifest = Assert.IsType<ManifestReadResult.Read>(Read(Manifests.Scorm2004(schemaVersion), Manifests.Scorm2004Files)).Manifest;

        Assert.Equal(expected, manifest.Version);
    }

    [Fact]
    public void Scos_come_in_organisation_order_with_base_and_query_kept()
    {
        var manifest = Assert.IsType<ManifestReadResult.Read>(Read(Manifests.Scorm2004("2004 4th Edition"), Manifests.Scorm2004Files)).Manifest;

        Assert.Equal("Onboarding 2027", manifest.Title);
        Assert.Equal(["Welcome", "Your first week"], manifest.Scos.Select(s => s.Title));
        Assert.Equal(["lessons/welcome.html?start=1", "lessons/week%20one.html"], manifest.Scos.Select(s => s.LaunchHref));
    }

    [Fact]
    public void A_missing_manifest_is_refused()
    {
        Assert.Contains("imsmanifest.xml", Refusal(Read(null, ["index.html"])), StringComparison.Ordinal);
    }

    [Fact]
    public void A_manifest_only_in_a_subfolder_does_not_count()
    {
        Directory.CreateDirectory(Path.Combine(_root, "course"));
        File.WriteAllText(Path.Combine(_root, "course", "imsmanifest.xml"), Manifests.Scorm12);

        Assert.Contains("top level", Refusal(_reader.Read(_root, new HashSet<string>(["course/imsmanifest.xml"]))), StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_xml_is_refused()
    {
        Assert.Contains("read", Refusal(Read("<manifest><unclosed></manifest>", ["imsmanifest.xml"])), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_document_type_declaration_is_refused_so_no_entity_tricks_run()
    {
        const string xxe = """
            <?xml version="1.0"?>
            <!DOCTYPE manifest [<!ENTITY x SYSTEM "file:///etc/passwd">]>
            <manifest><metadata><schemaversion>&x;</schemaversion></metadata></manifest>
            """;

        Assert.Contains("read", Refusal(Read(xxe, ["imsmanifest.xml"])), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_manifest_over_1_mb_is_refused()
    {
        var huge = Manifests.Scorm12.Replace("<title>Forklift basics</title>", "<title>" + new string('x', 1_100_000) + "</title>", StringComparison.Ordinal);

        Assert.Contains("1 MB", Refusal(Read(huge, Manifests.Scorm12Files)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.1")]
    [InlineData("2005 9th Edition")]
    public void An_unknown_version_is_refused(string schemaVersion)
    {
        var manifest = Manifests.Scorm12
            .Replace("<schemaversion>1.2</schemaversion>", $"<schemaversion>{schemaVersion}</schemaversion>", StringComparison.Ordinal)
            .Replace("adlcp_rootv1p2", "adlcp_other", StringComparison.Ordinal);

        Assert.Contains("SCORM 1.2 or 2004", Refusal(Read(manifest, Manifests.Scorm12Files)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_launch_file_that_is_missing_is_refused_and_named()
    {
        Assert.Contains("index_lms.html", Refusal(Read(Manifests.Scorm12, ["imsmanifest.xml", "story_content/user.js"])), StringComparison.Ordinal);
    }

    [Fact]
    public void A_listed_file_that_is_missing_is_refused_and_named()
    {
        Assert.Contains("story_content/user.js", Refusal(Read(Manifests.Scorm12, ["imsmanifest.xml", "index_lms.html"])), StringComparison.Ordinal);
    }

    [Fact]
    public void File_names_must_match_exactly_including_case()
    {
        Assert.Contains("index_lms.html", Refusal(Read(Manifests.Scorm12, ["imsmanifest.xml", "Index_LMS.html", "story_content/user.js"])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://evil.example/lesson.html")]
    [InlineData("//evil.example/lesson.html")]
    [InlineData("javascript:alert(1)")]
    [InlineData("../outside.html")]
    public void A_launch_address_outside_the_package_is_refused(string href)
    {
        var manifest = Manifests.Scorm12.Replace("href=\"index_lms.html\">", $"href=\"{href}\">", StringComparison.Ordinal);

        Assert.Contains("outside", Refusal(Read(manifest, Manifests.Scorm12Files)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_package_with_nothing_to_launch_is_refused()
    {
        var manifest = Manifests.Scorm12.Replace("identifierref=\"res1\"", "identifierref=\"nothing\"", StringComparison.Ordinal);

        Assert.Contains("nothing to launch", Refusal(Read(manifest, Manifests.Scorm12Files)), StringComparison.OrdinalIgnoreCase);
    }
}
