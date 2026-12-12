using System.Text;
using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Tests.Pipeline;

/// <summary>PIP-008 (web files only, executables refused by content) and PIP-009 (no nested archives).</summary>
public class FileTypePolicyTests
{
    private static readonly byte[] Text = Encoding.ASCII.GetBytes("<!doctype html><html></html>");

    private readonly FileTypePolicy _policy = new();

    [Theory]
    [InlineData("index.html")]
    [InlineData("story_content/user.js")]
    [InlineData("res/STYLE.CSS")]
    [InlineData("imsmanifest.xml")]
    [InlineData("adlcp_rootv1p2.xsd")]
    [InlineData("media/clip.mp4")]
    [InlineData("media/voice.mp3")]
    [InlineData("fonts/open-sans.woff2")]
    [InlineData("img/photo.JPEG")]
    [InlineData("captions/en.vtt")]
    [InlineData("handout.pdf")]
    [InlineData("engine.wasm")]
    public void Web_assets_are_allowed(string path)
    {
        Assert.True(_policy.Evaluate(path, Text).IsAllowed);
    }

    [Theory]
    [InlineData("media/intro.exe")]
    [InlineData("tools/run.bat")]
    [InlineData("server/index.php")]
    [InlineData("server/page.aspx")]
    [InlineData("server/page.jsp")]
    [InlineData("install.sh")]
    [InlineData("script.ps1")]
    [InlineData("lib/app.dll")]
    [InlineData("applet.jar")]
    [InlineData("player.swf")]
    [InlineData("README")]
    [InlineData(".htaccess")]
    public void Anything_else_is_refused_and_named(string path)
    {
        var verdict = _policy.Evaluate(path, Text);

        Assert.False(verdict.IsAllowed);
        Assert.Contains(path, verdict.Reason, StringComparison.Ordinal);
    }

    public static TheoryData<string, byte[]> ExecutableHeaders() => new()
    {
        { "ELF", [0x7F, 0x45, 0x4C, 0x46, 0x02, 0x01] },
        { "PE", [0x4D, 0x5A, 0x90, 0x00] },
        { "Mach-O 64", [0xCF, 0xFA, 0xED, 0xFE] },
        { "Mach-O 32", [0xCE, 0xFA, 0xED, 0xFE] },
        { "Mach-O big-endian", [0xFE, 0xED, 0xFA, 0xCF] },
    };

    [Theory]
    [MemberData(nameof(ExecutableHeaders))]
    public void A_program_renamed_to_an_allowed_extension_is_still_refused(string kind, byte[] header)
    {
        var verdict = _policy.Evaluate("story_content/user.js", header);

        Assert.False(verdict.IsAllowed, kind);
        Assert.Contains("program", verdict.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("extra/more.zip")]
    [InlineData("extra/more.7z")]
    [InlineData("extra/more.rar")]
    [InlineData("extra/more.tar")]
    [InlineData("extra/more.gz")]
    [InlineData("extra/more.tgz")]
    public void Nested_archives_are_refused_by_name(string path)
    {
        var verdict = _policy.Evaluate(path, Text);

        Assert.False(verdict.IsAllowed);
        Assert.Contains("archive", verdict.Reason, StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<string, byte[]> ArchiveHeaders() => new()
    {
        { "zip", [0x50, 0x4B, 0x03, 0x04] },
        { "7z", [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C] },
        { "rar", [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07] },
        { "gzip", [0x1F, 0x8B, 0x08] },
    };

    [Theory]
    [MemberData(nameof(ArchiveHeaders))]
    public void Nested_archives_are_refused_by_content(string kind, byte[] header)
    {
        var verdict = _policy.Evaluate("data/course.json", header);

        Assert.False(verdict.IsAllowed, kind);
        Assert.Contains("archive", verdict.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_short_or_empty_file_is_judged_by_its_name()
    {
        Assert.True(_policy.Evaluate("empty.css", []).IsAllowed);
        Assert.True(_policy.Evaluate("tiny.txt", [0x4D]).IsAllowed);
    }
}
