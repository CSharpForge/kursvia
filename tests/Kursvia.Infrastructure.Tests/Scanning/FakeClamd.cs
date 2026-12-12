using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Kursvia.Infrastructure.Tests.Scanning;

/// <summary>
/// A one-connection stand-in for clamd: records the INSTREAM request and answers with a fixed reply (or not at all),
/// so protocol handling can be tested without the real scanner.
/// </summary>
internal sealed class FakeClamd : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Task _serving;

    public FakeClamd(string? reply)
    {
        _listener.Start();
        _serving = ServeAsync(reply);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string Command { get; private set; } = string.Empty;

    public List<int> ChunkLengths { get; } = [];

    public MemoryStream Received { get; } = new();

    private async Task ServeAsync(string? reply)
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
            var stream = client.GetStream();

            var command = new List<byte>();
            int b;
            while ((b = stream.ReadByte()) > 0)
            {
                command.Add((byte)b);
            }

            Command = Encoding.ASCII.GetString([.. command]);

            var lengthBytes = new byte[4];
            while (true)
            {
                await stream.ReadExactlyAsync(lengthBytes).ConfigureAwait(false);
                var length = (lengthBytes[0] << 24) | (lengthBytes[1] << 16) | (lengthBytes[2] << 8) | lengthBytes[3];
                ChunkLengths.Add(length);
                if (length == 0)
                {
                    break;
                }

                var chunk = new byte[length];
                await stream.ReadExactlyAsync(chunk).ConfigureAwait(false);
                Received.Write(chunk);
            }

            if (reply is null)
            {
                await Task.Delay(Timeout.Infinite, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                return;
            }

            await stream.WriteAsync(Encoding.ASCII.GetBytes(reply + "\0")).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or TimeoutException or EndOfStreamException)
        {
            // The client went away; nothing to record.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        _listener.Dispose();
        await Task.WhenAny(_serving, Task.Delay(2000)).ConfigureAwait(false);
    }
}
