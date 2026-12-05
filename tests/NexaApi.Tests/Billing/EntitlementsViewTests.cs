using System.Text.Json;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Dtos;
using Xunit;

namespace NexaApi.Tests.Billing;

/// <summary>Contract of the entitlements view consumed by products (internal) and customers.</summary>
public class EntitlementsViewTests
{
    private static EffectiveEntitlements Sample()
    {
        var visible = new EffectiveFeature("jobs.active.max", FeatureValueType.Capacity, true, 10, false, 4, null, 6, "plan", RolloutStatus.Available, "jobs", null, true);
        var hidden = new EffectiveFeature("internal.budget", FeatureValueType.Consumption, true, 5, false, 1, 0, 4, "override", RolloutStatus.Available, "usd", "month", false);
        return new EffectiveEntitlements(Guid.NewGuid(), "nexthire", "active", "nexthire_starter", "Starter", "month", AccessLevel.Full, "active", null, null,
            new Dictionary<string, EffectiveFeature> { [visible.Key] = visible, [hidden.Key] = hidden }, DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Internal_view_flags_customer_visibility_so_products_can_filter()
    {
        var json = JsonSerializer.SerializeToElement(BillingViews.Entitlements(Sample(), customerView: false));
        var features = json.GetProperty("features");
        Assert.True(features.GetProperty("jobs.active.max").GetProperty("customerVisible").GetBoolean());
        Assert.False(features.GetProperty("internal.budget").GetProperty("customerVisible").GetBoolean());
        Assert.Equal("override", features.GetProperty("internal.budget").GetProperty("source").GetString());
    }

    [Fact]
    public void Customer_view_hides_internal_features_and_sources()
    {
        var json = JsonSerializer.SerializeToElement(BillingViews.Entitlements(Sample(), customerView: true));
        var features = json.GetProperty("features");
        Assert.False(features.TryGetProperty("internal.budget", out _));
        Assert.Equal(JsonValueKind.Null, features.GetProperty("jobs.active.max").GetProperty("source").ValueKind);
    }
}
