using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace Shared.Email;

/// <summary>An e-mail with both an HTML and a plain-text body.</summary>
public sealed record EmailMessage(string To, string Subject, string Html, string Text);

public interface IEmailSender
{
    /// <summary>Sends one message; throws when the SMTP server refuses it or cannot be reached.</summary>
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>One SMTP connection per message: e-mails are rare enough that keeping one open is not worth it.</summary>
public sealed class SmtpEmailSender(EmailOptions options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mime = new MimeMessage();
        mime.From.Add(options.From);
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { HtmlBody = message.Html, TextBody = message.Text }.ToMessageBody();

        using var smtp = new SmtpClient { Timeout = 15_000 };
        var security = options.SmtpSecurity switch
        {
            SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurity.Ssl => SecureSocketOptions.SslOnConnect,
            _ => SecureSocketOptions.None,
        };
        await smtp.ConnectAsync(options.SmtpHost, options.SmtpPort, security, ct);
        if (options.SmtpUser is not null)
            await smtp.AuthenticateAsync(options.SmtpUser, options.SmtpPassword ?? "", ct);
        await smtp.SendAsync(new SendRequest(mime), ct);
        await smtp.DisconnectAsync(quit: true, ct);
    }
}

public static class EmailServiceCollectionExtensions
{
    /// <summary>Registers <see cref="EmailOptions"/> (from SMTP_* and APP_URL) and the SMTP <see cref="IEmailSender"/>.</summary>
    public static IServiceCollection AddEmailSending(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(EmailOptions.FromConfiguration(configuration));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        return services;
    }
}
