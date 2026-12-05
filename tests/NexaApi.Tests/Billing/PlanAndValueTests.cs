using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

public class PlanChangePolicyTests
{
    private static readonly Guid Starter = Guid.NewGuid(), Pro = Guid.NewGuid();

    [Fact]
    public void Higher_tier_is_upgrade_lower_is_downgrade()
    {
        Assert.Equal(PlanChangeKind.Upgrade, PlanChangePolicy.Classify(new(Starter, 1, "month", 14900), new(Pro, 2, "month", 39900)));
        Assert.Equal(PlanChangeKind.Downgrade, PlanChangePolicy.Classify(new(Pro, 2, "month", 39900), new(Starter, 1, "month", 14900)));
    }

    [Fact]
    public void Same_tier_monthly_to_annual_is_upgrade_and_back_is_downgrade()
    {
        Assert.Equal(PlanChangeKind.Upgrade, PlanChangePolicy.Classify(new(Pro, 2, "month", 39900), new(Pro, 2, "year", 382800)));
        Assert.Equal(PlanChangeKind.Downgrade, PlanChangePolicy.Classify(new(Pro, 2, "year", 382800), new(Pro, 2, "month", 39900)));
    }

    [Fact]
    public void Same_plan_and_price_is_no_change() =>
        Assert.Equal(PlanChangeKind.None, PlanChangePolicy.Classify(new(Pro, 2, "month", 39900), new(Pro, 2, "month", 39900)));

    [Fact]
    public void Annual_prices_are_compared_monthly() => Assert.Equal(31900m, PlanChangePolicy.MonthlyEquivalent(new(Pro, 2, "year", 382800)));
}

public class EntitlementValueTests
{
    [Theory]
    [InlineData("{\"enabled\":true}", true, null)]
    [InlineData("{\"limit\":25}", null, 25)]
    [InlineData("{\"limit\":-1}", null, -1)]
    [InlineData("true", true, null)]
    [InlineData("42", null, 42)]
    [InlineData("not json", null, null)]
    [InlineData(null, null, null)]
    public void Parse(string? json, bool? enabled, int? limit)
    {
        var v = EntitlementValue.Parse(json);
        Assert.Equal(enabled, v.Enabled);
        Assert.Equal(limit is null ? null : (decimal)limit, v.Limit);
    }

    [Fact]
    public void Validation_by_type()
    {
        Assert.Null(EntitlementValue.Validate(FeatureValueType.Boolean, new(true, null)));
        Assert.NotNull(EntitlementValue.Validate(FeatureValueType.Boolean, new(null, 3)));
        Assert.Null(EntitlementValue.Validate(FeatureValueType.Capacity, new(null, -1)));
        Assert.NotNull(EntitlementValue.Validate(FeatureValueType.Capacity, new(null, -2)));
        Assert.NotNull(EntitlementValue.Validate(FeatureValueType.Consumption, new(null, 1.5m)));
        Assert.Null(EntitlementValue.Validate(FeatureValueType.Budget, new(null, 12.5m)));
    }

    [Fact]
    public void Round_trip_json()
    {
        Assert.Equal("{\"limit\":10}", new EntitlementValue(null, 10).ToJson());
        Assert.Equal("{\"enabled\":true}", new EntitlementValue(true, null).ToJson());
    }

    [Fact]
    public void Feature_key_helpers()
    {
        Assert.Equal("nexthire.ai.enabled", FeatureKeys.Full("nexthire", "ai.enabled"));
        Assert.Equal("nexthire.ai.enabled", FeatureKeys.Full("nexthire", "nexthire.ai.enabled"));
        Assert.Equal("ai.enabled", FeatureKeys.Short("nexthire", "nexthire.ai.enabled"));
        Assert.Equal(CreditTypes.AiTokens, CreditTypes.ForFeature("ai.tokens.monthly"));
        Assert.Null(CreditTypes.ForFeature("messaging.email.monthly"));
    }
}
