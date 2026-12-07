using System.Globalization;
using System.Security.Cryptography;
using Api.Data;
using Shared;
using Shared.Contracts;

namespace Api.Pulsar;

/// <summary>Deploys and removes the Pulsar Function of a price subscription (one Function per subscription).</summary>
public interface IPriceFunctions
{
    Task DeployAsync(PriceSubscription subscription, CancellationToken ct);

    Task RemoveAsync(string functionName, CancellationToken ct);
}

public sealed class PulsarPriceFunctions(PulsarAdminClient admin) : IPriceFunctions
{
    public Task DeployAsync(PriceSubscription subscription, CancellationToken ct) =>
        admin.CreateFunctionAsync(PriceFunction.Definition(subscription), ct);

    public Task RemoveAsync(string functionName, CancellationToken ct) => admin.DeleteFunctionAsync(functionName, ct);
}

/// <summary>What the Function of a price subscription looks like (pulsar_function/alert_function.py, embedded in the API).</summary>
public static class PriceFunction
{
    /// <summary>Only Functions with this prefix are managed (and possibly deleted) by the API.</summary>
    public const string NamePrefix = "price-";

    public static readonly FunctionPackage Package = LoadPackage();

    /// <summary>Hash of the code, kept in userConfig: when the code changes, the reconciliation updates every Function.</summary>
    public static readonly string CodeVersion = Convert.ToHexStringLower(SHA256.HashData(Package.Code))[..12];

    public static string NameFor(Guid subscriptionId) => $"{NamePrefix}{subscriptionId:N}";

    /// <summary>Everything the Function needs, as text (Pulsar returns userConfig as it was sent).</summary>
    public static IReadOnlyDictionary<string, string> UserConfig(PriceSubscription s) => new Dictionary<string, string>
    {
        ["subscription_id"] = s.Id.ToString(),
        ["user_id"] = s.UserId,
        ["asset"] = s.Asset,
        ["rule"] = s.Rule == PriceRule.Gte ? PriceRules.Gte : PriceRules.Lte,
        // No trailing zeros: 40.5 from a request and 40.5000 from Postgres must give the same text.
        ["target_price"] = s.TargetPrice.ToString("0.############", CultureInfo.InvariantCulture),
        ["code_version"] = CodeVersion,
    };

    public static FunctionDefinition Definition(PriceSubscription s) => new(s.FunctionName, new
    {
        tenant = "public",
        @namespace = "default",
        name = s.FunctionName,
        runtime = "PYTHON",
        className = "alert_function.PriceAlertFunction",
        inputs = new[] { Topics.RawOpportunities },
        output = Topics.AlertsPrice,
        logTopic = Topics.FunctionLogs,
        processingGuarantees = "ATLEAST_ONCE",
        autoAck = true,
        parallelism = 1,
        // A new Function starts at the latest quote: replaying history could fire on crossings from before it existed.
        subscriptionPosition = "Latest",
        cleanupSubscription = true,
        userConfig = UserConfig(s),
    }, Package);

    private static FunctionPackage LoadPackage()
    {
        using var stream = typeof(PriceFunction).Assembly.GetManifestResourceStream("alert_function.py")
                           ?? throw new InvalidOperationException("alert_function.py is not embedded in the API assembly.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return new FunctionPackage("alert_function.py", buffer.ToArray());
    }
}
