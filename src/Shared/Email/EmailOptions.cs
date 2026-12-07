using System.Globalization;
using Microsoft.Extensions.Configuration;
using MimeKit;

namespace Shared.Email;

public enum SmtpSecurity
{
    /// <summary>Plain connection (Mailpit).</summary>
    None,
    /// <summary>Upgrade with STARTTLS, usually port 587.</summary>
    StartTls,
    /// <summary>TLS from the start, usually port 465.</summary>
    Ssl,
}

/// <summary>
/// Read from flat environment variables (SMTP_*, APP_URL). The defaults point to a local Mailpit, so nothing real is
/// sent unless the .env says so.
/// </summary>
public sealed class EmailOptions
{
    public string SmtpHost { get; init; } = "localhost";
    public int SmtpPort { get; init; } = 1025;
    public string? SmtpUser { get; init; }
    public string? SmtpPassword { get; init; }
    public SmtpSecurity SmtpSecurity { get; init; } = SmtpSecurity.None;
    public MailboxAddress From { get; init; } = new("Pulsar Investimentos", "nao-responda@pulsar.local");

    /// <summary>Address of the interface as the user's browser sees it; links in e-mails start with it.</summary>
    public string AppUrl { get; init; } = "http://localhost:3000";

    public static EmailOptions FromConfiguration(IConfiguration config)
    {
        var port = Value(config, "SMTP_PORT") is { } p ? int.Parse(p, CultureInfo.InvariantCulture) : 1025;
        if (port is < 1 or > 65535) throw new InvalidOperationException("SMTP_PORT must be between 1 and 65535.");

        var security = (Value(config, "SMTP_TLS") ?? "none").ToLowerInvariant() switch
        {
            "none" => SmtpSecurity.None,
            "starttls" => SmtpSecurity.StartTls,
            "ssl" => SmtpSecurity.Ssl,
            var other => throw new InvalidOperationException($"SMTP_TLS must be 'none', 'starttls' or 'ssl', not '{other}'."),
        };

        var from = Value(config, "SMTP_FROM") is { } f
            ? MailboxAddress.TryParse(f, out var parsed) ? parsed : throw new InvalidOperationException($"SMTP_FROM is not a valid address: '{f}'.")
            : new EmailOptions().From;

        var appUrl = Value(config, "APP_URL") ?? "http://localhost:3000";
        if (!Uri.TryCreate(appUrl, UriKind.Absolute, out _)) throw new InvalidOperationException($"APP_URL must be an absolute URL, not '{appUrl}'.");

        return new EmailOptions
        {
            SmtpHost = Value(config, "SMTP_HOST") ?? "localhost",
            SmtpPort = port,
            SmtpUser = Value(config, "SMTP_USER"),
            SmtpPassword = Value(config, "SMTP_PASSWORD"),
            SmtpSecurity = security,
            From = from,
            AppUrl = appUrl.TrimEnd('/'),
        };
    }

    // Compose passes unset variables as empty strings.
    private static string? Value(IConfiguration config, string key) =>
        string.IsNullOrWhiteSpace(config[key]) ? null : config[key]!.Trim();
}
