using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Api.Network;

/// <summary>
/// Which senders may tell the API the real client address (X-Forwarded-For) and scheme. Anyone else is ignored, so a
/// client that reaches the API port directly cannot forge its IP and sidestep the sign-in attempt limit.
/// </summary>
public static class TrustedProxies
{
    /// <summary>Docker's private address pools: the compose network where nginx runs next to the API.</summary>
    public const string DefaultNetworks = "172.16.0.0/12";

    /// <summary>
    /// TRUSTED_PROXY_NETWORKS (CIDR list, default <see cref="DefaultNetworks"/>) and TRUSTED_PROXY_IPS (single addresses,
    /// default none: the nginx of another machine goes here). Both comma- or semicolon-separated.
    /// </summary>
    public static ForwardedHeadersOptions Options(IConfiguration configuration)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        };
        // The defaults trust loopback only; the list below replaces them, so nothing is trusted by accident.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();

        foreach (var network in Split(configuration["TRUSTED_PROXY_NETWORKS"] ?? DefaultNetworks))
        {
            if (!System.Net.IPNetwork.TryParse(network, out var parsed))
                throw new InvalidOperationException($"TRUSTED_PROXY_NETWORKS: '{network}' is not a network like 172.16.0.0/12.");
            options.KnownIPNetworks.Add(parsed);
        }
        foreach (var address in Split(configuration["TRUSTED_PROXY_IPS"]))
        {
            if (!IPAddress.TryParse(address, out var parsed))
                throw new InvalidOperationException($"TRUSTED_PROXY_IPS: '{address}' is not an IP address.");
            options.KnownProxies.Add(parsed);
        }
        return options;
    }

    private static string[] Split(string? list) =>
        (list ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
