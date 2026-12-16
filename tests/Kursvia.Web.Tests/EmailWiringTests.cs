using Kursvia.Core.Email;
using Microsoft.Extensions.DependencyInjection;

namespace Kursvia.Web.Tests;

/// <summary>ACC-008: the web app sends its email through mailgate when it is configured.</summary>
[Trait("Category", "Docker")]
public sealed class EmailWiringTests(KursviaFactory app) : IClassFixture<KursviaFactory>
{
    [Fact]
    public void The_web_app_sends_email_through_mailgate()
    {
        var sender = app.Services.GetRequiredService<IEmailSender>();

        Assert.Equal("MailgateEmailSender", sender.GetType().Name);
    }
}
