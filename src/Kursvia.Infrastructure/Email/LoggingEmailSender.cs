using Kursvia.Core.Email;
using Microsoft.Extensions.Logging;

namespace Kursvia.Infrastructure.Email;

/// <summary>Development only, when mailgate is not configured: writes the email to the log so its link can be copied (ACC-008).</summary>
public sealed partial class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        LogEmail(logger, message.To, message.Subject, message.TextBody);
        return Task.FromResult(EmailSendResult.Sent);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development email (not sent) to {To}: {Subject}\n{Text}")]
    private static partial void LogEmail(ILogger logger, string to, string subject, string text);
}
