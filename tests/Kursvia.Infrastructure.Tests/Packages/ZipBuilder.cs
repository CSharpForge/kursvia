using System.IO.Compression;
using System.Text;

namespace Kursvia.Infrastructure.Tests.Packages;

/// <summary>Builds test zips on disk, including deliberately malformed and hostile ones.</summary>
internal sealed class ZipBuilder
{
    private readonly List<(string Name, byte[] Data, int? UnixMode)> _entries = [];

    public ZipBuilder Add(string name, string text) => Add(name, Encoding.UTF8.GetBytes(text));

    public ZipBuilder Add(string name, byte[] data, int? unixMode = null)
    {
        _entries.Add((name, data, unixMode));
        return this;
    }

    public ZipBuilder Symlink(string name, string target) => Add(name, Encoding.UTF8.GetBytes(target), unixMode: 0xA1FF);

    public string WriteTo(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (name, data, unixMode) in _entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                if (unixMode is { } mode)
                {
                    entry.ExternalAttributes = mode << 16;
                }

                using var stream = entry.Open();
                stream.Write(data);
            }
        }

        return path;
    }

    /// <summary>Sets the "encrypted" flag (general purpose bit 0) on every entry, in local and central headers.</summary>
    public static void MarkEncrypted(string zipPath) => PatchHeaders(zipPath, (bytes, local) =>
        bytes[local + (BitConverter.ToUInt32(bytes, local) == 0x04034b50 ? 6 : 8)] |= 0x01);

    /// <summary>Rewrites the declared uncompressed size of every entry to a small number, to test that real bytes are counted.</summary>
    public static void UnderstateSizes(string zipPath, uint declared) => PatchHeaders(zipPath, (bytes, at) =>
    {
        var offset = BitConverter.ToUInt32(bytes, at) == 0x04034b50 ? 22 : 24;
        BitConverter.GetBytes(declared).CopyTo(bytes, at + offset);
    });

    private static void PatchHeaders(string zipPath, Action<byte[], int> patch)
    {
        var bytes = File.ReadAllBytes(zipPath);
        for (var i = 0; i + 4 <= bytes.Length; i++)
        {
            var signature = BitConverter.ToUInt32(bytes, i);
            if (signature is 0x04034b50 or 0x02014b50)
            {
                patch(bytes, i);
            }
        }

        File.WriteAllBytes(zipPath, bytes);
    }
}
