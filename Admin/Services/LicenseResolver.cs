using NexaApi.Admin.Data;

namespace NexaApi.Admin.Services;

/// <summary>
/// Mirrors Nexa-Api FeaturesService.GetResolvedFeaturesAsync so the console shows exactly what LeadSphere / NextHire receive:
/// <list type="bullet">
/// <item>Each product is licensed while its product subscription is trialing, active or past_due:
/// "{product}.enabled" = true and the product's features come from the subscription plan.</item>
/// <item>A product with a non-granting subscription (unpaid, canceled) reports "{product}.enabled" = false.</item>
/// <item>org_feature_overrides win over plan values, only for features of licensed products.</item>
/// </list>
/// </summary>
public class LicenseResolver : ILicenseResolver
{
    public static readonly string[] GrantingStatuses = ["trialing", "active", "past_due"];

    private readonly ICatalogRepository _catalog;
    private readonly ILicensesRepository _licenses;

    public LicenseResolver(ICatalogRepository catalog, ILicensesRepository licenses)
    {
        _catalog = catalog;
        _licenses = licenses;
    }

    public static bool Grants(string status) => GrantingStatuses.Contains(status, StringComparer.OrdinalIgnoreCase);

    public async Task<LicensingSnapshot> LoadSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var plans = await _catalog.ListPlansAsync(cancellationToken);
        var planFeatures = await _catalog.ListPlanFeaturesAsync(null, cancellationToken);
        var subscriptions = await _licenses.ListProductSubscriptionsAsync(null, cancellationToken);
        var overrides = await _licenses.ListOverridesAsync(null, cancellationToken);
        var features = await _catalog.ListFeaturesAsync(cancellationToken);
        return new LicensingSnapshot(plans, planFeatures, subscriptions, overrides, features);
    }

    public ResolvedLicense Resolve(Guid orgId, LicensingSnapshot snapshot)
    {
        var products = new Dictionary<string, ResolvedProduct>(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, EffectiveFeature>(StringComparer.OrdinalIgnoreCase);

        foreach (var subscription in snapshot.Subscriptions.Where(s => s.OrgId == orgId))
        {
            var product = subscription.ProductKey;
            var licenseKey = FeatureValue.LicenseKey(product);
            var plan = snapshot.Plans.FirstOrDefault(p => p.Id == subscription.PlanId);
            var licensed = Grants(subscription.Status);
            products[product] = new ResolvedProduct(product, subscription, plan, licensed);

            if (!licensed)
            {
                result[licenseKey] = new EffectiveFeature(licenseKey, FeatureValue.Enabled(false), "subscription", null, null);
                continue;
            }

            foreach (var pf in snapshot.PlanFeatures.Where(f => f.PlanId == subscription.PlanId &&
                         string.Equals(FeatureValue.ProductOf(f.FeatureKey), product, StringComparison.OrdinalIgnoreCase)))
            {
                result[pf.FeatureKey] = new EffectiveFeature(pf.FeatureKey, pf.ValueJson, "plan", pf.ValueJson, null);
            }

            result[licenseKey] = new EffectiveFeature(licenseKey, FeatureValue.Enabled(true), "subscription", null, null);
        }

        foreach (var ov in snapshot.Overrides.Where(o => o.OrgId == orgId))
        {
            var product = FeatureValue.ProductOf(ov.FeatureKey);
            if (!products.TryGetValue(product, out var p) || !p.Licensed || FeatureValue.IsLicenseKey(ov.FeatureKey))
                continue;

            result.TryGetValue(ov.FeatureKey, out var fromPlan);
            result[ov.FeatureKey] = new EffectiveFeature(ov.FeatureKey, ov.ValueJson, "override", fromPlan?.PlanValueJson, ov.ValueJson);
        }

        return new ResolvedLicense(orgId, products, result);
    }
}
