using System.Text.RegularExpressions;
using NexaApi.Billing.Domain;
using static NexaApi.Tests.Billing.CommercialCatalog;

namespace NexaApi.Tests.Billing;

/// <summary>Phase 6 approved LeadSphere commercial configuration, as committed in scripts/billing/007 (generated from one source table).</summary>
public class LeadSphereCatalogTests
{
    private const long GB = 1024L * 1024 * 1024;
    private const string Script007 = "007-billing-seed-leadsphere.sql";
    private static readonly string[] LsPlans = { "leadsphere_starter", "leadsphere_professional", "leadsphere_business" };
    private static readonly string Sql = Script(Script007);
    private static readonly Regex Token = new(@"N'((?:[^']|'')*)'|NULL|-?\d+", RegexOptions.Compiled);

    private static Dictionary<string, (string Type, string Status, bool Visible)> Features() =>
        Regex.Matches(Sql, @"INSERT INTO dbo\.features \([^)]*\) VALUES \((.*)\);")
            .Select(m => Token.Matches(m.Groups[1].Value).Select(x => x.Groups[1].Success ? x.Groups[1].Value : x.Value).ToList())
            .ToDictionary(t => t[0], t => (t[5], t[8], t[9] == "1"));

    private static Dictionary<(string Plan, string Feature), string> Values() =>
        Regex.Matches(Sql, @"INSERT INTO dbo\.plan_features \(plan_id, feature_key, value_json\) SELECT id, N'([^']+)', N'([^']+)' FROM dbo\.plans WHERE \[key\] = N'([^']+)'")
            .ToDictionary(m => (m.Groups[3].Value, m.Groups[1].Value), m => m.Groups[2].Value);

    private static readonly Dictionary<string, (string Type, string Status, bool Visible)> Catalog = Features();
    private static readonly Dictionary<(string, string), string> PlanValues = Values();

    private static decimal? Limit(string plan, string key) => EntitlementValue.Parse(PlanValues[(plan, "leadsphere." + key)]).Limit;
    private static bool? Enabled(string plan, string key) => EntitlementValue.Parse(PlanValues[(plan, "leadsphere." + key)]).Enabled;

    [Fact]
    public void Every_feature_has_an_explicit_valid_value_on_every_plan()
    {
        Assert.Equal(55, Catalog.Count);
        foreach (var (key, f) in Catalog)
            foreach (var plan in LsPlans)
            {
                Assert.True(PlanValues.TryGetValue((plan, key), out var json), $"{plan} has no value for {key} (missing must never mean unlimited)");
                Assert.True(EntitlementValue.Validate(f.Type, EntitlementValue.Parse(json)) is null, $"{plan}/{key}: {json} is not a valid {f.Type}");
            }
        Assert.All(Catalog.Keys, k => Assert.StartsWith("leadsphere.", k));
    }

    [Theory]
    [InlineData("leadsphere_starter", "month", 7900)]
    [InlineData("leadsphere_starter", "year", 75600)]
    [InlineData("leadsphere_professional", "month", 19900)]
    [InlineData("leadsphere_professional", "year", 190800)]
    [InlineData("leadsphere_business", "month", 49900)]
    [InlineData("leadsphere_business", "year", 478800)]
    public void Six_versioned_prices_match_the_approved_pricing(string plan, string interval, long amountMinor)
    {
        var m = Regex.Match(Sql, $@"SELECT id, 1, N'{interval}', 'USD', (\d+), 1, 1, N'{plan}_{interval}_usd_v1' FROM dbo\.plans WHERE \[key\] = N'{plan}'");
        Assert.True(m.Success, $"{plan} {interval} price missing");
        Assert.Equal(amountMinor, long.Parse(m.Groups[1].Value));
    }

    [Fact]
    public void Plans_are_named_like_NextHire_and_created_unpublished_without_an_enterprise_price()
    {
        foreach (var (plan, name) in new[] { ("leadsphere_starter", "Starter"), ("leadsphere_professional", "Professional"), ("leadsphere_business", "Business") })
            Assert.Matches(new Regex($@"VALUES \(N'{plan}', N'{name}', N'month', 'USD', \d+, 0, 1, N'leadsphere', 0, 0, \d, "), Sql);
        Assert.DoesNotMatch(new Regex(@"N'(growth|pro|leadsphere_enterprise|leadsphere_growth|leadsphere_pro)'", RegexOptions.IgnoreCase), Sql);
    }

