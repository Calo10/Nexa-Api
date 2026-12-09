namespace NexaApi.Admin.Data;

/// <summary>Products are modelled as feature-key prefixes; plans bundle feature values.</summary>
public interface ICatalogRepository
{
    Task<List<FeatureRecord>> ListFeaturesAsync(CancellationToken cancellationToken = default);
    Task<FeatureRecord?> GetFeatureAsync(string key, CancellationToken cancellationToken = default);
    Task CreateFeatureAsync(string key, string? description, CancellationToken cancellationToken = default);
    Task<bool> UpdateFeatureAsync(string key, string? description, CancellationToken cancellationToken = default);
    Task<bool> DeleteFeatureAsync(string key, CancellationToken cancellationToken = default);

    Task<List<PlanRecord>> ListPlansAsync(CancellationToken cancellationToken = default);
    Task<PlanRecord?> GetPlanAsync(Guid planId, CancellationToken cancellationToken = default);
    Task<PlanRecord?> GetPlanByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<Guid> CreatePlanAsync(PlanRecord plan, CancellationToken cancellationToken = default);
    Task<bool> UpdatePlanAsync(PlanRecord plan, CancellationToken cancellationToken = default);
    Task<bool> DeletePlanAsync(Guid planId, CancellationToken cancellationToken = default);

    Task<List<PlanFeatureRecord>> ListPlanFeaturesAsync(Guid? planId = null, CancellationToken cancellationToken = default);
    Task ReplacePlanFeaturesAsync(Guid planId, IReadOnlyCollection<PlanFeatureRecord> features, CancellationToken cancellationToken = default);
}
