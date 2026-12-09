using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

public class EntitlementResolverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Org = Guid.NewGuid();

    private static FeatureDefinition F(string key, string type, string rollout = "available", bool visible = true) =>
        new($"nexthire.{key}", "nexthire", type, null, null, rollout, visible, key, "test");

    private static readonly List<FeatureDefinition> Features = new()
    {
        F("ai.enabled", FeatureValueType.Boolean),
        F("jobs.active.max", FeatureValueType.Capacity),
        F("ai.tokens.monthly", FeatureValueType.Consumption),
        F("messaging.email.monthly", FeatureValueType.Consumption),
        F("integrations.api", FeatureValueType.Boolean, rollout: "disabled"),
        F("ai.budget.monthly", FeatureValueType.Budget, visible: false),
    };

    private static EffectiveEntitlements Resolve(
        AccessDecision? access = null,
        Dictionary<string, EntitlementValue>? plan = null,
        List<AddonContribution>? addons = null,
        List<OverrideValue>? overrides = null,
        Dictionary<string, UsageSnapshot>? usage = null,
        Dictionary<string, long>? capacity = null)
    {
        plan ??= new()
        {
            ["nexthire.ai.enabled"] = new(true, null),
            ["nexthire.jobs.active.max"] = new(null, 10),
            ["nexthire.ai.tokens.monthly"] = new(null, 5_000_000),
            ["nexthire.messaging.email.monthly"] = new(null, 2000),
            ["nexthire.integrations.api"] = new(true, null),
            ["nexthire.ai.budget.monthly"] = new(null, 10),
        };
        var inputs = new EntitlementInputs(Org, "nexthire", "active", "nexthire_starter", "Starter", "month", access ?? new AccessDecision(AccessLevel.Full, "active"),
            new UsagePeriod(Now.AddDays(-5), Now.AddDays(25)), Features, plan, addons ?? new(), overrides ?? new(),
            usage ?? new(), capacity ?? new());
        return EntitlementResolver.Resolve(inputs, Now);
    }

    [Fact]
    public void Plan_values_are_exposed_with_short_keys()
    {
        var e = Resolve();
        Assert.True(e.Get("ai.enabled")!.Enabled);
        Assert.Equal(10, e.Get("jobs.active.max")!.Limit);
        Assert.Equal("plan", e.Get("jobs.active.max")!.Source);
    }

    [Fact]
    public void Missing_plan_value_means_not_included()
    {
        var e = Resolve(plan: new());
        Assert.False(e.Get("ai.enabled")!.Enabled);
        Assert.Equal(0, e.Get("jobs.active.max")!.Limit);
        Assert.Equal("feature_not_included", EntitlementResolver.Check(e, "jobs.active.max", 1).Reason);
    }

    [Fact]
    public void Addons_add_per_quantity_and_unlimited_wins()
    {
        var e = Resolve(addons: new()
        {
            new("nexthire.jobs.active.max", new(null, 5), 3),
            new("nexthire.messaging.email.monthly", new(null, EntitlementValue.Unlimited), 1),
        });
        Assert.Equal(25, e.Get("jobs.active.max")!.Limit);
        Assert.Equal("plan+addon", e.Get("jobs.active.max")!.Source);
        Assert.True(e.Get("messaging.email.monthly")!.Unlimited);
        Assert.Equal("unlimited", EntitlementResolver.Check(e, "messaging.email.monthly", 1_000_000).Reason);
    }

    [Fact]
    public void Active_override_replaces_and_expired_or_future_override_is_ignored()
    {
        var active = Resolve(overrides: new() { new("nexthire.jobs.active.max", new(null, 500), Now.AddDays(-1), Now.AddDays(30)) });
        Assert.Equal(500, active.Get("jobs.active.max")!.Limit);
        Assert.Equal("override", active.Get("jobs.active.max")!.Source);

        var expired = Resolve(overrides: new() { new("nexthire.jobs.active.max", new(null, 500), null, Now.AddSeconds(-1)) });
        Assert.Equal(10, expired.Get("jobs.active.max")!.Limit);

        var future = Resolve(overrides: new() { new("nexthire.jobs.active.max", new(null, 500), Now.AddDays(1), null) });
        Assert.Equal(10, future.Get("jobs.active.max")!.Limit);
    }

    [Fact]
    public void Override_cannot_bypass_suspension()
    {
        var e = Resolve(access: new AccessDecision(AccessLevel.None, "subscription_suspended"),
            overrides: new() { new("nexthire.ai.enabled", new(true, null), null, null) });
        Assert.False(e.Get("ai.enabled")!.Enabled);
        Assert.Equal("access_suspended", EntitlementResolver.Check(e, "ai.enabled", 1).Reason);
    }

    [Fact]
    public void Disabled_rollout_switches_feature_off()
    {
        var e = Resolve();
        Assert.False(e.Get("integrations.api")!.Enabled);
        Assert.Equal("feature_disabled", EntitlementResolver.Check(e, "integrations.api", 1).Reason);
    }

    [Fact]
    public void Consumption_remaining_accounts_for_used_and_reserved()
    {
        var e = Resolve(usage: new() { ["nexthire.messaging.email.monthly"] = new("nexthire.messaging.email.monthly", 1500, 300) });
        var f = e.Get("messaging.email.monthly")!;
        Assert.Equal(200, f.Remaining);
        Assert.True(EntitlementResolver.Check(e, "messaging.email.monthly", 200).Allowed);
        Assert.Equal("limit_exceeded", EntitlementResolver.Check(e, "messaging.email.monthly", 201).Reason);
    }

    [Fact]
    public void Capacity_check_uses_reported_or_supplied_quantity()
    {
        var e = Resolve(capacity: new() { ["nexthire.jobs.active.max"] = 9 });
        Assert.True(EntitlementResolver.Check(e, "jobs.active.max", 1).Allowed);
        Assert.False(EntitlementResolver.Check(e, "jobs.active.max", 2).Allowed);
        Assert.False(EntitlementResolver.Check(e, "jobs.active.max", 1, currentQuantity: 10).Allowed);
    }

    [Fact]
    public void Restricted_access_blocks_new_consumption_but_reports_state()
    {
        var e = Resolve(access: new AccessDecision(AccessLevel.Restricted, "past_due_grace_expired"));
        Assert.Equal("access_restricted", EntitlementResolver.Check(e, "messaging.email.monthly", 1).Reason);
        Assert.Equal("access_restricted", EntitlementResolver.Check(e, "ai.enabled", 1).Reason);
        Assert.Equal(0, e.Get("messaging.email.monthly")!.Remaining);
        // Checking capacity without adding anything is still allowed (existing data stays accessible).
        Assert.True(EntitlementResolver.Check(e, "jobs.active.max", 0).Allowed);
    }

    [Fact]
    public void Unknown_feature_is_denied() => Assert.Equal("unknown_feature", EntitlementResolver.Check(Resolve(), "does.not.exist", 1).Reason);
}