    public static IEnumerable<object[]> CapacityMatrix() => new[]
    {
        new object[] { "users.max", 1, 3, 5 },
        new object[] { "ai.tokens.monthly", 5_000_000, 20_000_000, 60_000_000 },
        new object[] { "search.market.monthly", 25, 100, 300 },
        new object[] { "prospects.stored.max", 2500, 15000, 50000 },
        new object[] { "searches.saved.max", 5, 25, 100 },
        new object[] { "monitors.active.max", 3, 15, 50 },
        new object[] { "lists.max", 5, 25, -1 },
        new object[] { "icp.profiles.max", 1, 5, 20 },
        new object[] { "signals.history.days", 30, 90, 365 },
        new object[] { "messaging.email.monthly", 500, 3000, 10000 },
        new object[] { "email.accounts.max", 1, 3, 5 },
        new object[] { "outreach.campaigns.max", 3, 15, 50 },
        new object[] { "messaging.email_templates.max", 10, 50, -1 },
        new object[] { "automation.workflows.active.max", 0, 10, 30 },
        new object[] { "automation.executions.monthly", 0, 2500, 10000 },
        new object[] { "storage.bytes.max", 5 * GB, 15 * GB, 50 * GB },
        new object[] { "ai.budget.monthly", 8, 20, 50 },
        new object[] { "data_providers.budget.monthly", 5, 12, 30 },
        new object[] { "infrastructure.budget.monthly", 3, 8, 20 },
    };

    [Theory]
    [MemberData(nameof(CapacityMatrix))]
    public void Capacities_match_the_approved_matrix(string key, long starter, long professional, long business)
    {
        Assert.Equal(starter, Limit("leadsphere_starter", key));
        Assert.Equal(professional, Limit("leadsphere_professional", key));
        Assert.Equal(business, Limit("leadsphere_business", key));
    }

    [Theory]
    [InlineData("ai.tokens.monthly", "consumption")]
    [InlineData("search.market.monthly", "consumption")]
    [InlineData("messaging.email.monthly", "consumption")]
    [InlineData("automation.executions.monthly", "consumption")]
    [InlineData("users.max", "capacity")]
    [InlineData("prospects.stored.max", "capacity")]
    [InlineData("ai.budget.monthly", "budget")]
    public void Monthly_allowances_are_separate_from_persistent_capacities(string key, string type) =>
        Assert.Equal(type, Catalog["leadsphere." + key].Type);

    [Fact]
    public void Internal_budgets_are_never_customer_visible()
    {
        foreach (var (key, f) in Catalog.Where(c => c.Value.Type == "budget")) Assert.False(f.Visible, $"{key} must not be customer visible");
        Assert.Equal(3, Catalog.Count(c => c.Value.Type == "budget"));
    }

    [Theory]
    [InlineData("research.market.enabled", true, true, true)]
    [InlineData("signals.enabled", true, true, true)]
    [InlineData("export.enabled", true, true, true)]
    [InlineData("discovery.automated.enabled", false, true, true)]
    [InlineData("ai.agents.enabled", false, true, true)]
    [InlineData("ai.agents.unlimited", false, true, true)]
    [InlineData("ai.agents.meeting_booker.enabled", false, true, true)]
    [InlineData("ai.agents.list_icp.enabled", false, true, true)]
    [InlineData("support.priority.enabled", false, true, true)]
    [InlineData("api.rest.enabled", false, false, true)]
    [InlineData("webhooks.enabled", false, false, true)]
    [InlineData("roles.custom.enabled", false, false, true)]
    [InlineData("support.account_manager.enabled", false, false, true)]
    public void Booleans_match_the_approved_distribution(string key, bool starter, bool professional, bool business)
    {
        Assert.Equal(starter, Enabled("leadsphere_starter", key));
        Assert.Equal(professional, Enabled("leadsphere_professional", key));
        Assert.Equal(business, Enabled("leadsphere_business", key));
    }

