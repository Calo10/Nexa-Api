using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Services;
using Stripe;

namespace NexaApi.Tests.Billing;

internal static class Ctx
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    public static FeatureDefinition F(string key, string type) => new($"nexthire.{key}", "nexthire", type, null, null, "available", true, key, "test");

    public static EffectiveEntitlements Resolve(Dictionary<string, EntitlementValue> plan, List<AddonContribution>? addons = null,
        Dictionary<string, long>? capacity = null, AccessDecision? access = null)
    {
        var features = new List<FeatureDefinition>
        {
            F("ai.enabled", FeatureValueType.Boolean), F("jobs.active.max", FeatureValueType.Capacity), F("storage.bytes.max", FeatureValueType.Capacity),
            F("pipelines.custom.max", FeatureValueType.Capacity), F("ai.tokens.monthly", FeatureValueType.Consumption), F("ai.budget.monthly", FeatureValueType.Budget),
        };
        var inputs = new EntitlementInputs(Guid.NewGuid(), "nexthire", "active", "nexthire_starter", "Starter", "year", access ?? new AccessDecision(AccessLevel.Full, "active"),
            new UsagePeriod(Now.AddDays(-5), Now.AddDays(25)), features, plan, addons ?? new(), new List<OverrideValue>(), new Dictionary<string, UsageSnapshot>(),
            capacity ?? new());
        return EntitlementResolver.Resolve(inputs, Now);
    }

    public static BillingContext Billing(EffectiveEntitlements e) =>
        new(new OrganizationRow { Id = Guid.NewGuid(), Name = "t", Status = "active" }, "nexthire", null, new AccessDecision(AccessLevel.Full, "active"),
            new UsagePeriod(Now.AddDays(-5), Now.AddDays(25)), new List<FeatureRow>(), e);
}

public class RecurringAddonTests
{
    private static readonly Dictionary<string, EntitlementValue> Starter = new()
    {
        ["nexthire.jobs.active.max"] = new(null, 10),
        ["nexthire.storage.bytes.max"] = new(null, 5L * 1024 * 1024 * 1024),
        ["nexthire.pipelines.custom.max"] = new(null, 1),
    };

    [Fact]
    public void Recurring_addons_extend_the_base_capacity_per_unit()
    {
        var e = Ctx.Resolve(Starter, new() { new("nexthire.jobs.active.max", new(null, 10), 2), new("nexthire.storage.bytes.max", new(null, 25L * 1024 * 1024 * 1024), 1) });
        Assert.Equal(30, e.Get("jobs.active.max")!.Limit);
        Assert.Equal(30L * 1024 * 1024 * 1024, e.Get("storage.bytes.max")!.Limit);
        Assert.Equal("plan+addon", e.Get("jobs.active.max")!.Source);
    }

    [Fact]
    public void Removing_an_addon_blocks_new_resources_but_keeps_existing_ones()
    {
        // With the add-on the org created 25 active jobs; after removal the limit is back to 10.
        var e = Ctx.Resolve(Starter, capacity: new() { ["nexthire.jobs.active.max"] = 25 });
        var check = EntitlementResolver.Check(e, "jobs.active.max", 1);
        Assert.False(check.Allowed);
        Assert.Equal("limit_exceeded", check.Reason);
        Assert.Equal(25, check.Current);   // existing data is reported, never deleted or hidden
    }

    [Fact]
    public void Addon_on_an_unlimited_feature_stays_unlimited() =>
        Assert.True(Ctx.Resolve(new() { ["nexthire.pipelines.custom.max"] = new(null, EntitlementValue.Unlimited) },
            new() { new("nexthire.pipelines.custom.max", new(null, 5), 3) }).Get("pipelines.custom.max")!.Unlimited);

    [Fact]
    public void Recurring_addon_catalog_matches_the_approved_proposal()
    {
        var sql = CommercialCatalog.Script("003-billing-complete-nexthire-entitlements.sql");
        var expected = new (string Code, string Feature, long PerUnit, long Minor)[]
        {
            ("extra_recruiter", "users.recruiter.max", 1, 3900), ("extra_hiring_managers", "users.hiring_manager.max", 5, 1900),
            ("extra_jobs", "jobs.active.max", 10, 4900), ("extra_storage", "storage.bytes.max", 25L * 1024 * 1024 * 1024, 1500),
            ("extra_candidates", "candidates.total.max", 25000, 1900), ("extra_whatsapp_number", "messaging.whatsapp.numbers.max", 1, 2500),
        };
        var features = CommercialCatalog.Features();
        foreach (var (code, feature, perUnit, minor) in expected)
        {
            // recurring, unpublished (is_public = 0)
            Assert.Contains($"VALUES (N'{code}', N'nexthire', ", sql);
            Assert.Matches($@"VALUES \(N'{code}', N'nexthire', N'[^']+', N'[^']+', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0,", sql);
            Assert.Contains($"SELECT id, 1, N'month', 'USD', {minor}, 1, N'{code}_month_usd_v1'", sql);
            Assert.Contains($"N'nexthire.{feature}', N'{{\"limit\":{perUnit}}}'", sql);
            Assert.Equal(FeatureValueType.Capacity, features["nexthire." + feature]);
        }
        Assert.DoesNotContain("agent", string.Join(" ", System.Text.RegularExpressions.Regex.Matches(sql, @"N'recurring'.*").Select(m => m.Value)),
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ai_boost", sql); // AI Boost packs are not modified by 003
    }
}

public class AiBudgetProtectionTests
{
    private static Dictionary<string, EntitlementValue> Plan(decimal? budget)
    {
        var plan = new Dictionary<string, EntitlementValue> { ["nexthire.ai.enabled"] = new(true, null), ["nexthire.ai.tokens.monthly"] = new(null, 5_000_000) };
        if (budget is not null) plan["nexthire.ai.budget.monthly"] = new(null, budget);
        return plan;
    }

