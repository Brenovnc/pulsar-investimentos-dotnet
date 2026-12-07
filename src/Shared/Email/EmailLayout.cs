using System.Net;

namespace Shared.Email;

/// <summary>The one simple HTML frame every e-mail of the system uses (inline styles: e-mail clients ignore style sheets).</summary>
public static class EmailLayout
{
    /// <param name="bodyHtml">Already-encoded HTML of the content.</param>
    public static string Html(string title, string bodyHtml, string buttonText, string buttonUrl) => $"""
        <!doctype html>
        <html lang="pt-BR">
        <body style="margin:0;padding:24px;background:#f3f4f6;font-family:Arial,Helvetica,sans-serif;color:#1f2937">
          <div style="max-width:560px;margin:0 auto;background:#ffffff;border-radius:8px;padding:24px">
            <p style="margin:0 0 16px;font-size:13px;color:#6b7280">Pulsar Investimentos</p>
            <h1 style="margin:0 0 16px;font-size:20px">{Encode(title)}</h1>
            {bodyHtml}
            <p style="margin:24px 0 0">
              <a href="{Encode(buttonUrl)}" style="display:inline-block;background:#4f46e5;color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:6px">{Encode(buttonText)}</a>
            </p>
          </div>
        </body>
        </html>
        """;

    public static string Encode(string text) => WebUtility.HtmlEncode(text);
}
