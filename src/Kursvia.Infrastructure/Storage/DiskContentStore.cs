using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Storage;

public sealed class ContentStoreOptions
{
    public const string Section = "Content";

    /// <summary>The content root nginx serves read-only (/srv/content on the VM). Must be on the same file system as the work directory.</summary>
    public string Root { get; set; } = string.Empty;
}

/// <summary>
/// Published versions on disk, one directory per label (PIP-013). Publishing is a single rename on the same file system,
/// so nginx sees a label either complete or not at all; a move across file systems fails instead of copying.
/// </summary>
public sealed class DiskContentStore(IOptions<ContentStoreOptions> options) : IContentStore
{
    public const UnixFileMode DirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>Where suspended labels are kept; its name can never be a label, so it is never served.</summary>
    public const string SuspendedFolder = ".suspended";

    public const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private readonly string _root = Path.GetFullPath(options.Value.Root);

    public Task PublishAsync(string checkedDirectory, ContentLabel label, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(checkedDirectory);
        cancellationToken.ThrowIfCancellationRequested();

        var target = PathOf(label);
        if (Directory.Exists(target))
        {
            throw new IOException($"Label {label} is already published.");
        }

        SetModes(checkedDirectory);
        Directory.CreateDirectory(_root);
        Directory.Move(checkedDirectory, target);
        return Task.CompletedTask;
    }

    public bool Exists(ContentLabel label) => Directory.Exists(PathOf(label));

    public IReadOnlyList<(string RelativePath, string FullPath)> ListFiles(ContentLabel label)
    {
        var root = PathOf(label);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => (Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'), f))
            .ToList();
    }

    public Task SuspendAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var target = PathOf(label);
        if (!Directory.Exists(target))
        {
            return Task.CompletedTask;
        }

        var suspended = Path.Combine(_root, SuspendedFolder);
        Directory.CreateDirectory(suspended);
        var destination = Path.Combine(suspended, label.Value);
        if (Directory.Exists(destination))
        {
            Directory.Delete(destination, recursive: true);
        }

        Directory.Move(target, destination);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(ContentLabel label, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var target = PathOf(label);
        if (!Directory.Exists(target))
        {
            return Task.CompletedTask;
        }

        // Rename first so the label stops being served at once, then delete at leisure.
        var doomed = Path.Combine(_root, $".removing-{label}-{Guid.NewGuid():N}");
        Directory.Move(target, doomed);
        Directory.Delete(doomed, recursive: true);
        return Task.CompletedTask;
    }

    private string PathOf(ContentLabel label) => Path.Combine(_root, label.Value);

    private static void SetModes(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Kursvia runs on Linux; Windows has no Unix modes (development only).
        }

        File.SetUnixFileMode(directory, DirectoryMode);
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            entry.UnixFileMode = entry is DirectoryInfo ? DirectoryMode : FileMode;
        }
    }
}
