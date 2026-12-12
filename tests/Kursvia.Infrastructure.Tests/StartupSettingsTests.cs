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
