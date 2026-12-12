using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Tests.Pipeline;

/// <summary>Sizes in rejection reasons read naturally whatever the limit (PIP-005, PIP-007).</summary>
public class ByteSizeTests
{
    [Theory]
    [InlineData(2_147_483_648L, "2 GB")]
    [InlineData(1_992_294_400L, "1.9 GB")]
    [InlineData(104_857_600L, "100 MB")]
    [InlineData(1_572_864L, "1.5 MB")]
    [InlineData(500_000L, "488.3 KB")]
    [InlineData(300L, "300 bytes")]
    public void Sizes_are_written_for_people(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSize.Format(bytes));
    }
}
