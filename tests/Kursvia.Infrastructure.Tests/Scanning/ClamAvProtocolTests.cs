using System.Net;
using System.Net.Sockets;
using Kursvia.Core.Abstractions;
using Kursvia.Infrastructure.Scanning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Tests.Scanning;

/// <summary>
/// PIP-002 (FOUND rejects with the signature), PIP-003 (anything but OK/FOUND is a failed scan, never clean) and
/// PIP-007 (the size-limit answer is reported, not treated as clean), against a fake clamd.
/// </summary>
public class ClamAvProtocolTests
{
    private static ClamAvScanner Scanner(int port, int timeoutMs = 3000) =>
        new(Options.Create(new ClamAvOptions { Host = "127.0.0.1", Port = port, TimeoutMs = timeoutMs }), NullLogger<ClamAvScanner>.Instance);

    private static MemoryStream Bytes(int length) => new(Enumerable.Range(0, length).Select(i => (byte)(i % 251)).ToArray());

    [Fact]
    public async Task An_ok_answer_is_clean()
    {
        await using var clamd = new FakeClamd("stream: OK");

        var result = await Scanner(clamd.Port).ScanAsync(Bytes(10), TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.CleanResult>(result);
    }

    [Fact]
    public async Task A_found_answer_is_infected_with_the_signature_name()
    {
        await using var clamd = new FakeClamd("stream: Win.Test.EICAR_HDB-1 FOUND");

        var result = await Scanner(clamd.Port).ScanAsync(Bytes(10), TestContext.Current.CancellationToken);

        var infected = Assert.IsType<ScanResult.Infected>(result);
        Assert.Equal("Win.Test.EICAR_HDB-1", infected.Signature);
    }

    [Fact]
    public async Task The_size_limit_answer_is_too_large_not_clean()
    {
        await using var clamd = new FakeClamd("INSTREAM size limit exceeded. ERROR");

        var result = await Scanner(clamd.Port).ScanAsync(Bytes(10), TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.TooLarge>(result);
    }

    [Theory]
    [InlineData("stream: lstat() failed: No such file. ERROR")]
    [InlineData("UNKNOWN COMMAND")]
    [InlineData("")]
    [InlineData("stream: OKAY")]
    public async Task Any_other_answer_is_a_failed_scan(string reply)
    {
        await using var clamd = new FakeClamd(reply);

        var result = await Scanner(clamd.Port).ScanAsync(Bytes(10), TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.Failed>(result);
    }

    [Fact]
    public async Task An_unreachable_scanner_is_a_failed_scan()
    {
        int freePort;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            freePort = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var result = await Scanner(freePort).ScanAsync(Bytes(10), TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.Failed>(result);
    }

    [Fact]
    public async Task A_scanner_that_never_answers_times_out_as_a_failed_scan()
    {
        await using var clamd = new FakeClamd(reply: null);

        var result = await Scanner(clamd.Port, timeoutMs: 500).ScanAsync(Bytes(10), TestContext.Current.CancellationToken);

        Assert.IsType<ScanResult.Failed>(result);
    }

    [Fact]
    public async Task The_stream_is_sent_as_length_prefixed_chunks_ending_with_an_empty_one()
    {
        await using var clamd = new FakeClamd("stream: OK");
        using var content = Bytes(150_000);

        await Scanner(clamd.Port).ScanAsync(content, TestContext.Current.CancellationToken);

        Assert.Equal("zINSTREAM", clamd.Command);
        Assert.Equal(0, clamd.ChunkLengths[^1]);
        Assert.All(clamd.ChunkLengths, l => Assert.InRange(l, 0, 65_536));
        Assert.Equal(content.ToArray(), clamd.Received.ToArray());
    }
}
