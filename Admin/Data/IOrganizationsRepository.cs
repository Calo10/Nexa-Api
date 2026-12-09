namespace NexaApi.Admin.Data;

public interface IOrganizationsRepository
{
    Task<List<OrganizationListRow>> ListAsync(string? search, string? status, CancellationToken cancellationToken = default);
    Task<OrganizationRecord?> GetByIdAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<List<MembershipRow>> GetMembersAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<List<InviteRow>> GetPendingInvitesAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken = default);
    Task<Guid> CreateAsync(string name, string slug, string timezone, string ownerEmail, string? ownerFullName, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid orgId, string? name, string? status, string? timezone, CancellationToken cancellationToken = default);
    Task<MembershipRow?> GetMembershipAsync(Guid orgId, Guid membershipId, CancellationToken cancellationToken = default);
    Task<int> CountActiveOwnersAsync(Guid orgId, CancellationToken cancellationToken = default);
    /// <summary>Adds (or re-activates) a membership; creates the Nexa user when the email does not exist.</summary>
    Task<AddMemberResult> AddMemberAsync(Guid orgId, string email, string? fullName, string role, string? passwordHash, CancellationToken cancellationToken = default);
    Task<OrganizationDeletionImpact> GetDeletionImpactAsync(Guid orgId, CancellationToken cancellationToken = default);
    /// <summary>Deletes the organization (FK cascades) and the users that belonged only to it, in one transaction.</summary>
    Task<OrganizationDeletionImpact> DeleteAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<bool> UpdateMembershipAsync(Guid membershipId, string? role, string? status, CancellationToken cancellationToken = default);
}
