namespace Kursvia.Core.Tests.Specs;

/// <summary>
/// OPS-003. The rules themselves are verified on the VM (operations.md, Verification); these checks stop the script
/// losing one of its parts unnoticed.
/// </summary>
public class FirewallScriptTests
{
    private static string Script() => File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "firewall.sh"));

    private static string Unit() => File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "kursvia-firewall.service"));

    [Fact]
    public void Published_ports_accept_only_the_reverse_proxy()
    {
        var script = Script();

        Assert.Contains("PROXY=\"192.168.0.200\"", script, StringComparison.Ordinal);
        Assert.Contains("8080", script, StringComparison.Ordinal);
        Assert.Contains("8081", script, StringComparison.Ordinal);
        Assert.Contains("--ctorigdstport", script, StringComparison.Ordinal);
        Assert.Contains("DOCKER-USER", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Containers_reach_only_sql_server_and_clamav_on_the_lan()
    {
        var script = Script();

        Assert.Contains("192.168.0.110", script, StringComparison.Ordinal);
        Assert.Contains("1433", script, StringComparison.Ordinal);
        Assert.Contains("192.168.0.200", script, StringComparison.Ordinal);
        Assert.Contains("3310", script, StringComparison.Ordinal);
        foreach (var range in new[] { "10.0.0.0/8", "192.168.0.0/16", "169.254.0.0/16", "100.64.0.0/10" })
        {
            Assert.Contains(range, script, StringComparison.Ordinal);
        }

        Assert.Matches(@"(?s)ESTABLISHED,RELATED.*-j DROP", script);
    }

    [Fact]
    public void The_host_itself_may_not_open_connections_into_the_lan_except_dns()
    {
        var script = Script();

        Assert.Contains("OUTPUT", script, StringComparison.Ordinal);
        Assert.Contains("--dport 53", script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_script_is_strict_and_the_unit_runs_it_after_docker_at_boot()
    {
        Assert.Contains("set -euo pipefail", Script(), StringComparison.Ordinal);

        var unit = Unit();
        Assert.Contains("After=docker.service", unit, StringComparison.Ordinal);
        Assert.Contains("WantedBy=multi-user.target", unit, StringComparison.Ordinal);
        Assert.Contains("/opt/kursvia/deploy/firewall.sh", unit, StringComparison.Ordinal);
    }
}
