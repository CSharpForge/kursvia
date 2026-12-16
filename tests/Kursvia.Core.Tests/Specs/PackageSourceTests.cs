namespace Kursvia.Core.Tests.Specs;

/// <summary>
/// OPS-009: mailgate's client package comes only from its GitHub Packages feed, and the token that feed needs is an
/// environment variable, never part of the repository.
/// </summary>
public class PackageSourceTests
{
    [Fact]
    public void Only_Mailgate_packages_come_from_the_mailgate_feed_and_the_token_is_an_environment_variable()
    {
        var config = File.ReadAllText(Path.Combine(RepoPaths.Root, "nuget.config"));

        Assert.Contains("<clear />", config);
        Assert.Contains("<add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" />", config);
        Assert.Contains("https://nuget.pkg.github.com/CSharpForge/index.json", config);
        Assert.Contains("<packageSource key=\"mailgate\">", config);
        Assert.Contains("<package pattern=\"Mailgate.*\" />", config);
        Assert.Contains("value=\"%MAILGATE_PACKAGES_TOKEN%\"", config);
        Assert.DoesNotContain("ghp_", config);
        Assert.DoesNotContain("github_pat_", config);
    }
}