    [Fact]
    public void Higher_tiers_never_lose_anything()
    {
        foreach (var key in Catalog.Keys)
            for (var i = 1; i < LsPlans.Length; i++)
            {
                var lower = EntitlementValue.Parse(PlanValues[(LsPlans[i - 1], key)]);
                var higher = EntitlementValue.Parse(PlanValues[(LsPlans[i], key)]);
                if (lower.Enabled == true) Assert.True(higher.Enabled, $"{key}: {LsPlans[i]} drops a capability");
                if (lower.Limit is { } l && higher.Limit is { } h)
                    Assert.True(h == EntitlementValue.Unlimited || (l != EntitlementValue.Unlimited && h >= l), $"{key}: {LsPlans[i]} has a lower limit");
            }
    }

    [Fact]
    public void Addons_are_LeadSphere_owned_unpublished_and_unvalidated_packages_are_inactive_without_invented_expiry()
    {
        var addons = Regex.Matches(Sql, @"INSERT INTO dbo\.addons \([^)]*\)\s+VALUES \((.*)\);")
            .Select(m => Token.Matches(m.Groups[1].Value).Select(x => x.Groups[1].Success ? x.Groups[1].Value : x.Value).ToList()).ToList();
        Assert.Equal(10, addons.Count);
        foreach (var a in addons)
        {
            Assert.StartsWith("leadsphere_", a[0]);              // never NextHire's codes (or Stripe prices)
            Assert.Equal("leadsphere", a[1]);
            Assert.Equal("0", a[10]);                             // is_public = 0 until published
            var credit = a[5];
            if (credit == "ai_tokens") { Assert.Equal("12", a[7]); Assert.Equal("1", a[9]); }
            if (credit is "market_searches" or "outbound_emails") { Assert.Equal("NULL", a[7]); Assert.Equal("0", a[9]); }
        }
        Assert.Contains(addons, a => a[0] == "leadsphere_extra_user" && a[4] == "recurring");
        Assert.Matches(new Regex(@"a\.code = N'leadsphere_extra_user' AND ae\.feature_key = N'leadsphere\.users\.max'"), Sql);
    }

    [Fact]
    public void Discovery_model_pricing_is_the_verified_global_standard_price()
    {
        Assert.Matches(new Regex(@"VALUES \(N'azure-openai', N'gpt-5-mini', N'leadsphere-discovery', 'USD', 0\.25, 2\.00, 0\.025, 1, 1, 1, '2025-11-01"), Sql);
    }

    [Fact]
    public void Script_007_is_additive_and_does_not_touch_other_products_or_legacy_plans()
    {
        var code = Regex.Replace(Sql, "--.*", "");
        Assert.DoesNotMatch(new Regex(@"\b(DELETE|TRUNCATE|DROP|ALTER|UPDATE)\b", RegexOptions.IgnoreCase), code);
        Assert.DoesNotContain("N'nexthire", code);
        foreach (var legacy in new[] { "free", "starter", "growth", "pro" }) Assert.DoesNotContain($"[key] = N'{legacy}'", code);
    }

    [Fact]
    public void Available_features_are_sold_and_match_the_availability_audit()
    {
        var doc = Doc("leadsphere-feature-availability.md");
        var audited = Regex.Matches(doc, @"^\|\s*`([a-z0-9_.]+)`\s*\|[^\n]*?\|\s*\*\*(available|partial|planned|not implemented)\*\*", RegexOptions.Multiline)
            .ToDictionary(m => "leadsphere." + m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.Equal(Catalog.Count, audited.Count);
        foreach (var (key, f) in Catalog)
        {
            Assert.True(audited.ContainsKey(key), $"{key} is not in the availability audit");
            Assert.Equal(audited[key] == "available", f.Status == "available");
            if (f.Status == "available" && f.Type != "budget")
                Assert.True(LsPlans.Any(p => EntitlementValue.Parse(PlanValues[(p, key)]) is var v && (v.Enabled == true || v.Limit is > 0 or EntitlementValue.Unlimited)),
                    $"{key} is advertised but no plan includes it");
        }
    }

    [Fact]
    public void Search_and_email_credits_are_LeadSphere_only()
    {
        Assert.Equal(CreditTypes.MarketSearches, CreditTypes.ForFeature("search.market.monthly", "leadsphere"));
        Assert.Equal(CreditTypes.OutboundEmails, CreditTypes.ForFeature("messaging.email.monthly", "leadsphere"));
        Assert.Null(CreditTypes.ForFeature("messaging.email.monthly", "nexthire"));
        Assert.Equal(CreditTypes.AiTokens, CreditTypes.ForFeature("ai.tokens.monthly", "leadsphere"));
    }
}
