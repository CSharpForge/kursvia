using Kursvia.Core.Abstractions;

namespace Kursvia.Infrastructure.Dispatches;

/// <summary>The stub and scorm-again's CrossFrameLMS, built into this assembly from deploy/ (DSP-002).</summary>
public sealed class EmbeddedDispatchAssets : IDispatchAssets
{
    public byte[] StubScript { get; } = Read("Kursvia.Dispatch.stub.js");

    public byte[] CrossFrameLms { get; } = Read("Kursvia.Dispatch.cross-frame-lms.min.js");

    private static byte[] Read(string name)
    {
        using var stream = typeof(EmbeddedDispatchAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The resource {name} is missing from the build.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
