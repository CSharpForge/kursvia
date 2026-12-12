using System.Diagnostics.CodeAnalysis;
using Kursvia.Core.Abstractions;

namespace Kursvia.Core.Packages;

/// <summary>
/// The unguessable host label a published version is served under (<c>&lt;label&gt;.&lt;content domain&gt;</c>), so each
/// version is its own browser origin (CNT-002). 26 characters of lower-case base32 = 130 random bits (PIP-013).
/// </summary>
public readonly record struct ContentLabel
{
    public const int Length = 26;
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    private ContentLabel(string value) => Value = value;

    public string Value { get; }

    public static ContentLabel New(ISecureRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);

        Span<byte> bytes = stackalloc byte[17]; // 136 bits, the first 130 are used
        random.Fill(bytes);

        Span<char> chars = stackalloc char[Length];
        for (var i = 0; i < Length; i++)
        {
            chars[i] = Alphabet[ReadFiveBits(bytes, i * 5)];
        }

        return new ContentLabel(new string(chars));
    }

    public static bool TryParse([NotNullWhen(true)] string? text, out ContentLabel label)
    {
        label = default;
        if (text is null || text.Length != Length || !text.All(c => Alphabet.Contains(c, StringComparison.Ordinal)))
        {
            return false;
        }

        label = new ContentLabel(text);
        return true;
    }

    public static ContentLabel Parse(string text) =>
        TryParse(text, out var label) ? label : throw new FormatException("Not a content label.");

    public override string ToString() => Value;

    private static int ReadFiveBits(ReadOnlySpan<byte> bytes, int bitOffset)
    {
        var value = 0;
        for (var b = 0; b < 5; b++)
        {
            var bit = bitOffset + b;
            var set = (bytes[bit / 8] >> (7 - (bit % 8))) & 1;
            value = (value << 1) | set;
        }

        return value;
    }
}
