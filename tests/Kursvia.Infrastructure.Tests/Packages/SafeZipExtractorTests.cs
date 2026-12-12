using Kursvia.Core.Abstractions;
using Kursvia.Core.Pipeline;
using Kursvia.Infrastructure.Packages;

namespace Kursvia.Infrastructure.Tests.Packages;

/// <summary>
/// PIP-004 (no path escapes), PIP-005 (links, encryption, entry count, size, ratio, case and Unicode collisions),
/// PIP-006 (real bytes are counted, never header sizes) and PIP-017 (the player's _p/ folder is reserved).
/// </summary>
public sealed class SafeZipExtractorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));
    private readonly SafeZipExtractor _extractor = new();

    private string Destination => Path.Combine(_root, "out");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private Task<ExtractionResult> Extract(ZipBuilder zip, PipelineLimits? limits = null) =>
        Extract(zip.WriteTo(_root), limits);

    private Task<ExtractionResult> Extract(string zipPath, PipelineLimits? limits = null) =>
        _extractor.ExtractAsync(zipPath, Destination, limits ?? PipelineLimits.Default, TestContext.Current.CancellationToken);

    private void AssertRefusedAndCleanedUp(ExtractionResult result, string expectedInReason)
    {
        var refused = Assert.IsType<ExtractionResult.Refused>(result);
        Assert.Contains(expectedInReason, refused.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Destination), "A refused package must leave nothing behind.");
        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")), "Nothing may be written outside the destination.");
    }

    [Fact]
    public async Task A_normal_package_is_extracted_with_forward_slash_paths()
    {
        var result = await Extract(new ZipBuilder()
            .Add("imsmanifest.xml", "<manifest/>")
            .Add("story_content/", [])
            .Add("story_content/user.js", "var a = 1;")
            .Add("index_lms.html", "<!doctype html>"));

        var files = Assert.IsType<ExtractionResult.Extracted>(result).Files;
        Assert.Equal(["imsmanifest.xml", "index_lms.html", "story_content/user.js"], files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));
        var js = files.Single(f => f.RelativePath == "story_content/user.js");
        Assert.Equal("var a = 1;", await File.ReadAllTextAsync(js.FullPath, TestContext.Current.CancellationToken));
        Assert.Equal(10, js.Length);
        Assert.StartsWith(Destination + Path.DirectorySeparatorChar, js.FullPath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../escaped.txt")]
    [InlineData("a/../../escaped.txt")]
    [InlineData("/etc/escaped.txt")]
    [InlineData("C:/escaped.txt")]
    [InlineData("c:escaped.txt")]
    [InlineData("a\\..\\..\\escaped.txt")]
    [InlineData("a/./b.txt")]
    [InlineData("a//b.txt")]
    [InlineData("a/b\u0000.txt")]
    [InlineData("a/b\u0007.txt")]
    public async Task Names_that_could_escape_or_confuse_are_refused(string name)
    {
        var result = await Extract(new ZipBuilder().Add("index.html", "ok").Add(name, "x"));

        AssertRefusedAndCleanedUp(result, "name");
    }

    [Fact]
    public async Task Symbolic_links_are_refused()
    {
        var result = await Extract(new ZipBuilder().Add("index.html", "ok").Symlink("story_content/link", "/etc/passwd"));

        AssertRefusedAndCleanedUp(result, "link");
    }

    [Fact]
    public async Task Encrypted_entries_are_refused()
    {
        var zip = new ZipBuilder().Add("index.html", "ok").WriteTo(_root);
        ZipBuilder.MarkEncrypted(zip);

        var result = await Extract(zip);

        AssertRefusedAndCleanedUp(result, "encrypted");
    }

    [Fact]
    public async Task Too_many_entries_are_refused()
    {
        var zip = new ZipBuilder();
        for (var i = 0; i < 4; i++)
        {
            zip.Add($"f{i}.txt", "x");
        }

        var result = await Extract(zip, PipelineLimits.Default with { MaxEntries = 3 });

        AssertRefusedAndCleanedUp(result, "files");
    }

    [Fact]
    public async Task More_unpacked_bytes_than_allowed_are_refused()
    {
        var random = new byte[300_000];
        new Random(1).NextBytes(random);

        var result = await Extract(
            new ZipBuilder().Add("a.bin.txt", random).Add("b.bin.txt", random),
            PipelineLimits.Default with { MaxTotalBytes = 500_000 });

        AssertRefusedAndCleanedUp(result, "unpacked");
    }

    [Fact]
    public async Task A_zip_bomb_entry_is_refused_by_its_compression_ratio()
    {
        var result = await Extract(new ZipBuilder().Add("index.html", "ok").Add("zeros.txt", new byte[20_000_000]));

        AssertRefusedAndCleanedUp(result, "compressed");
    }

    [Fact]
    public async Task Understated_header_sizes_do_not_let_more_bytes_through()
    {
        var random = new byte[2_000_000];
        new Random(2).NextBytes(random);
        var zip = new ZipBuilder().Add("big.txt", random).WriteTo(_root);
        ZipBuilder.UnderstateSizes(zip, declared: 100);

        var result = await Extract(zip, PipelineLimits.Default with { MaxTotalBytes = 1_000_000 });

        Assert.IsType<ExtractionResult.Refused>(result);
        Assert.False(Directory.Exists(Destination));
    }

    [Theory]
    [InlineData("Index.html", "index.html")]
    [InlineData("media/Clip.mp4", "MEDIA/clip.mp4")]
    [InlineData("caf\u00e9.html", "cafe\u0301.html")]
    public async Task Names_that_differ_only_by_case_or_unicode_form_are_refused(string first, string second)
    {
        var result = await Extract(new ZipBuilder().Add(first, "a").Add(second, "b"));

        AssertRefusedAndCleanedUp(result, "same name");
    }

    [Theory]
    [InlineData("_p/launch.html")]
    [InlineData("_P/launch.html")]
    [InlineData("_p/")]
    public async Task The_players_folder_is_reserved(string name)
    {
        var result = await Extract(new ZipBuilder().Add("index.html", "ok").Add(name, "x"));

        AssertRefusedAndCleanedUp(result, "_p");
    }

    [Fact]
    public async Task A_file_that_is_not_a_zip_is_refused()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "not.zip");
        await File.WriteAllTextAsync(path, "<html>not a zip</html>", TestContext.Current.CancellationToken);

        var result = await Extract(path);

        AssertRefusedAndCleanedUp(result, "zip");
    }

    [Fact]
    public async Task The_destination_must_not_exist_yet()
    {
        Directory.CreateDirectory(Destination);

        await Assert.ThrowsAsync<IOException>(() => Extract(new ZipBuilder().Add("index.html", "ok")));
    }
}
