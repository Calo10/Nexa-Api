using NexaApi.Admin.DTOs.Organizations;

namespace NexaApi.Admin.Services;

public interface IOrganizationsService
{
    Task<List<OrganizationSummaryDto>> ListAsync(string? search, string? status, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> GetAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> CreateAsync(CreateOrganizationRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> UpdateAsync(Guid orgId, UpdateOrganizationRequest request, CancellationToken cancellationToken = default);

    Task EnsureApprovedPlanAsync(Guid planId, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> UpsertProductSubscriptionAsync(Guid orgId, string productKey, UpsertSubscriptionRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> DeleteProductSubscriptionAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default);

    Task<OrganizationDetailDto> SetOverrideAsync(Guid orgId, string featureKey, SetOverrideRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> DeleteOverrideAsync(Guid orgId, string featureKey, CancellationToken cancellationToken = default);

    Task<OrganizationDeletionPreviewDto> GetDeletionPreviewAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid orgId, DeleteOrganizationRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> AddMemberAsync(Guid orgId, AddMemberRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> AddProductMemberAsync(Guid orgId, string productKey, AddProductMemberRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> UpdateProductMemberAsync(Guid orgId, string productKey, Guid userId, UpdateProductMemberRequest request, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> RemoveProductMemberAsync(Guid orgId, string productKey, Guid userId, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> RemoveMemberAsync(Guid orgId, Guid membershipId, CancellationToken cancellationToken = default);
    Task<OrganizationDetailDto> UpdateMembershipAsync(Guid orgId, Guid membershipId, UpdateMembershipRequest request, CancellationToken cancellationToken = default);
}
