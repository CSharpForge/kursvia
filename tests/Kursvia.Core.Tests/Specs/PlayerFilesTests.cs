using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Kursvia.Core.Tests.Specs;

/// <summary>
/// player.md checks on the shipped files: PLY-001 (own files, no CDN), PLY-002 (both API names), PLY-003 (sandboxed SCO
/// frame), PLY-007 (report link), PLY-008 (vendored scorm-again byte-identical to the recorded release).
/// </summary>
public partial class PlayerFilesTests
{
    private static string PlayerDir => Path.Combine(RepoPaths.Root, "deploy", "content", "player");

    private static string Read(string relative) => File.ReadAllText(Path.Combine(PlayerDir, relative));

    [GeneratedRegex(@"<(script|link|img|iframe)[^>]+(src|href)=""([^""]*)""")]
    private static partial Regex ResourceRegex();

    [Fact]
    public void The_page_loads_only_its_own_files()
    {
        var page = Read("launch.html");
        var resources = ResourceRegex().Matches(page).Select(m => m.Groups[3].Value).ToList();

        Assert.NotEmpty(resources);
        Assert.All(resources, r => Assert.DoesNotMatch(@"^(https?:)?//", r));
        Assert.Contains("vendor/scorm-again/scorm-again.min.js", resources);
        Assert.Contains("player.js", resources);
    }

    [Fact]
    public void The_sco_runs_in_a_sandboxed_frame_without_top_navigation()
    {
        var page = Read("launch.html");
        var frame = Regex.Match(page, "<iframe[^>]*>").Value;

        Assert.Contains("sandbox=\"allow-scripts allow-same-origin allow-forms allow-popups allow-downloads\"", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("allow-top-navigation", page, StringComparison.Ordinal);
        Assert.Contains("title=", frame, StringComparison.Ordinal);
    }

    [Fact]
    public void The_page_has_a_report_link_that_opens_safely()
    {
        var page = Read("launch.html");
        var link = Regex.Match(page, "<a[^>]*id=\"report\"[^>]*>").Value;

        Assert.Contains("target=\"_blank\"", link, StringComparison.Ordinal);
        Assert.Contains("rel=\"noopener noreferrer\"", link, StringComparison.Ordinal);
    }

    [Fact]
    public void The_player_script_offers_both_scorm_api_names_and_never_loads_absolute_addresses()
    {
        var script = Read("player.js");

        Assert.Contains("window.API =", script, StringComparison.Ordinal);
        Assert.Contains("window.API_1484_11 =", script, StringComparison.Ordinal);
        Assert.Contains("Scorm12API", script, StringComparison.Ordinal);
        Assert.Contains("Scorm2004API", script, StringComparison.Ordinal);
        Assert.Contains("isRelativePath", script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_launch_path_is_resolved_from_the_package_root_not_the_players_folder()
    {
        Assert.Contains("frame.src = '/' + grant.h;", Read("player.js"), StringComparison.Ordinal);
    }

    [Fact]
    public void Embeds_send_an_anonymous_learner_id_kept_in_the_labels_storage()
    {
        var script = Read("player.js");

        Assert.Contains("localStorage", script, StringComparison.Ordinal);
        Assert.Contains("'kursvia.learner'", script, StringComparison.Ordinal);
        Assert.Contains("crypto.getRandomValues", script, StringComparison.Ordinal);
        Assert.Contains("&learner=", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Embeds_resume_saved_state_before_the_course_starts_without_cookies()
    {
        var script = Read("player.js");

        Assert.Contains("credentials: 'omit'", script, StringComparison.Ordinal);
        Assert.Contains("loadFromJSON(saved.cmi)", script, StringComparison.Ordinal);
        Assert.True(script.IndexOf("loadFromJSON(saved.cmi)", StringComparison.Ordinal) < script.LastIndexOf("start();", StringComparison.Ordinal),
            "The saved state must be loaded before the course frame starts.");
    }

    [Fact]
    public void Vendored_scorm_again_matches_its_recorded_release()
    {
        var vendor = Path.Combine(PlayerDir, "vendor", "scorm-again");
        var lines = File.ReadAllLines(Path.Combine(vendor, "VERSION")).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

        Assert.Contains(lines, l => l.StartsWith("version 3.7.0", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("integrity sha512-", StringComparison.Ordinal));
        var files = lines.Where(l => l.StartsWith("sha256 ", StringComparison.Ordinal)).Select(l => l.Split(' ')).ToList();
        Assert.Equal(4, files.Count);
        foreach (var parts in files)
        {
            var actual = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(vendor, parts[2]))));
            Assert.True(actual == parts[1], $"{parts[2]} does not match the recorded release.");
        }

        Assert.Contains("MIT License", File.ReadAllText(Path.Combine(vendor, "LICENSE")), StringComparison.Ordinal);
    }
}
