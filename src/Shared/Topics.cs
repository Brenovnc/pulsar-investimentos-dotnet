namespace Shared;

/// <summary>Topic names in the public/default namespace.</summary>
public static class Topics
{
    private const string Prefix = "persistent://public/default/";

    public const string DesiredAssets = Prefix + "desired-assets";
    public const string CepSubscriptions = Prefix + "cep-subscriptions";
    public const string RawOpportunities = Prefix + "raw-opportunities";
    public const string AlertsPrice = Prefix + "alerts-price";
    public const string AlertsCep = Prefix + "alerts-cep";
    public const string SystemStatus = Prefix + "system-status";
    public const string FunctionLogs = Prefix + "function-logs";
}
