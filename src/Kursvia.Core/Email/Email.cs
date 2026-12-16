namespace Kursvia.Core.Email;

/// <summary>
/// One email to one recipient (ACC-009). The constructor refuses anything that could add a recipient or a header, so a
/// bad address never reaches the gateway. The From address and name are the gateway's, never the caller's.
/// </summary>
public sealed record EmailMessage
{
    public const int MaxAddressLength = 320;
    public const int MaxSubjectLength = 255;

    public EmailMessage(string to, string subject, string htmlBody, string textBody)
    {
        if (!IsPlainMailbox(to))
        {
            throw new ArgumentException("The recipient must be one plain email address, with no name, spaces or line breaks.", nameof(to));
        }

        if (string.IsNullOrWhiteSpace(subject) || subject.Length > MaxSubjectLength || subject.Any(char.IsControl))
        {
            throw new ArgumentException($"The subject must be 1 to {MaxSubjectLength} characters with no line breaks or other control characters.", nameof(subject));
        }

        if (string.IsNullOrWhiteSpace(htmlBody))
        {
            throw new ArgumentException("The HTML body is required.", nameof(htmlBody));
        }

        if (string.IsNullOrWhiteSpace(textBody))
        {
            throw new ArgumentException("The text body is required.", nameof(textBody));
        }

        To = to;
        Subject = subject;
        HtmlBody = htmlBody;
        TextBody = textBody;
    }

    public string To { get; }

    public string Subject { get; }

    public string HtmlBody { get; }

    public string TextBody { get; }

    private static bool IsPlainMailbox(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length > MaxAddressLength)
        {
            return false;
        }

        if (address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ',' or ';' or '<' or '>' or '"' or '(' or ')'))
        {
            return false;
        }

        var at = address.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == address.LastIndexOf('@') && at < address.Length - 1;
    }
}

/// <summary>What the gateway said: accepted for delivery, or refused with a reason the user can be shown.</summary>
public sealed record EmailSendResult(bool Accepted, string? Reason)
{
    public static EmailSendResult Sent { get; } = new(true, null);

    public static EmailSendResult Refused(string reason) => new(false, reason);
}

/// <summary>Sends email. Refusals come back as a result; an unreachable or misconfigured gateway throws <see cref="EmailUnavailableException"/>.</summary>
public interface IEmailSender
{
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>The email could not be handed over. The message never holds the key, the recipient or the content.</summary>
public sealed class EmailUnavailableException : Exception
{
    public EmailUnavailableException()
    {
    }

    public EmailUnavailableException(string message)
        : base(message)
    {
    }

    public EmailUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
