using System.Net.Sockets;
using System.Text;
using Kursvia.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Scanning;

public sealed class ClamAvOptions
{
    public const string Section = "ClamAv";

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 3310;

    public int TimeoutMs { get; set; } = 30_000;
}

/// <summary>
/// Scans with clamd's INSTREAM command over TCP (adapted from AgileDeck's ClamAvService). Never reports a stream as
/// clean unless clamd answered exactly "OK" (PIP-003); the size-limit answer is reported as such (PIP-007).
/// </summary>
public sealed partial class ClamAvScanner(IOptions<ClamAvOptions> options, ILogger<ClamAvScanner> logger) : IVirusScanner
{
    private const int ChunkSize = 64 * 1024;
    private readonly ClamAvOptions _options = options.Value;

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.TimeoutMs);

        string reply;
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(_options.Host, _options.Port, timeout.Token).ConfigureAwait(false);
            var stream = tcp.GetStream();

            await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token).ConfigureAwait(false);

            var buffer = new byte[4 + ChunkSize];
            int read;
            while ((read = await content.ReadAsync(buffer.AsMemory(4, ChunkSize), timeout.Token).ConfigureAwait(false)) > 0)
            {
                WriteLength(buffer, read);
                await stream.WriteAsync(buffer.AsMemory(0, 4 + read), timeout.Token).ConfigureAwait(false);
            }

            await stream.WriteAsync(new byte[4], timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);

            reply = await ReadReplyAsync(stream, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, _options.Host, _options.Port, "timed out");
            return new ScanResult.Failed("The virus scanner did not answer in time.");
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            // clamd closes the connection early when the size limit is hit; a reply may still have been sent.
            LogFailed(logger, _options.Host, _options.Port, ex.Message);
            return new ScanResult.Failed("The virus scanner could not be reached.");
        }

        return Interpret(reply);
    }

    private ScanResult Interpret(string reply)
    {
        if (reply == "stream: OK")
        {
            return ScanResult.Clean;
        }

        if (reply.StartsWith("stream: ", StringComparison.Ordinal) && reply.EndsWith(" FOUND", StringComparison.Ordinal))
        {
            var signature = reply["stream: ".Length..^" FOUND".Length].Trim();
            LogFound(logger, signature);
            return new ScanResult.Infected(signature);
        }

        if (reply.Contains("size limit exceeded", StringComparison.OrdinalIgnoreCase))
        {
            return new ScanResult.TooLarge();
        }

        LogFailed(logger, _options.Host, _options.Port, $"unexpected answer '{reply}'");
        return new ScanResult.Failed("The virus scanner gave an unexpected answer.");
    }

    private static async Task<string> ReadReplyAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 4096)
        {
            var n = await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (n == 0 || one[0] == 0)
            {
                break;
            }

            bytes.Add(one[0]);
        }

        return Encoding.ASCII.GetString([.. bytes]).Trim('\0', ' ', '\r', '\n', '\t');
    }

    private static void WriteLength(byte[] buffer, int length)
    {
        buffer[0] = (byte)(length >> 24);
        buffer[1] = (byte)(length >> 16);
        buffer[2] = (byte)(length >> 8);
        buffer[3] = (byte)length;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Virus scan failed at {Host}:{Port}: {Problem}")]
    private static partial void LogFailed(ILogger logger, string host, int port, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Virus scanner found {Signature}")]
    private static partial void LogFound(ILogger logger, string signature);
}
