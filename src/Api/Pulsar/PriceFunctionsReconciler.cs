using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Pulsar;

/// <summary>
/// Makes the deployed Functions match the price subscriptions in Postgres: creates missing ones, deletes orphans and
/// updates those whose configuration or code is outdated. This is the only place that redeploys Functions.
/// </summary>
public sealed class PriceFunctionsReconciler(IServiceScopeFactory scopes, ILogger<PriceFunctionsReconciler> logger)
{
    public async Task ReconcileAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<PulsarAdminClient>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Functions first, database second (endpoints deploy after committing): a concurrent request can then only
        // cause a harmless repeated create or delete, never the deletion of a live subscription's Function.
        var deployed = await admin.ListFunctionsAsync(ct);
        var subscriptions = await db.PriceSubscriptions.AsNoTracking().ToListAsync(ct);

        var plan = PriceFunctionsPlan.Compute(deployed, subscriptions.Select(s => s.FunctionName));
        var byName = subscriptions.ToDictionary(s => s.FunctionName);

        foreach (var name in plan.Create)
            await admin.CreateFunctionAsync(PriceFunction.Definition(byName[name]), ct);

        foreach (var name in plan.Delete)
            await admin.DeleteFunctionAsync(name, ct);

        var updated = 0;
        foreach (var name in plan.Check)
        {
            var current = await admin.GetFunctionUserConfigAsync(name, ct);
            var subscription = byName[name];
            if (current is null)
                await admin.CreateFunctionAsync(PriceFunction.Definition(subscription), ct); // deleted meanwhile
            else if (PriceFunctionsPlan.IsOutdated(current, PriceFunction.UserConfig(subscription)))
                await admin.UpdateFunctionAsync(PriceFunction.Definition(subscription), ct);
            else
                continue;
            updated++;
        }

        if (plan.Create.Count + plan.Delete.Count + updated > 0)
            logger.LogInformation("Price Functions reconciled with Postgres: {Created} created, {Deleted} orphans deleted, {Updated} updated",
                plan.Create.Count, plan.Delete.Count, updated);
        else
            logger.LogInformation("Price Functions match Postgres ({Count} subscriptions)", subscriptions.Count);
    }
}

/// <summary>Pure decisions of the reconciliation, kept apart so they can be tested without a broker.</summary>
public static class PriceFunctionsPlan
{
    public sealed record Plan(IReadOnlyList<string> Create, IReadOnlyList<string> Delete, IReadOnlyList<string> Check);

    /// <param name="deployed">Function names in public/default (other Functions there are left alone).</param>
    /// <param name="wanted">Function names of the price subscriptions in Postgres.</param>
    public static Plan Compute(IEnumerable<string> deployed, IEnumerable<string> wanted)
    {
        var managed = deployed.Where(n => n.StartsWith(PriceFunction.NamePrefix, StringComparison.Ordinal)).ToHashSet();
        var wantedSet = wanted.ToHashSet();
        return new Plan(
            Create: wantedSet.Where(n => !managed.Contains(n)).Order().ToList(),
            Delete: managed.Where(n => !wantedSet.Contains(n)).Order().ToList(),
            Check: wantedSet.Where(managed.Contains).Order().ToList());
    }

    /// <summary>True when the deployed userConfig differs from the expected one (subscription data or code version).</summary>
    public static bool IsOutdated(IReadOnlyDictionary<string, string> deployed, IReadOnlyDictionary<string, string> expected) =>
        deployed.Count != expected.Count ||
        expected.Any(e => !deployed.TryGetValue(e.Key, out var value) || value != e.Value);
}
