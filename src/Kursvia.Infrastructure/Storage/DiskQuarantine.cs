using Kursvia.Core.Abstractions;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Where uploads wait (/srv/quarantine on the VM). Never served.</summary>
    public string QuarantineRoot { get; set; } = string.Empty;

    /// <summary>Scratch space for pipeline runs (/srv/work). Same file system as the content root.</summary>
    public string WorkRoot { get; set; } = string.Empty;
}

/// <summary>
/// Uploads on disk: <c>&lt;root&gt;/&lt;version id&gt;/upload.part</c> grows chunk by chunk, an incoming chunk waits in
/// <c>chunk.tmp</c> until accepted, and finishing renames the parts to <c>upload.zip</c> (UPL-004).
/// </summary>
public sealed class DiskQuarantine(IOptions<StorageOptions> options) : IQuarantine
{
    private readonly string _root = Path.GetFullPath(options.Value.QuarantineRoot);

    public Task CreateAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var dir = DirectoryOf(versionId);
        Directory.CreateDirectory(dir);
        File.Create(Path.Combine(dir, "upload.part")).Dispose();
        return Task.CompletedTask;
    }

    public async Task<long> ReceiveChunkAsync(Guid versionId, Stream data, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        var output = new FileStream(Path.Combine(DirectoryOf(versionId), "chunk.tmp"), FileMode.Create, FileAccess.Write, FileShare.None);
        await using (output.ConfigureAwait(false))
        {
            var buffer = new byte[81_920];
            long total = 0;
            while (total <= maxBytes)
            {
                var want = (int)Math.Min(buffer.Length, maxBytes + 1 - total);
                var read = await data.ReadAsync(buffer.AsMemory(0, want), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                total += read;
            }

            return total;
        }
    }

    public async Task AcceptChunkAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var dir = DirectoryOf(versionId);
        var chunk = Path.Combine(dir, "chunk.tmp");
        var input = File.OpenRead(chunk);
        await using (input.ConfigureAwait(false))
        {
            var output = new FileStream(Path.Combine(dir, "upload.part"), FileMode.Append, FileAccess.Write, FileShare.None);
            await using (output.ConfigureAwait(false))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }
        }

        File.Delete(chunk);
    }

    public Task DiscardChunkAsync(Guid versionId, CancellationToken cancellationToken)
    {
        File.Delete(Path.Combine(DirectoryOf(versionId), "chunk.tmp"));
        return Task.CompletedTask;
    }

    public async Task<byte[]> FinishAsync(Guid versionId, int headerBytes, CancellationToken cancellationToken)
    {
        var archive = ArchivePath(versionId);
        File.Move(Path.Combine(DirectoryOf(versionId), "upload.part"), archive, overwrite: true);

        var header = new byte[headerBytes];
        var input = File.OpenRead(archive);
        await using (input.ConfigureAwait(false))
        {
            var read = await input.ReadAtLeastAsync(header, headerBytes, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            return header[..read];
        }
    }

    public string ArchivePath(Guid versionId) => Path.Combine(DirectoryOf(versionId), "upload.zip");

    public Task DeleteAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var dir = DirectoryOf(versionId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        return Task.CompletedTask;
    }

    private string DirectoryOf(Guid versionId) => Path.Combine(_root, versionId.ToString("N"));
}

/// <summary>One scratch directory per version under the work root, emptied before each run.</summary>
public sealed class DiskWorkArea(IOptions<StorageOptions> options) : IWorkArea
{
    private readonly string _root = Path.GetFullPath(options.Value.WorkRoot);

    public string Prepare(Guid versionId)
    {
        Delete(versionId);
        var dir = DirectoryOf(versionId);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void Delete(Guid versionId)
    {
        var dir = DirectoryOf(versionId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private string DirectoryOf(Guid versionId) => Path.Combine(_root, versionId.ToString("N"));
}
