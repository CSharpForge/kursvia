namespace Kursvia.Core.Pipeline;

/// <summary>The decision about one file.</summary>
public sealed record FileVerdict(bool IsAllowed, string Reason)
{
    public static FileVerdict Allowed { get; } = new(true, string.Empty);

    public static FileVerdict Refused(string reason) => new(false, reason);
}

/// <summary>Decides whether one file may be part of a published package.</summary>
public interface IFileTypePolicy
{
    FileVerdict Evaluate(string relativePath, ReadOnlySpan<byte> header);
}

/// <summary>
/// Which files a package may contain: web assets only, by extension (PIP-008), never a program whatever its name, and
/// never a nested archive (PIP-009). Pure: the caller passes the first bytes of the file.
/// </summary>
public sealed class FileTypePolicy : IFileTypePolicy
{
    /// <summary>How many leading bytes <see cref="Evaluate"/> looks at.</summary>
    public const int HeaderLength = 8;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "html", "htm", "js", "mjs", "css", "json", "xml", "xsd", "dtd", "txt", "vtt", "srt", "csv", "md",
        "svg", "png", "jpg", "jpeg", "gif", "webp", "avif", "ico", "bmp",
        "woff", "woff2", "ttf", "otf", "eot",
        "mp3", "m4a", "aac", "wav", "ogg", "oga", "mp4", "m4v", "webm", "ogv",
        "pdf", "wasm",
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "zip", "7z", "rar", "tar", "gz", "tgz", "bz2", "xz",
    };

    private static readonly byte[][] ProgramHeaders =
    [
        [0x7F, 0x45, 0x4C, 0x46], // ELF
        [0x4D, 0x5A],             // PE / DOS "MZ"
        [0xCF, 0xFA, 0xED, 0xFE], // Mach-O 64, little-endian
        [0xCE, 0xFA, 0xED, 0xFE], // Mach-O 32, little-endian
        [0xFE, 0xED, 0xFA, 0xCF], // Mach-O 64, big-endian
        [0xFE, 0xED, 0xFA, 0xCE], // Mach-O 32, big-endian
    ];

    private static readonly byte[][] ArchiveHeaders =
    [
        [0x50, 0x4B, 0x03, 0x04],             // zip
        [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C], // 7z
        [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07], // rar
        [0x1F, 0x8B],                         // gzip
    ];

    public FileVerdict Evaluate(string relativePath, ReadOnlySpan<byte> header)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        var extension = ExtensionOf(relativePath);

        if (ArchiveExtensions.Contains(extension) || StartsWithAny(header, ArchiveHeaders))
        {
            return FileVerdict.Refused($"{relativePath} is an archive inside the package. Unpack it into the course folder instead.");
        }

        // The two-byte "MZ" check needs at least 4 bytes, so a one-letter text file starting with M is not a program.
        if (header.Length >= 4 && StartsWithAny(header, ProgramHeaders))
        {
            return FileVerdict.Refused($"{relativePath} is a program file. Kursvia only hosts web content.");
        }

        if (!AllowedExtensions.Contains(extension))
        {
            return FileVerdict.Refused($"{relativePath} is not a web file type Kursvia hosts (pages, scripts, styles, images, audio, video, fonts, PDF).");
        }

        return FileVerdict.Allowed;
    }

    private static string ExtensionOf(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? string.Empty : name[(dot + 1)..];
    }

    private static bool StartsWithAny(ReadOnlySpan<byte> header, byte[][] signatures)
    {
        foreach (var signature in signatures)
        {
            if (header.StartsWith(signature))
            {
                return true;
            }
        }

        return false;
    }
}
