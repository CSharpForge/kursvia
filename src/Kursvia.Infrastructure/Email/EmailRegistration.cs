using Kursvia.Core.Email;
using Mailgate.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kursvia.Infrastructure.Email;

public static class EmailRegistration
{
    /// <summary>
    /// Email through mailgate when either of its settings is given (a missing half stops start-up, naming it, through the
    /// client's own validation); in Development without them, to the log; otherwise start-up stops, because sign-up
    /// depends on confirmation emails (ACC-008).
    /// </summary>
    public static IServiceCollection AddKursviaEmail(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var mailgate = configuration.GetSection("Mailgate");
        if (!string.IsNullOrWhiteSpace(mailgate["BaseAddress"]) || !string.IsNullOrWhiteSpace(mailgate["ApiKey"]))
        {
            services.AddMailgateClient(configuration);
            services.AddTransient<IEmailSender, MailgateEmailSender>();
        }
        else if (isDevelopment)
        {
            services.AddSingleton<IEmailSender, LoggingEmailSender>();
        }
        else
        {
            throw new MissingSettingException("Mailgate:BaseAddress and Mailgate:ApiKey");
        }

        return services;
    }
}
