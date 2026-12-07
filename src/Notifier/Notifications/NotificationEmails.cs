using System.Text;
using Shared.Contracts;
using Shared.Email;
using Shared.Notifications;
using static Notifier.BrazilFormat;
using static Shared.Email.EmailLayout;

namespace Notifier.Notifications;

/// <summary>The alerts of one asset in a digest, oldest first.</summary>
public sealed record AssetGroup(string Asset, IReadOnlyList<Notification> Alerts);

/// <summary>Alert e-mails in Portuguese, HTML and plain text, with a link to the interface.</summary>
public static class NotificationEmails
{
    private const string OpenApp = "Abrir o Pulsar Investimentos";
    private const string Footer = "Você recebe este e-mail porque assinou alertas no Pulsar Investimentos. Para mudar a frequência ou desligar os e-mails, abra o sistema.";

    public static EmailMessage Single(string to, Notification n, string appUrl)
    {
        var kind = n.Kind == AlertKinds.Price ? "Alerta de preço" : "Alerta de padrão";
        var when = $"Cotação de {Timestamp(n.QuoteTimestamp)} (horário de Brasília).";

        var html = Html($"{kind}: {n.Asset}", $"""
            <p style="margin:0 0 12px;font-size:16px"><strong>{Encode(n.Asset)}</strong> {Encode(n.Description)}.</p>
            <p style="margin:0 0 12px;color:#6b7280">{Encode(when)}</p>
            <p style="margin:0;font-size:13px;color:#6b7280">{Encode(Footer)}</p>
            """, OpenApp, appUrl);
        var text = $"""
            Pulsar Investimentos - {kind}

            {n.Asset} {n.Description}.
            {when}

            {OpenApp}: {appUrl}

            {Footer}
            """;
        return new EmailMessage(to, $"{kind}: {n.Asset} {n.Description}", html, text);
    }

    public static EmailMessage Digest(string to, EmailFrequency frequency, IReadOnlyCollection<Notification> items, string appUrl)
    {
        var groups = GroupByAsset(items);
        var label = frequency == EmailFrequency.Daily ? "Resumo diário" : "Resumo da última hora";
        var summary = $"{Plural(items.Count, "alerta", "alertas")} em {Plural(groups.Count, "ativo", "ativos")}";

        var html = new StringBuilder($"""<p style="margin:0 0 16px">{Encode(summary)} (horários de Brasília).</p>""");
        var text = new StringBuilder($"Pulsar Investimentos - {label}\n\n{summary} (horários de Brasília).\n");
        foreach (var group in groups)
        {
            html.Append($"""<h2 style="margin:16px 0 8px;font-size:16px">{Encode(group.Asset)} ({group.Alerts.Count})</h2><ul style="margin:0;padding-left:20px">""");
            text.Append($"\n{group.Asset} ({group.Alerts.Count})\n");
            foreach (var n in group.Alerts)
            {
                html.Append($"""<li style="margin:0 0 4px">{ShortTimestamp(n.QuoteTimestamp)}: {Encode(n.Description)}</li>""");
                text.Append($"- {ShortTimestamp(n.QuoteTimestamp)}: {n.Description}\n");
            }
            html.Append("</ul>");
        }
        html.Append($"""<p style="margin:16px 0 0;font-size:13px;color:#6b7280">{Encode(Footer)}</p>""");
        text.Append($"\n{OpenApp}: {appUrl}\n\n{Footer}\n");

        return new EmailMessage(to, $"{label}: {summary}", Html(label, html.ToString(), OpenApp, appUrl), text.ToString());
    }

    /// <summary>Assets in alphabetical order; within each, alerts in quote order.</summary>
    public static IReadOnlyList<AssetGroup> GroupByAsset(IEnumerable<Notification> items) =>
        items.GroupBy(n => n.Asset)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new AssetGroup(g.Key, g.OrderBy(n => n.QuoteTimestamp).ThenBy(n => n.Id).ToList()))
            .ToList();
}
