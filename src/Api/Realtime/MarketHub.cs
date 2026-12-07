using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Api.Realtime;

/// <summary>Names of the server-to-client events of <see cref="MarketHub"/>.</summary>
public static class MarketEvents
{
    /// <summary>A new alert (AlertResponse), sent only to its owner.</summary>
    public const string Alert = "alert";
    /// <summary>A quote (Quote) of an asset the user monitors.</summary>
    public const string Price = "price";
    /// <summary>
    /// Price-source health of one asset (SystemStatusMessage), sent only to the users who monitor it (same groups as
    /// the live price); the current one also when a connection joins the asset's group.
    /// </summary>
    public const string SystemStatus = "systemStatus";
    /// <summary>Last event of the connection setup: <c>{ assets }</c>, the asset groups the connection is in.</summary>
    public const string Ready = "ready";
}

/// <summary>
/// Server-push only (no client methods). Authenticated by the session cookie; alerts go to the user's own connections
/// (SignalR's per-user group, keyed by the NameIdentifier claim), quotes to the group of each monitored asset.
/// </summary>
[Authorize]
public sealed class MarketHub(MarketConnections connections) : Hub
{
    public const string Path = "/hubs/market";

    public override async Task OnConnectedAsync()
    {
        // Joins the user's asset groups and sends the current status of each of those assets (and only those).
        var assets = await connections.AddAsync(Context.ConnectionId, Context.UserIdentifier!, Context.ConnectionAborted);
        // From here on the connection receives every live event, so the client loads its starting data (latest prices,
        // alert history) after this one without missing anything in between. Also sent again after a reconnection.
        await Clients.Caller.SendAsync(MarketEvents.Ready, new { assets }, Context.ConnectionAborted);
    }

    public override Task OnDisconnectedAsync(Exception? exception) => connections.RemoveAsync(Context.ConnectionId);
}

public static class HubOriginCheck
{
    /// <summary>
    /// Refuses hub requests whose Origin is not the page's own host. The cookie is SameSite=Lax, which already blocks
    /// other sites, but not another port or subdomain of the same site; this closes that gap for WebSockets.
    /// Requests without Origin (non-browser clients) pass.
    /// </summary>
    public static IApplicationBuilder UseHubOriginCheck(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            var origin = ctx.Request.Headers.Origin.ToString();
            if (ctx.Request.Path.StartsWithSegments("/hubs") && origin.Length > 0
                && !(Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                     && string.Equals(uri.Authority, ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next();
        });
}
