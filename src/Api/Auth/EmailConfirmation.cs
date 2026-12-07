using System.Text;
using Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Shared.Email;

namespace Api.Auth;

/// <summary>Sends the "confirme seu e-mail" message with an ASP.NET Identity token (valid for one day).</summary>
public sealed class EmailConfirmation(UserManager<AppUser> users, IEmailSender sender, EmailOptions options)
{
    public async Task SendAsync(AppUser user, CancellationToken ct)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        // Identity tokens contain '+' and '/': base64url keeps them intact in the link.
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = $"{options.AppUrl}/api/auth/confirm-email?userId={Uri.EscapeDataString(user.Id)}&code={code}";
        await sender.SendAsync(Compose(user.Email!, link), ct);
    }

    public async Task<bool> ConfirmAsync(string? userId, string? code)
    {
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(code)) return false;
        var user = await users.FindByIdAsync(userId);
        if (user is null) return false;
        if (user.EmailConfirmed) return true; // the link opened twice

        string token;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code)); }
        catch (FormatException) { return false; }
        return (await users.ConfirmEmailAsync(user, token)).Succeeded;
    }

    public static EmailMessage Compose(string to, string link)
    {
        const string title = "Confirme seu e-mail";
        var html = EmailLayout.Html(title, """
            <p style="margin:0 0 12px">Sua conta no Pulsar Investimentos foi criada.</p>
            <p style="margin:0">Confirme seu e-mail para receber os alertas por e-mail. Você já pode entrar e criar assinaturas, mas os alertas só chegam por e-mail depois da confirmação. O link vale por 24 horas.</p>
            <p style="margin:12px 0 0;font-size:13px;color:#6b7280">Se você não criou esta conta, ignore esta mensagem.</p>
            """, "Confirmar e-mail", link);
        var text = $"""
            Pulsar Investimentos

            Sua conta foi criada. Confirme seu e-mail para receber os alertas por e-mail.
            Você já pode entrar e criar assinaturas, mas os alertas só chegam por e-mail depois da confirmação.

            Confirmar e-mail (o link vale por 24 horas):
            {link}

            Se você não criou esta conta, ignore esta mensagem.
            """;
        return new EmailMessage(to, "Confirme seu e-mail no Pulsar Investimentos", html, text);
    }
}
