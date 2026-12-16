using Kursvia.Core.Email;
using Mailgate.Client;

namespace Kursvia.Infrastructure.Email;

/// <summary>
/// Hands each email to mailgate (ACC-008). Refused and suppressed addresses come back as refusals with mailgate's reason;
/// an unreachable gateway or a rejected key becomes <see cref="EmailUnavailableException"/> (ACC-009).
/// </summary>
internal sealed class MailgateEmailSender(IMailgateClient client) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        MailgateSendResult result;
        try
        {
            result = await client.SendAsync(new MailgateMessage(message.To, message.Subject, message.HtmlBody, message.TextBody), ct);
        }
        catch (MailgateException ex)
        {
            // mailgate's own text names the status and the setting to check, never the key or the message.
            throw new EmailUnavailableException(ex.Message, ex);
        }

        return result switch
        {
            MailgateSendResult.Accepted => EmailSendResult.Sent,
            MailgateSendResult.Suppressed suppressed =>
                EmailSendResult.Refused($"Email to this address is blocked ({suppressed.Reason})."),
            MailgateSendResult.Invalid invalid => EmailSendResult.Refused(Describe(invalid.Errors)),
            _ => throw new EmailUnavailableException("mailgate gave an answer Kursvia does not understand."),
        };
    }

    private static string Describe(IReadOnlyDictionary<string, string[]> errors) =>
        errors.Count == 0
            ? "mailgate refused the email."
            : string.Join(" ", errors.SelectMany(e => e.Value));
}
