namespace Kursvia.Core.Abstractions;

/// <summary>Cryptographically secure random bytes. Injected so values derived from randomness can be tested.</summary>
public interface ISecureRandom
{
    void Fill(Span<byte> buffer);
}
