using System.Text.RegularExpressions;

namespace Kursvia.Core.Tests.Specs;

/// <summary>
/// Keeps docs/specs honest. These fail when a spec and the code drift apart: the fix is to update the spec (and the
/// tests it cites) in the same change as the code, never to weaken these checks. See docs/specs/README.md.
/// </summary>
public partial class SpecConsistencyTests
{
    private static readonly string[] RequiredSections =
    [
        "## Purpose", "## Requirements", "## Behaviour and edge cases", "## Security and privacy notes",
        "## Configuration", "## Verification", "## Known limitations", "## Change log",
    ];

    public static TheoryData<string> SpecNames() => new(SpecList());

    private static List<string> SpecList() =>
        Directory.EnumerateFiles(RepoPaths.Specs, "*.md")
            .Select(f => Path.GetFileName(f)!)
            .Where(n => n is not ("README.md" or "SPEC-TEMPLATE.md"))
            .Order(StringComparer.Ordinal)
            .ToList();

    private static string Read(string name) =>
        File.ReadAllText(Path.Combine(RepoPaths.Specs, name)).ReplaceLineEndings("\n");

    private static HashSet<string> TestClassNames() =>
        RepoPaths.Files("tests", "*.cs")
            .SelectMany(f => ClassRegex().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

    private static string StatusOf(string text) => StatusRegex().Match(text).Groups[1].Value;

    [GeneratedRegex(@"\bclass\s+([A-Za-z0-9_]+)")]
    private static partial Regex ClassRegex();

    [GeneratedRegex(@"^- \*\*([A-Z]{2,4}-\d{3})\*\*(.*)$", RegexOptions.Multiline)]
    private static partial Regex RequirementRegex();

    [GeneratedRegex(@"(?m)^Status: (Draft|Implemented|Deprecated)\s*$")]
    private static partial Regex StatusRegex();

    [GeneratedRegex(@"(?m)^ID prefix: ([A-Z]{2,4})\s*$")]
    private static partial Regex PrefixRegex();

    [Fact]
    public void Every_spec_is_listed_in_the_index()
    {
        var readme = Read("README.md");
        var specs = SpecList();

        Assert.NotEmpty(specs);
        Assert.All(specs, s => Assert.True(readme.Contains($"]({s})", StringComparison.Ordinal), $"{s} is not listed in docs/specs/README.md"));
    }

    [Theory]
    [MemberData(nameof(SpecNames))]
    public void Every_spec_has_the_required_header_and_sections(string name)
    {
        var text = Read(name);

        Assert.StartsWith("# Spec: ", text, StringComparison.Ordinal);
        Assert.Matches(StatusRegex(), text);
        Assert.Matches(PrefixRegex(), text);
        foreach (var section in RequiredSections)
        {
            Assert.True(text.Contains(section + "\n", StringComparison.Ordinal), $"{name} lacks the section '{section}'");
        }
    }

    [Theory]
    [MemberData(nameof(SpecNames))]
    public void Every_requirement_uses_the_specs_prefix_and_names_its_tests(string name)
    {
        var text = Read(name);
        var prefix = PrefixRegex().Match(text).Groups[1].Value;
        var isDraft = StatusOf(text) == "Draft";
        var requirements = RequirementRegex().Matches(text);
        var known = TestClassNames();

        Assert.NotEmpty(requirements);
        foreach (Match r in requirements)
        {
            var id = r.Groups[1].Value;
            Assert.True(id.StartsWith(prefix + "-", StringComparison.Ordinal), $"{name}: {id} does not use the prefix {prefix}");

            var split = r.Groups[2].Value.Split("— tests:", 2);
            Assert.True(split.Length == 2, $"{name}: {id} must end with '— tests: <classes, manual or pending>'");

            var cited = split[1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Assert.NotEmpty(cited);
            foreach (var test in cited)
            {
                if (test == "pending")
                {
                    Assert.True(isDraft, $"{name}: {id} still says 'pending', but only a Draft spec may have untested requirements.");
                    continue;
                }

                Assert.True(
                    test == "manual" || known.Contains(test),
                    $"{name}: {id} cites '{test}', which is not a test class in tests/. Rename it in the spec or write the test.");
            }
        }
    }

    [Fact]
    public void Requirement_ids_are_unique_across_all_specs()
    {
        var duplicates = SpecList()
            .SelectMany(s => RequirementRegex().Matches(Read(s)).Select(m => m.Groups[1].Value))
            .GroupBy(i => i, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.True(duplicates.Count == 0, "Duplicate requirement ids: " + string.Join(", ", duplicates));
    }

    [Fact]
    public void Each_spec_has_its_own_prefix()
    {
        var duplicates = SpecList()
            .GroupBy(s => PrefixRegex().Match(Read(s)).Groups[1].Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g)}")
            .ToList();

        Assert.True(duplicates.Count == 0, "Prefixes used by more than one spec: " + string.Join("; ", duplicates));
    }

    [Fact]
    public void Every_controller_is_named_in_a_spec()
    {
        var allSpecs = string.Join("\n", SpecList().Select(Read));
        var missing = RepoPaths.Files(Path.Combine("src", "Kursvia.Web", "Controllers"), "*Controller.cs")
            .Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(c => !allSpecs.Contains(c, StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0, "Controllers not named in any spec (a new feature needs a spec): " + string.Join(", ", missing));
    }

    [Theory]
    [MemberData(nameof(SpecNames))]
    public void Every_spec_has_a_dated_change_log_entry(string name)
    {
        var log = Read(name).Split("## Change log", 2)[1];

        Assert.Matches(@"(?m)^- 20\d\d-\d\d-\d\d: .+", log);
    }

    [Fact]
    public void The_template_has_the_sections_the_checks_require()
    {
        var template = Read("SPEC-TEMPLATE.md");

        Assert.All(RequiredSections, s => Assert.Contains(s, template, StringComparison.Ordinal));
    }
}
