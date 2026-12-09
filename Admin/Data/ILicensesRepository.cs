namespace NexaApi.Admin.Data;

/// <summary>An org's licenses = one subscription per product (plan) + per-org feature overrides.</summary>
public interface ILicensesRepository
{
    Task<List<ProductSubscriptionRecord>> ListProductSubscriptionsAsync(Guid? orgId = null, CancellationToken cancellationToken = default);
    Task<ProductSubscriptionRecord?> GetProductSubscriptionAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default);
    Task UpsertProductSubscriptionAsync(ProductSubscriptionRecord subscription, CancellationToken cancellationToken = default);
    Task<bool> DeleteProductSubscriptionAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default);

    Task<List<OrgFeatureOverrideRecord>> ListOverridesAsync(Guid? orgId = null, CancellationToken cancellationToken = default);
    Task UpsertOverrideAsync(Guid orgId, string featureKey, string valueJson, CancellationToken cancellationToken = default);
    Task<bool> DeleteOverrideAsync(Guid orgId, string featureKey, CancellationToken cancellationToken = default);
}
