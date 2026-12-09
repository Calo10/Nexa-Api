using NexaApi.Billing.Agreements;
using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

/// <summary>Phase 7.1: the agreement entitlement preview tells apart granted / unlimited / explicitly disabled / explicitly zero / unspecified, using the real resolver.</summary>
public class AgreementEntitlementPreviewTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 15, 10, 0, 0, TimeSpan.Zero);
    private const string P = "leadsphere";

    private static FeatureDefinition F(string key, string type, string rollout = "available") =>
        new($"{P}.{key}", P, type, null, null, rollout, true, key, "test");

    private static readonly FeatureDefinition[] Features =
    {
        F("lists.max", FeatureValueType.Capacity),
        F("monitors.max", FeatureValueType.Capacity),
        F("workflows.max", FeatureValueType.Capacity),
        F("ai.tokens.monthly", FeatureValueType.Consumption),
        F("search.market.monthly", FeatureValueType.Consumption),
        F("ai.enabled", FeatureValueType.Boolean),
        F("export.csv", FeatureValueType.Boolean),
        F("storage.bytes.max", FeatureValueType.Capacity, "planned"),
        F("search.classic.monthly", FeatureValueType.Consumption, "planned"),
    };

    private static AgreementEntitlementPreview Build(Dictionary<string, string> negotiated, Dictionary<string, string>? basePlan = null)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in basePlan ?? new()) values[kv.Key] = kv.Value;
        foreach (var kv in negotiated) values[kv.Key] = kv.Value;
        return AgreementService.BuildEntitlementPreview(P, basePlan is null ? null : "leadsphere_professional", Features, values, basePlan ?? new(), negotiated, Now);
    }

    private static EntitlementPreviewRow Row(AgreementEntitlementPreview p, string key) => p.Features.Single(r => r.Key == key);

    [Fact]
    public void A_partial_agreement_shows_what_it_leaves_unspecified_and_requires_acknowledgement()
    {
        // Exactly the Phase 7 finding: only tokens, search depth and users are negotiated; lists / monitors / workflows are never mentioned.
        var p = Build(new() { [$"{P}.ai.tokens.monthly"] = "{\"limit\":50000000}", [$"{P}.search.market.monthly"] = "{\"limit\":200}", [$"{P}.ai.enabled"] = "{\"enabled\":true}" });

        Assert.Equal("unspecified", Row(p, "lists.max").State);
        Assert.Equal("unspecified", Row(p, "lists.max").Origin);
        Assert.Equal(0m, Row(p, "lists.max").Limit);                     // resolves to 0 exactly as the live resolver would
        Assert.Equal("granted", Row(p, "ai.tokens.monthly").State);
        Assert.Equal("negotiated", Row(p, "ai.tokens.monthly").Origin);
        Assert.Equal(new[] { "export.csv", "lists.max", "monitors.max", "workflows.max" }, p.RequiresAcknowledgement.OrderBy(x => x).ToArray());
        Assert.Equal(4, p.Summary.MaterialUnspecified);
    }

    [Fact]
    public void Explicit_zero_and_explicit_disabled_are_not_unspecified_and_need_no_acknowledgement()
    {
        var p = Build(new()
        {
            [$"{P}.lists.max"] = "{\"limit\":0}", [$"{P}.monitors.max"] = "{\"limit\":0}", [$"{P}.workflows.max"] = "{\"limit\":0}",
            [$"{P}.ai.tokens.monthly"] = "{\"limit\":1000}", [$"{P}.search.market.monthly"] = "{\"limit\":1}",
            [$"{P}.ai.enabled"] = "{\"enabled\":false}", [$"{P}.export.csv"] = "{\"enabled\":false}",
        });

        Assert.Equal("zero", Row(p, "lists.max").State);
        Assert.Equal("disabled", Row(p, "export.csv").State);
        Assert.Empty(p.RequiresAcknowledgement);                          // intentional restrictions are preserved, never second-guessed
        Assert.Equal(3, p.Summary.Zero); Assert.Equal(2, p.Summary.Disabled);
    }

    [Fact]
    public void Unlimited_is_distinct_from_zero()
    {
        var p = Build(new() { [$"{P}.lists.max"] = "{\"limit\":-1}", [$"{P}.monitors.max"] = "{\"limit\":0}" });
        Assert.Equal("unlimited", Row(p, "lists.max").State);
        Assert.Equal(-1m, Row(p, "lists.max").Limit);
        Assert.Equal("zero", Row(p, "monitors.max").State);
    }

    [Fact]
    public void A_base_plan_covers_what_the_negotiation_does_not_mention()
    {
        var basePlan = Features.Where(f => f.RolloutStatus == "available")
            .ToDictionary(f => f.Key, f => f.ValueType == FeatureValueType.Boolean ? "{\"enabled\":true}" : "{\"limit\":10}");
        var p = Build(new() { [$"{P}.lists.max"] = "{\"limit\":99}" }, basePlan);

        Assert.Equal("negotiated", Row(p, "lists.max").Origin);
        Assert.Equal(99m, Row(p, "lists.max").Limit);
        Assert.Equal("base_plan", Row(p, "monitors.max").Origin);
        Assert.Empty(p.RequiresAcknowledgement);
    }

    [Fact]
    public void Planned_features_are_never_material_even_when_unspecified()
    {
        var p = Build(new());
        Assert.Equal("unspecified", Row(p, "storage.bytes.max").State);
        Assert.False(Row(p, "storage.bytes.max").Material);
        Assert.False(Row(p, "search.classic.monthly").Material);
        Assert.Equal(2, p.Summary.NotAdvertised);
    }
}
