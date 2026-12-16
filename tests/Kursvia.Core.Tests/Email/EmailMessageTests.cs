using Kursvia.Core.Email;

namespace Kursvia.Core.Tests.Email;

/// <summary>ACC-009: one plain recipient and a clean subject, checked before anything is sent.</summary>
public class EmailMessageTests
{
    private static EmailMessage Make(string to = "learner@example.com", string subject = "Confirm your email") =>
        new(to, subject, "<p>Hi</p>", "Hi");

    [Fact]
    public void A_plain_address_and_subject_are_kept_as_given()
    {
        var message = Make();

        Assert.Equal("learner@example.com", message.To);
        Assert.Equal("Confirm your email", message.Subject);
        Assert.Equal("<p>Hi</p>", message.HtmlBody);
        Assert.Equal("Hi", message.TextBody);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-at-sign")]
    [InlineData("a@b.com\r\nBcc: attacker@evil.example")]
    [InlineData("a@b.com, c@d.com")]
    [InlineData("a@b.com;c@d.com")]
    [InlineData("Bob <bob@example.com>")]
    [InlineData("bob @example.com")]
    [InlineData("a@b@c.com")]
    [InlineData("@example.com")]
    [InlineData("bob@")]
    [InlineData("bob@exa\tmple.com")]
    public void Anything_but_one_plain_mailbox_is_refused(string to)
    {
        var error = Assert.Throws<ArgumentException>(() => Make(to: to));

        Assert.Equal("to", error.ParamName);
    }

    [Fact]
    public void An_address_longer_than_320_characters_is_refused()
    {
        var to = new string('a', 309) + "@example.com";

        Assert.Throws<ArgumentException>(() => Make(to: to));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Hello\r\nBcc: attacker@evil.example")]
    [InlineData("Tab\there")]
    public void A_subject_that_is_empty_or_holds_control_characters_is_refused(string subject)
    {
        var error = Assert.Throws<ArgumentException>(() => Make(subject: subject));

        Assert.Equal("subject", error.ParamName);
    }

    [Fact]
    public void A_subject_longer_than_255_characters_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Make(subject: new string('s', 256)));
    }

    [Fact]
    public void Both_bodies_are_required()
    {
        Assert.Throws<ArgumentException>(() => new EmailMessage("a@b.com", "s", "", "text"));
        Assert.Throws<ArgumentException>(() => new EmailMessage("a@b.com", "s", "<p>x</p>", " "));
    }
}
