using System.Net.Http.Json;
using System.Text.Json;

namespace Api.Tests;

/// <summary>Test client that behaves like the SPA: keeps cookies and echoes the CSRF token in a header.</summary>
public sealed class ApiClient
{
    public HttpClient Http { get; }
    private string? _csrf;

    public ApiClient(ApiFactory factory) =>
        Http = factory.CreateClient(new() { HandleCookies = true, AllowAutoRedirect = false });

    public async Task RefreshCsrfAsync()
    {
        var json = await Http.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        _csrf = json.GetProperty("token").GetString();
    }

    /// <summary>Sends a request; the CSRF header is added unless <paramref name="withCsrf"/> is false.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, bool withCsrf = true)
    {
        if (withCsrf && _csrf is null) await RefreshCsrfAsync();
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (withCsrf) req.Headers.Add("X-XSRF-TOKEN", _csrf);
        var res = await Http.SendAsync(req);
        // Login/logout rotate the token (bound to the user): pick up the new one like the SPA does.
        if (res.Headers.TryGetValues("Set-Cookie", out var cookies))
            foreach (var c in cookies.Where(c => c.StartsWith("XSRF-TOKEN=")))
                _csrf = Uri.UnescapeDataString(c["XSRF-TOKEN=".Length..].Split(';')[0]);
        return res;
    }

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null, bool withCsrf = true) =>
        SendAsync(HttpMethod.Post, url, body, withCsrf);

    public Task<HttpResponseMessage> DeleteAsync(string url) => SendAsync(HttpMethod.Delete, url);

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);

    public async Task RegisterAsync(string email, string password = "password123")
    {
        var res = await PostAsync("/api/auth/register", new { email, password });
        res.EnsureSuccessStatusCode();
    }
}
