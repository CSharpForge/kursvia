using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kursvia.Infrastructure.Tests;

/// <summary>OPS-007: a missing required setting stops startup and names the setting.</summary>
public class StartupSettingsTests
{
    private static readonly Dictionary<string, string?> Complete = new()
    {
        ["ConnectionStrings:Kursvia"] = "Server=x;Database=y",
        ["Storage:QuarantineRoot"] = "/srv/quarantine",
        ["Storage:WorkRoot"] = "/srv/work",
        ["Content:Root"] = "/srv/content",
    };

    [Fact]
    public void Complete_settings_register_the_services()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(Complete).Build();

        new ServiceCollection().AddKursviaCore(config);
    }

    [Theory]
    [InlineData("ConnectionStrings:Kursvia")]
    [InlineData("Storage:QuarantineRoot")]
    [InlineData("Storage:WorkRoot")]
    [InlineData("Content:Root")]
    public void A_missing_setting_is_named(string missing)
    {
        var settings = new Dictionary<string, string?>(Complete) { [missing] = null };
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var ex = Assert.Throws<MissingSettingException>(() => new ServiceCollection().AddKursviaCore(config));
        Assert.Equal(missing, ex.Setting);
    }
}

/// <summary>OPS-007 for the web app's content settings, including a signing key that is too short or not base64.</summary>
public class ContentAccessSettingsTests
{
    private static readonly Dictionary<string, string?> Complete = new()
    {
        ["Content:Domain"] = "kursvia-content.test",
        ["App:Origin"] = "https://kursvia.test",
        ["Launch:SigningKey"] = Convert.ToBase64String(new byte[32]),
    };

    [Fact]
    public void Complete_settings_register()
    {
        new ServiceCollection().AddKursviaContentAccess(new ConfigurationBuilder().AddInMemoryCollection(Complete).Build());
    }

    [Theory]
    [InlineData("Content:Domain", null)]
    [InlineData("App:Origin", null)]
    [InlineData("Launch:SigningKey", null)]
    [InlineData("Launch:SigningKey", "not base64!")]
    [InlineData("Launch:SigningKey", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void A_missing_or_unusable_setting_is_named(string key, string? value)
    {
        var settings = new Dictionary<string, string?>(Complete) { [key] = value };

        var ex = Assert.Throws<MissingSettingException>(() =>
            new ServiceCollection().AddKursviaContentAccess(new ConfigurationBuilder().AddInMemoryCollection(settings).Build()));
        Assert.Equal(key, ex.Setting);
    }
}
