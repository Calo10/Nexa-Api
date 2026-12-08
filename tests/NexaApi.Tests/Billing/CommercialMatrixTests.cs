using System.Text.RegularExpressions;
using NexaApi.Billing.Domain;
using static NexaApi.Tests.Billing.CommercialCatalog;

namespace NexaApi.Tests.Billing;

/// <summary>Phase 1.1 approved commercial configuration (2026-12-05) as committed in scripts/billing 002 + 003.</summary>
public class CommercialMatrixTests
{
    private const long GB = 1024L * 1024 * 1024;
    private static readonly Dictionary<(string, string), string> Values = PlanValues();
    private static readonly Dictionary<string, string> Catalog = Features();

    private static decimal? Limit(string plan, string key) => EntitlementValue.Parse(Values[(plan, "nexthire." + key)]).Limit;
    private static bool? Enabled(string plan, string key) => EntitlementValue.Parse(Values[(plan, "nexthire." + key)]).Enabled;

    [Fact]
    public void Every_feature_has_an_explicit_value_on_every_public_plan()
    {
        Assert.Equal(97, Catalog.Count);
        foreach (var key in Catalog.Keys)
            foreach (var plan in Plans)
                Assert.True(Values.ContainsKey((plan, key)), $"{plan} has no value for {key}");
    }

    [Fact]
    public void Values_match_the_feature_type()
    {
        foreach (var ((plan, key), json) in Values.Where(v => Catalog.ContainsKey(v.Key.Item2)))
            Assert.True(EntitlementValue.Validate(Catalog[key], EntitlementValue.Parse(json)) is null, $"{plan}/{key}: {json} is not a valid {Catalog[key]}");
    }

    public static IEnumerable<object[]> ApprovedTable() => new[]
    {
        new object[] { "users.recruiter.max", 3, 8, 20 },
        new object[] { "users.hiring_manager.max", 5, 20, 50 },
        new object[] { "jobs.active.max", 10, 30, 75 },
        new object[] { "candidates.total.max", 10000, 50000, 200000 },
        new object[] { "storage.bytes.max", 5 * GB, 25 * GB, 100 * GB },
        new object[] { "ai.tokens.monthly", 5_000_000, 25_000_000, 75_000_000 },
        new object[] { "ai.budget.monthly", 10, 35, 80 },
        new object[] { "messaging.email.monthly", 2000, 10000, 30000 },
        new object[] { "messaging.whatsapp.monthly", 500, 2500, 7500 },
        new object[] { "messaging.whatsapp.numbers.max", 1, 2, 5 },
        new object[] { "sourcing.campaigns.active.max", 3, 15, 50 },
        new object[] { "sourcing.landing_pages.max", 3, 15, 50 },
        new object[] { "pipelines.custom.max", 1, 10, -1 },
        new object[] { "fields.custom.max", 10, 50, 200 },
        new object[] { "forms.application.max", 3, 20, -1 },
        new object[] { "talent_pools.max", 3, 20, -1 },
        new object[] { "org.departments.max", 3, 10, -1 },
        new object[] { "org.locations.max", 3, 15, -1 },
        new object[] { "messaging.email_templates.max", 20, 100, -1 },
        new object[] { "messaging.whatsapp_templates.max", 10, 50, -1 },
        new object[] { "automation.workflows.active.max", 0, 15, 50 },
        new object[] { "automation.executions.monthly", 0, 5000, 25000 },
        new object[] { "analytics.custom_dashboards.max", 0, 3, 20 },
        new object[] { "support.onboarding.hours", 0, 1, 3 },
    };

    [Theory]
    [MemberData(nameof(ApprovedTable))]
    public void Limits_match_the_approved_table(string key, long starter, long professional, long business)
    {
        Assert.Equal(starter, Limit("nexthire_starter", key));
        Assert.Equal(professional, Limit("nexthire_professional", key));
        Assert.Equal(business, Limit("nexthire_business", key));
    }

