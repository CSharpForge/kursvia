using System.Security.Cryptography;
using Kursvia.Core.Abstractions;

namespace Kursvia.Core.Tests.Fakes;

/// <summary>Fills every buffer with one byte value, so tests can predict what random-derived values look like.</summary>
public sealed class FixedRandom(byte value) : ISecureRandom
{
    public void Fill(Span<byte> buffer) => buffer.Fill(value);
}

/// <summary>The real thing, for tests that check distribution rather than exact values.</summary>
public sealed class SystemSecureRandom : ISecureRandom
{
    public void Fill(Span<byte> buffer) => RandomNumberGenerator.Fill(buffer);
}