    [Fact]
    public void Plan_budget_is_enforced() => Assert.Equal(10m, AiUsageService.BuildAiScope(Ctx.Billing(Ctx.Resolve(Plan(10)))).CostBudget);

    [Fact]
    public void Missing_budget_fails_safe_to_zero() => Assert.Equal(0m, AiUsageService.BuildAiScope(Ctx.Billing(Ctx.Resolve(Plan(null)))).CostBudget);

    [Fact]
    public void Only_an_explicit_unlimited_budget_removes_the_cap() =>
        Assert.Null(AiUsageService.BuildAiScope(Ctx.Billing(Ctx.Resolve(Plan(EntitlementValue.Unlimited)))).CostBudget);

    [Fact]
    public void Ai_scope_always_tracks_cost() => Assert.True(AiUsageService.BuildAiScope(Ctx.Billing(Ctx.Resolve(Plan(10)))).TrackCost);
}

public class LegacyBillingCompatibilityTests
{
    private static string? Route(MethodInfo m) => m.GetCustomAttributes().OfType<HttpMethodAttribute>().FirstOrDefault()?.Template;

    [Fact]
    public void Legacy_v1_billing_endpoints_are_still_exposed()
    {
        var legacy = typeof(NexaApi.Controllers.BillingController);
        Assert.Equal("v1/billing", legacy.GetCustomAttribute<RouteAttribute>()!.Template);
        var routes = legacy.GetMethods().Select(Route).Where(r => r is not null).ToHashSet();
        foreach (var r in new[] { "subscription", "checkout", "cancel", "webhooks/stripe" }) Assert.Contains(r, routes);
    }

    [Fact]
    public void New_billing_routes_do_not_collide_with_legacy_ones()
    {
        var legacy = typeof(NexaApi.Controllers.BillingController).GetMethods().Select(Route).Where(r => r is not null).Select(r => "v1/billing/" + r).ToHashSet();
        var newControllers = typeof(BillingMetrics).Assembly.GetTypes().Where(t => t.Namespace == "NexaApi.Billing.Controllers" && typeof(ControllerBase).IsAssignableFrom(t));
        foreach (var c in newControllers)
        {
            var prefix = c.GetCustomAttribute<RouteAttribute>()?.Template ?? "";
            foreach (var r in c.GetMethods().Select(Route).Where(r => r is not null))
                Assert.DoesNotContain($"{prefix}/{r}".TrimEnd('/'), legacy);
        }
    }
}

public class StripeVersionCompatibilityTests
{
    [Fact]
    public void Sdk_pins_the_api_version_documented_for_the_webhook_endpoint()
    {
        Assert.Equal("2025-12-15.clover", StripeConfiguration.ApiVersion);
        Assert.Contains(StripeConfiguration.ApiVersion, CommercialCatalog.Doc("stripe-setup-checklist.md"));
    }

    [Fact]
    public void Old_api_version_payloads_parse_but_miss_fields_so_objects_are_refetched()
    {
        // Shape of checkout.session.completed rendered with the test account's default version (2018-02-06): no "mode".
        const string payload = """
        {"id":"evt_old","object":"event","api_version":"2018-02-06","created":1764950000,"livemode":false,"pending_webhooks":1,"request":{"id":null,"idempotency_key":null},"type":"checkout.session.completed",
         "data":{"object":{"id":"cs_test_old","object":"checkout.session","client_reference_id":"00000000-0000-0000-0000-000000000001","livemode":false}}}
        """;
        var e = EventUtility.ParseEvent(payload, throwOnApiVersionMismatch: false);
        var session = Assert.IsType<Stripe.Checkout.Session>(e.Data.Object);
        Assert.Null(session.Mode); // the processor must not rely on the payload: it re-fetches the session with the SDK version
        Assert.Throws<StripeException>(() => EventUtility.ParseEvent(payload, throwOnApiVersionMismatch: true));
    }

    [Fact]
    public void Gateway_can_refetch_every_object_whose_payload_shape_matters()
    {
        var methods = typeof(NexaApi.Billing.Stripe.IStripeGateway).GetMethods().Select(m => m.Name).ToHashSet();
        foreach (var m in new[] { "GetSubscriptionAsync", "GetInvoiceAsync", "GetCheckoutSessionAsync", "GetChargeAsync", "GetDisputeAsync" })
            Assert.Contains(m, methods);
    }
}