    [Theory]
    [InlineData("ai.enabled", true, true, true)]
    [InlineData("ai.agents.enabled", false, true, true)]
    [InlineData("ai.agents.unlimited", false, true, true)]
    [InlineData("automation.enabled", false, true, true)]
    [InlineData("jobs.archived.unlimited", true, true, true)]
    [InlineData("hires.completed.unlimited", true, true, true)]
    [InlineData("ai.resume_parsing.enabled", true, true, true)]
    [InlineData("support.email.enabled", true, true, true)]
    [InlineData("messaging.bulk.enabled", false, true, true)]
    [InlineData("integrations.microsoft365.enabled", false, true, true)]
    [InlineData("support.priority.enabled", false, true, true)]
    [InlineData("ai.agents.advanced_configuration.enabled", false, false, true)]
    [InlineData("integrations.api.enabled", false, false, true)]
    [InlineData("security.custom_roles.enabled", false, false, true)]
    [InlineData("support.account_manager.enabled", false, false, true)]
    public void Booleans_match_the_approved_tiers(string key, bool starter, bool professional, bool business)
    {
        Assert.Equal(starter, Enabled("nexthire_starter", key));
        Assert.Equal(professional, Enabled("nexthire_professional", key));
        Assert.Equal(business, Enabled("nexthire_business", key));
    }

    [Fact]
    public void Higher_tiers_never_lose_anything()
    {
        foreach (var key in Catalog.Keys)
            for (var i = 1; i < Plans.Length; i++)
            {
                var lower = EntitlementValue.Parse(Values[(Plans[i - 1], key)]);
                var higher = EntitlementValue.Parse(Values[(Plans[i], key)]);
                if (lower.Enabled == true) Assert.True(higher.Enabled, $"{key}: {Plans[i]} drops a capability of {Plans[i - 1]}");
                if (lower.Limit is { } l && higher.Limit is { } h)
                    Assert.True(h == EntitlementValue.Unlimited || (l != EntitlementValue.Unlimited && h >= l), $"{key}: {Plans[i]} has a lower limit than {Plans[i - 1]}");
            }
    }

    [Fact]
    public void Script_003_is_additive_and_does_not_touch_legacy_plans()
    {
        var sql = Script("003-billing-complete-nexthire-entitlements.sql");
        Assert.DoesNotMatch(new Regex(@"\b(DELETE|TRUNCATE|DROP|ALTER)\b", RegexOptions.IgnoreCase), Regex.Replace(sql, "--.*", ""));
        foreach (var legacy in new[] { "free", "starter", "growth", "pro" })
            Assert.DoesNotContain($"N'{legacy}'", sql);
    }
}

/// <summary>Rollout (availability) may only advertise features that a plan actually sells and that the audit verified.</summary>
public class FeatureAvailabilityTests
{
    private static readonly Dictionary<(string, string), string> Values = PlanValues();

    [Fact]
    public void Available_features_are_sold_by_at_least_one_plan()
    {
        foreach (var key in RolledOut("available").Concat(RolledOut("beta")))
        {
            var sold = Plans.Any(p => EntitlementValue.Parse(Values[(p, key)]) is var v && (v.Enabled == true || v.Limit is > 0 or EntitlementValue.Unlimited));
            Assert.True(sold, $"{key} is advertised but no plan includes it");
        }
    }

    [Fact]
    public void Rollout_matches_the_availability_audit()
    {
        var doc = Doc("nexthire-feature-availability.md");
        var audited = Regex.Matches(doc, @"^\|\s*`([a-z0-9_.]+)`\s*\|[^\n]*?\|\s*\*\*(available|partial|planned|not implemented|unable to verify)\*\*", RegexOptions.Multiline)
            .ToDictionary(m => "nexthire." + m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.NotEmpty(audited);
        foreach (var key in RolledOut("available"))
            Assert.True(audited.TryGetValue(key, out var status) && status == "available", $"{key} is rolled out as available but the audit says {status ?? "nothing"}");
        foreach (var (key, status) in audited.Where(a => a.Value == "available"))
            Assert.Contains(key, RolledOut("available"));
    }
}
