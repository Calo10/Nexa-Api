using NexaApi.Admin.DTOs.Catalog;

namespace NexaApi.Admin.Services;

public interface IPlansService
{
    Task<List<PlanDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<PlanDto> GetAsync(Guid planId, CancellationToken cancellationToken = default);
    Task<PlanDto> CreateAsync(UpsertPlanRequest request, CancellationToken cancellationToken = default);
    Task<PlanDto> UpdateAsync(Guid planId, UpsertPlanRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid planId, CancellationToken cancellationToken = default);
    Task<PlanDto> ReplaceFeaturesAsync(Guid planId, ReplacePlanFeaturesRequest request, CancellationToken cancellationToken = default);
}
