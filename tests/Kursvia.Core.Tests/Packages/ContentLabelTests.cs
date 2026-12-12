using Kursvia.Core.Packages;
using Kursvia.Core.Tests.Fakes;

namespace Kursvia.Core.Tests.Packages;

/// <summary>PIP-013 (label part): 26 characters of lower-case base32 from a cryptographic random source.</summary>
public class ContentLabelTests
{
    [Fact]
    public void A_new_label_is_26_lower_case_base32_characters()
    {
        var label = ContentLabel.New(new SystemSecureRandom());

        Assert.Matches("^[a-z2-7]{26}$", label.Value);
    }

    [Fact]
    public void Labels_come_from_the_injected_random_source()
    {
        var zeros = ContentLabel.New(new FixedRandom(0x00));
        var ones = ContentLabel.New(new FixedRandom(0xFF));

        Assert.Equal(new string('a', 26), zeros.Value);
        Assert.Equal(new string('7', 26), ones.Value);
    }

    [Fact]
    public void Many_labels_do_not_repeat()
    {
        var random = new SystemSecureRandom();
        var labels = Enumerable.Range(0, 10_000).Select(_ => ContentLabel.New(random).Value).ToHashSet();

        Assert.Equal(10_000, labels.Count);
    }

    [Theory]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ")]
    [InlineData("abcdefghijklmnopqrstuvwxy")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0")]
    [InlineData("abcdefghijklmnopqrstuvwxy1")]
    [InlineData("../etc/passwd/aaaaaaaaaaaa")]
    [InlineData("")]
    public void Anything_else_is_not_a_label(string text)
    {
        Assert.False(ContentLabel.TryParse(text, out _));
        Assert.Throws<FormatException>(() => ContentLabel.Parse(text));
    }
}
