using System.Text.Json;
using Microsoft.Data.SqlClient;
using NexaApi.Data;
using NexaApi.DTOs.Features;

namespace NexaApi.Services;

/// <summary>
/// Resolves an organization's features from its per-product subscriptions (dbo.product_subscriptions):
/// <list type="bullet">
/// <item>A product is licensed while its subscription status is trialing, active or past_due.
/// "{product}.enabled" is then true and the product's features come from the subscription plan.</item>
/// <item>A product with a non-granting subscription (unpaid, canceled) reports "{product}.enabled" = false.</item>
/// <item>org_feature_overrides win over plan values, only for features of licensed products.</item>
/// </list>
/// Values keep the stored shape: {"enabled":bool} or {"limit":n}.
/// Falls back to the legacy single subscription per org when product_subscriptions does not exist yet.
/// </summary>
public class FeaturesService : IFeaturesService
{
    private static readonly HashSet<string> GrantingStatuses = new(StringComparer.OrdinalIgnoreCase) { "trialing", "active", "past_due" };
    private const string LegacyDefaultPlanKey = "starter";

    private readonly IFeaturesRepository _featuresRepository;
    private readonly ILogger<FeaturesService> _logger;

    public FeaturesService(IFeaturesRepository featuresRepository, ILogger<FeaturesService> logger)
    {
        _featuresRepository = featuresRepository;
        _logger = logger;
    }

    public async Task<Dictionary<string, object>> GetResolvedFeaturesAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        List<ProductSubscriptionRecord> subscriptions;
        try
        {
            subscriptions = await _featuresRepository.GetProductSubscriptionsForOrgAsync(orgId, cancellationToken);
        }
        catch (SqlException ex) when (ex.Number == 208)
        {
            _logger.LogWarning("product_subscriptions table not found; using legacy per-org subscription resolution");
            return await GetLegacyResolvedFeaturesAsync(orgId, cancellationToken);
        }

        var features = new Dictionary<string, object>();
        var licensedProducts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var subscription in subscriptions)
        {
            var product = subscription.ProductKey;
            var licenseKey = LicenseKey(product);
            if (!GrantingStatuses.Contains(subscription.Status))
            {
                features[licenseKey] = ParseJsonValue("{\"enabled\":false}");
                continue;
            }

            licensedProducts.Add(product);
            var planFeatures = await _featuresRepository.GetPlanFeaturesAsync(subscription.PlanId, cancellationToken);
            foreach (var planFeature in planFeatures.Where(f => BelongsTo(f.FeatureKey, product)))
            {
                features[planFeature.FeatureKey] = ParseJsonValue(planFeature.ValueJson);
            }

            features[licenseKey] = ParseJsonValue("{\"enabled\":true}");
        }

        var orgOverrides = await _featuresRepository.GetOrgFeatureOverridesAsync(orgId, cancellationToken);
        foreach (var orgOverride in orgOverrides)
        {
            var product = ProductOf(orgOverride.FeatureKey);
            if (!licensedProducts.Contains(product) || IsLicenseKey(orgOverride.FeatureKey))
                continue;

            features[orgOverride.FeatureKey] = ParseJsonValue(orgOverride.ValueJson);
        }

        return features;
    }

    /// <summary>Previous rule: single subscription per org (or the active starter plan) + overrides.</summary>
    private async Task<Dictionary<string, object>> GetLegacyResolvedFeaturesAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var subscription = await _featuresRepository.GetSubscriptionForOrgAsync(orgId, cancellationToken);

        Guid planId;
        if (subscription == null)
        {
            var starterPlan = await _featuresRepository.GetPlanByKeyAsync(LegacyDefaultPlanKey, cancellationToken);
            if (starterPlan == null)
            {
                _logger.LogWarning("Starter plan not found, returning empty features");
                return new Dictionary<string, object>();
            }
            planId = starterPlan.Id;
        }
        else
        {
            planId = subscription.PlanId;
        }

        var features = new Dictionary<string, object>();
        foreach (var planFeature in await _featuresRepository.GetPlanFeaturesAsync(planId, cancellationToken))
        {
            features[planFeature.FeatureKey] = ParseJsonValue(planFeature.ValueJson);
        }

        foreach (var orgOverride in await _featuresRepository.GetOrgFeatureOverridesAsync(orgId, cancellationToken))
        {
            features[orgOverride.FeatureKey] = ParseJsonValue(orgOverride.ValueJson);
        }

        return features;
    }

    public bool IsEnabled(Dictionary<string, object> features, string key)
    {
        if (!features.TryGetValue(key, out var value))
        {
            return false;
        }

        if (value is JsonElement jsonElement)
        {
            return jsonElement.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                // Stored shape: {"enabled": bool}
                JsonValueKind.Object when jsonElement.TryGetProperty("enabled", out var enabled) =>
                    enabled.ValueKind == JsonValueKind.True,
                _ => false
            };
        }

        if (value is bool boolValue)
        {
            return boolValue;
        }

        return false;
    }

    public int GetLimit(Dictionary<string, object> features, string key)
    {
        if (!features.TryGetValue(key, out var value))
        {
            return 0;
        }

        if (value is JsonElement jsonElement)
        {
            if (jsonElement.ValueKind == JsonValueKind.Number)
            {
                return jsonElement.GetInt32();
            }

            // Stored shape: {"limit": n} (-1 = unlimited)
            if (jsonElement.ValueKind == JsonValueKind.Object &&
                jsonElement.TryGetProperty("limit", out var limit) &&
                limit.ValueKind == JsonValueKind.Number)
            {
                return limit.GetInt32();
            }
        }

        if (value is int intValue)
        {
            return intValue;
        }

        if (value is long longValue)
        {
            return (int)longValue;
        }

        return 0;
    }

    private static string LicenseKey(string productKey) => $"{productKey}.enabled";

    private static string ProductOf(string featureKey)
    {
        var dot = featureKey.IndexOf('.');
        return dot > 0 ? featureKey[..dot] : featureKey;
    }

    private static bool BelongsTo(string featureKey, string productKey) =>
        string.Equals(ProductOf(featureKey), productKey, StringComparison.OrdinalIgnoreCase);

    private static bool IsLicenseKey(string featureKey) =>
        string.Equals(featureKey, LicenseKey(ProductOf(featureKey)), StringComparison.OrdinalIgnoreCase);

    private object ParseJsonValue(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonElement();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse JSON value: {Json}", json);
            return new JsonElement();
        }
    }
}
