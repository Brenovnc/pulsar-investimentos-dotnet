using System.Text;
using Api.Data;
using Api.Pulsar;

namespace Api.Tests;

public class PriceFunctionTests
{
    private static PriceSubscription Subscription(decimal target = 40.5m) => new()
    {
        Id = Guid.Parse("0193a5b0-7c1e-7000-8000-000000000001"),
        UserId = "user-1",
        Asset = "PETR4",
        Rule = PriceRule.Lte,
        TargetPrice = target,
        FunctionName = PriceFunction.NameFor(Guid.Parse("0193a5b0-7c1e-7000-8000-000000000001")),
    };

    [Fact]
    public void Plan_creates_missing_deletes_orphans_and_leaves_other_functions_alone()
    {
        var plan = PriceFunctionsPlan.Compute(
            deployed: ["price-a", "price-orphan", "someone-elses-function"],
            wanted: ["price-a", "price-new"]);

        Assert.Equal(["price-new"], plan.Create);
        Assert.Equal(["price-orphan"], plan.Delete);
        Assert.Equal(["price-a"], plan.Check);
    }

    [Fact]
    public void User_config_does_not_depend_on_the_decimal_scale()
    {
        // 40.5 comes from a request, 40.5000 from Postgres (numeric(18,4)): no spurious redeploy.
        Assert.Equal(PriceFunction.UserConfig(Subscription(40.5m)), PriceFunction.UserConfig(Subscription(40.5000m)));
        Assert.Equal("40.5", PriceFunction.UserConfig(Subscription(40.5000m))["target_price"]);
        Assert.Equal("lte", PriceFunction.UserConfig(Subscription())["rule"]);
    }

    [Fact]
    public void A_function_is_outdated_when_its_subscription_or_code_changed()
    {
        var expected = PriceFunction.UserConfig(Subscription());
        Assert.False(PriceFunctionsPlan.IsOutdated(new Dictionary<string, string>(expected), expected));

        var oldCode = new Dictionary<string, string>(expected) { ["code_version"] = "000000000000" };
        Assert.True(PriceFunctionsPlan.IsOutdated(oldCode, expected));

        var otherTarget = new Dictionary<string, string>(expected) { ["target_price"] = "41" };
        Assert.True(PriceFunctionsPlan.IsOutdated(otherTarget, expected));

        var extraKey = new Dictionary<string, string>(expected) { ["client_id"] = "x" };
        Assert.True(PriceFunctionsPlan.IsOutdated(extraKey, expected));
    }

    [Fact]
    public void The_python_function_is_embedded_in_the_api()
    {
        Assert.Equal("alert_function.py", PriceFunction.Package.FileName);
        Assert.Contains("class PriceAlertFunction", Encoding.UTF8.GetString(PriceFunction.Package.Code));
        Assert.Equal("price-0193a5b07c1e70008000000000000001", PriceFunction.NameFor(Subscription().Id));
    }
}
