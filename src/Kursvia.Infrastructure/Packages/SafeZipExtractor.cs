using System.IO.Compression;
using System.Text;
using Kursvia.Core.Abstractions;
using Kursvia.Core.Pipeline;

namespace Kursvia.Infrastructure.Packages;

/// <summary>
/// Unpacks an upload only when no entry can escape the destination or exhaust the disk (PIP-004..006, PIP-017).
/// Every name is checked before anything is written; bytes are counted as they are written, never taken from headers.
/// A refused package leaves nothing behind.
/// </summary>
public sealed class SafeZipExtractor : IPackageExtractor
{
    /// <summary>Below this many unpacked bytes an entry is not judged by its compression ratio (small repetitive files are normal).</summary>
    public const long RatioCheckFloorBytes = 1024 * 1024;

    private const string ReservedPlayerFolder = "_p";

    public async Task<ExtractionResult> ExtractAsync(string archivePath, string destination, PipelineLimits limits, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        ArgumentException.ThrowIfNullOrEmpty(destination);
        ArgumentNullException.ThrowIfNull(limits);

        var root = Path.GetFullPath(destination);
        if (Directory.Exists(root) || File.Exists(root))
        {
            throw new IOException($"The extraction directory {root} already exists.");
        }

        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(archivePath);
        }
        catch (InvalidDataException)
        {
            return new ExtractionResult.Refused("The upload is not a valid zip file.");
        }

        using (archive)
        {
            var problem = CheckEntries(archive, root, limits);
            if (problem is not null)
            {
                return new ExtractionResult.Refused(problem);
            }

            Directory.CreateDirectory(root);
            try
            {
                var (files, refusal) = await WriteEntriesAsync(archive, root, limits, cancellationToken).ConfigureAwait(false);
                if (refusal is not null)
                {
                    Directory.Delete(root, recursive: true);
                    return new ExtractionResult.Refused(refusal);
                }

                return new ExtractionResult.Extracted(files);
            }
            catch (InvalidDataException)
            {
                Directory.Delete(root, recursive: true);
                return new ExtractionResult.Refused("The zip file is damaged: a file inside it does not match its own description.");
            }
            catch
            {
                Directory.Delete(root, recursive: true);
                throw;
            }
        }
    }

    private static string? CheckEntries(ZipArchive archive, string root, PipelineLimits limits)
    {
        if (archive.Entries.Count > limits.MaxEntries)
        {
            return $"The package has more than {limits.MaxEntries:N0} files and folders.";
        }

        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;

            var nameProblem = CheckName(name, root);
            if (nameProblem is not null)
            {
                return nameProblem;
            }

            if (string.Equals(name.Split('/')[0], ReservedPlayerFolder, StringComparison.OrdinalIgnoreCase))
            {
                return "The folder _p/ is reserved for Kursvia's player. Rename it in your package and upload again.";
            }

            if (IsSymbolicLink(entry))
            {
                return $"{Display(name)} is a link to another file. Packages may not contain links.";
            }

            if (entry.IsEncrypted)
            {
                return $"{Display(name)} is encrypted (password-protected). Upload a zip without a password.";
            }

            var key = name.TrimEnd('/').Normalize(NormalizationForm.FormC).ToUpperInvariant();
            if (seen.TryGetValue(key, out var other))
            {
                return $"{Display(other)} and {Display(name)} have the same name apart from upper and lower case or accents. Rename one of them.";
            }

            seen[key] = name;
        }

        return null;
    }

    private static string? CheckName(string name, string root)
    {
        var refused = $"The file name \"{Display(name)}\" is not allowed in a package, because it could point outside the course folder.";

        if (name.Length == 0 || name[0] == '/' || name.Contains('\\', StringComparison.Ordinal) || name.Contains(':', StringComparison.Ordinal)
            || name.Any(c => char.IsControl(c)))
        {
            return refused;
        }

        var segments = name.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var isTrailingSlash = i == segments.Length - 1 && segments[i].Length == 0 && i > 0;
            if (!isTrailingSlash && (segments[i].Length == 0 || segments[i] is "." or ".."))
            {
                return refused;
            }
        }

        var full = Path.GetFullPath(Path.Combine(root, name));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? null : refused;
    }

    private static async Task<(List<PackageFile> Files, string? Refusal)> WriteEntriesAsync(
        ZipArchive archive, string root, PipelineLimits limits, CancellationToken cancellationToken)
    {
        var files = new List<PackageFile>();
        long total = 0;
        var buffer = new byte[81_920];

        foreach (var entry in archive.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            long written = 0;
            var input = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await using (output.ConfigureAwait(false))
                {
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        written += read;
                        total += read;

                        if (total > limits.MaxTotalBytes)
                        {
                            return (files, $"The package is larger than {ByteSize.Format(limits.MaxTotalBytes)} when unpacked.");
                        }

                        if (written > RatioCheckFloorBytes && written > Math.Max(entry.CompressedLength, 1) * limits.MaxCompressionRatio)
                        {
                            return (files, $"{Display(entry.FullName)} is compressed far more than normal files are (over {limits.MaxCompressionRatio}:1), which is how zip bombs work.");
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            // Deflate never makes data much bigger, so compressed bytes well beyond what was unpacked mean the entry's
            // declared size was understated and the rest of its data was silently skipped (PIP-006).
            if (entry.CompressedLength > (written + (written / 100)) + 1024)
            {
                return (files, $"The zip file is damaged: {Display(entry.FullName)} does not match its own description.");
            }

            files.Add(new PackageFile(entry.FullName, target, written));
        }

        return (files, null);
    }

    private static bool IsSymbolicLink(ZipArchiveEntry entry) => ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000;

    private static string Display(string name) =>
        new(name.Select(c => char.IsControl(c) ? '?' : c).Take(200).ToArray());
}
