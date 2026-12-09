using NexaApi.Admin.Data;

namespace NexaApi.Admin.Services;

public record EffectiveFeature(string FeatureKey, string ValueJson, string Source, string? PlanValueJson, string? OverrideValueJson);

/// <summary>One product for one org: its subscription (if any), plan, and whether it is licensed.</summary>
public record ResolvedProduct(string ProductKey, ProductSubscriptionRecord? Subscription, PlanRecord? Plan, bool Licensed);

public record ResolvedLicense(
    Guid OrgId,
    IReadOnlyDictionary<string, ResolvedProduct> Products,
    IReadOnlyDictionary<string, EffectiveFeature> Features);

/// <summary>Snapshot of the licensing tables, loaded once and resolved in memory for many orgs.</summary>
public record LicensingSnapshot(
    IReadOnlyList<PlanRecord> Plans,
    IReadOnlyList<PlanFeatureRecord> PlanFeatures,
    IReadOnlyList<ProductSubscriptionRecord> Subscriptions,
    IReadOnlyList<OrgFeatureOverrideRecord> Overrides,
    IReadOnlyList<FeatureRecord> Features);

public interface ILicenseResolver
{
    Task<LicensingSnapshot> LoadSnapshotAsync(CancellationToken cancellationToken = default);
    ResolvedLicense Resolve(Guid orgId, LicensingSnapshot snapshot);
}
