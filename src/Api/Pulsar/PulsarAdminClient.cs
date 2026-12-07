using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Api.Pulsar;

/// <summary>
/// Typed client for the Pulsar Admin REST API: topic policies and Functions. Transient failures (network, 5xx, 429,
/// timeouts) are retried by the resilience handler registered in Program.cs.
/// </summary>
public sealed class PulsarAdminClient(HttpClient http)
{
    private const string FunctionsPath = "admin/v3/functions/public/default";

    /// <summary>Creates a non-partitioned topic; an existing one is fine.</summary>
    public async Task EnsureTopicAsync(string topic, CancellationToken ct)
    {
        using var response = await http.PutAsync(PathOf(topic), content: null, ct);
        if (response.StatusCode != HttpStatusCode.Conflict)
            await EnsureSuccessAsync(response, ct);
    }

    /// <summary>-1 means unlimited.</summary>
    public Task SetRetentionAsync(string topic, int minutes, int sizeMb, CancellationToken ct) =>
        PostPolicyAsync(topic, "retention", new { retentionTimeInMinutes = minutes, retentionSizeInMB = sizeMb }, ct);

    /// <summary>Unacknowledged messages older than this are acknowledged by the broker (stale quotes are useless).</summary>
    public async Task SetMessageTtlAsync(string topic, int seconds, CancellationToken ct)
    {
        using var response = await http.PostAsync($"{PathOf(topic)}/messageTTL?messageTTL={seconds}", content: null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task SetCompactionThresholdAsync(string topic, long bytes, CancellationToken ct) =>
        PostPolicyAsync(topic, "compactionThreshold", bytes, ct);

    /// <summary>The broker would otherwise delete a topic with no producers or durable subscriptions after a while.</summary>
    public Task DisableInactiveDeletionAsync(string topic, CancellationToken ct) =>
        PostPolicyAsync(topic, "inactiveTopicPolicies",
            new { inactiveTopicDeleteMode = "delete_when_no_subscriptions", maxInactiveDurationSeconds = 60, deleteWhileInactive = false }, ct);

    /// <summary>Names of the Functions in public/default.</summary>
    public async Task<IReadOnlyList<string>> ListFunctionsAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync(FunctionsPath, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<List<string>>(ct) ?? [];
    }

    /// <summary>The userConfig of a Function (values as text), or null if it does not exist.</summary>
    public async Task<IReadOnlyDictionary<string, string>?> GetFunctionUserConfigAsync(string name, CancellationToken ct)
    {
        using var response = await http.GetAsync($"{FunctionsPath}/{name}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, ct);

        var config = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!config.TryGetProperty("userConfig", out var userConfig) || userConfig.ValueKind != JsonValueKind.Object)
            return new Dictionary<string, string>();
        return userConfig.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText());
    }

    /// <summary>Registers a Function with its code. Idempotent: "already exists" (e.g. after a retried POST) is success.</summary>
    public async Task CreateFunctionAsync(FunctionDefinition function, CancellationToken ct)
    {
        using var response = await SendFunctionAsync(HttpMethod.Post, function, ct);
        if (response.StatusCode == HttpStatusCode.BadRequest &&
            (await response.Content.ReadAsStringAsync(ct)).Contains("already exists", StringComparison.OrdinalIgnoreCase))
            return;
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Replaces the configuration and code of an existing Function.</summary>
    public async Task UpdateFunctionAsync(FunctionDefinition function, CancellationToken ct)
    {
        using var response = await SendFunctionAsync(HttpMethod.Put, function, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Deletes a Function (and its input subscription); a missing one is fine.</summary>
    public async Task DeleteFunctionAsync(string name, CancellationToken ct)
    {
        using var response = await http.DeleteAsync($"{FunctionsPath}/{name}", ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
            await EnsureSuccessAsync(response, ct);
    }

    private async Task<HttpResponseMessage> SendFunctionAsync(HttpMethod method, FunctionDefinition function, CancellationToken ct)
    {
        // Multipart, like pulsar-admin: "functionConfig" (JSON) + "data" (the code file; its name is the Python module).
        var package = new ByteArrayContent(function.Package.Code);
        package.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var content = new MultipartFormDataContent
        {
            { JsonContent.Create(function.Config), "functionConfig" },
            { package, "data", function.Package.FileName },
        };
        using var request = new HttpRequestMessage(method, $"{FunctionsPath}/{function.Name}") { Content = content };
        return await http.SendAsync(request, ct);
    }

    private async Task PostPolicyAsync<T>(string topic, string policy, T body, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync($"{PathOf(topic)}/{policy}", body, ct);
        await EnsureSuccessAsync(response, ct);
    }

    // "persistent://public/default/x" -> "admin/v2/persistent/public/default/x"
    private static string PathOf(string topic) => "admin/v2/" + topic.Replace("://", "/");

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException(
            $"Pulsar admin {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath} answered {(int)response.StatusCode}: {body}",
            null, response.StatusCode);
    }
}

/// <summary>A Function to register: its name, its FunctionConfig (serialized as JSON) and its code.</summary>
public sealed record FunctionDefinition(string Name, object Config, FunctionPackage Package);

public sealed record FunctionPackage(string FileName, byte[] Code);
