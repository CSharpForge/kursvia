namespace Kursvia.Core.Packages;

/// <summary>A finished upload must start like a zip: a local file header, or the end record of an empty archive (UPL-005).</summary>
public static class ZipSignature
{
    public const int Length = 4;

    public static bool Matches(ReadOnlySpan<byte> header) =>
        header.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]) || header.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x05, 0x06]);
}
