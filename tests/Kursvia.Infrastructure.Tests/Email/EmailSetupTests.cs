using System.Net;
using System.Text;
using System.Text.Json;
using Kursvia.Core.Email;
using Kursvia.Infrastructure.Email;
using Mailgate.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Tests.Email;

/// <summary>Outgoing email goes through mailgate (accounts.md ACC-008, ACC-009).</summary>
public class EmailSetupTests
{
    private const string Key = "test-key-not-real";

    private static readonly KeyValuePair<string, string?>[] MailgateSettings =
    [
        new("Mailgate:BaseAddress", "https://mail.example.test/"),
        new("Mailgate:ApiKey", Key),
        new("Mailgate:MaxRetries", "0"),
    ];

    private static readonly EmailMessage Message = new("learner@example.com", "Confirm your email", "<p>Hi</p>", "Hi");

    private static ServiceProvider Build(
        IEnumerable<KeyValuePair<string, string?>> settings, bool development, HttpMessageHandler? handler = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKursviaEmail(config, development);
        if (handler is not null)
        {
            services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => handler));
        }

        return services.BuildServiceProvider();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_mailgate_settings_emails_are_posted_to_mailgate_with_the_sites_key(bool development)
    {
        var handler = new RecordingHandler(HttpStatusCode.Accepted, """{"id":"6f1c0e5a-0000-4000-8000-000000000001","status":"Queued"}""");
        using var provider = Build(MailgateSettings, development, handler);

        var result = await provider.GetRequiredService<IEmailSender>().SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.True(result.Accepted);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://mail.example.test/v1/emails", request.Uri);
        Assert.Equal(Key, request.ApiKey);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("learner@example.com", body.RootElement.GetProperty("to").GetString());
        Assert.Equal("Confirm your email", body.RootElement.GetProperty("subject").GetString());
        Assert.Equal("<p>Hi</p>", body.RootElement.GetProperty("htmlBody").GetString());
        Assert.Equal("Hi", body.RootElement.GetProperty("textBody").GetString());
        Assert.False(body.RootElement.TryGetProperty("from", out _));
    }

    [Fact]
    public void Outside_Development_the_app_refuses_to_start_without_mailgate_settings()
    {
        var error = Assert.Throws<MissingSettingException>(() => Build([], development: false));

        Assert.Contains("Mailgate:BaseAddress", error.Message, StringComparison.Ordinal);
        Assert.Contains("Mailgate:ApiKey", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Mailgate:BaseAddress", "https://mail.example.test/", "ApiKey")]
    [InlineData("Mailgate:ApiKey", Key, "BaseAddress")]
    public void A_half_configured_mailgate_names_the_missing_setting(string given, string value, string missing)
    {
        using var provider = Build([new(given, value)], development: false);

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<MailgateClientOptions>>().Value);
        Assert.Contains(missing, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_Development_without_settings_emails_are_written_to_the_log()
    {
        using var provider = Build([], development: true);

        var sender = provider.GetRequiredService<IEmailSender>();
        Assert.IsType<LoggingEmailSender>(sender);
        Assert.True((await sender.SendAsync(Message, TestContext.Current.CancellationToken)).Accepted);
    }

    [Fact]
    public async Task The_log_sender_writes_the_recipient_subject_and_text_with_its_link()
    {
        var logger = new CapturingLogger<LoggingEmailSender>();
        var sender = new LoggingEmailSender(logger);

        await sender.SendAsync(
            new EmailMessage("learner@example.com", "Confirm", "<a href=\"https://x/y\">go</a>", "Open https://x/y"),
            TestContext.Current.CancellationToken);

        var line = Assert.Single(logger.Messages);
        Assert.Contains("learner@example.com", line, StringComparison.Ordinal);
        Assert.Contains("Confirm", line, StringComparison.Ordinal);
        Assert.Contains("https://x/y", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_address_mailgate_refuses_comes_back_as_a_refusal_with_its_reason()
    {
        var handler = new RecordingHandler(HttpStatusCode.BadRequest,
            """{"status":400,"errors":{"to":["Must be one email address, with no name, spaces or line breaks."]}}""");
        using var provider = Build(MailgateSettings, development: false, handler);

        var result = await provider.GetRequiredService<IEmailSender>().SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.False(result.Accepted);
        Assert.Contains("Must be one email address", result.Reason, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_suppressed_address_comes_back_as_a_refusal_with_its_reason()
    {
        var handler = new RecordingHandler((HttpStatusCode)422,
            """{"status":422,"reason":"Bounced"}""");
        using var provider = Build(MailgateSettings, development: false, handler);

        var result = await provider.GetRequiredService<IEmailSender>().SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.False(result.Accepted);
        Assert.Contains("Bounced", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task When_mailgate_cannot_take_the_email_the_send_fails_without_the_key_or_the_message(HttpStatusCode status)
    {
        var handler = new RecordingHandler(status, "{}");
        using var provider = Build(MailgateSettings, development: false, handler);

        var error = await Assert.ThrowsAsync<EmailUnavailableException>(() =>
            provider.GetRequiredService<IEmailSender>().SendAsync(Message, TestContext.Current.CancellationToken));

        Assert.DoesNotContain(Key, error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("learner@example.com", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Confirm your email", error.Message, StringComparison.Ordinal);
    }

    private sealed record RecordedRequest(HttpMethod Method, string Uri, string? ApiKey, string Body);

    private sealed class RecordingHandler(HttpStatusCode status, string responseJson) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var key = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null;
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.ToString(), key, body));
            return new HttpResponseMessage(status) { Content = new StringContent(responseJson, Encoding.UTF8, "application/problem+json") };
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
