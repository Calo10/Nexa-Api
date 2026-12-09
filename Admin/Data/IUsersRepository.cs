using System.Data;

namespace NexaApi.Admin.Data;

public interface IUsersRepository
{
    Task<UserRecord?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<UserRecord?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<List<UserListRow>> ListAsync(string? search, string? status, int take, CancellationToken cancellationToken = default, Guid? orgId = null);
    Task<List<MembershipRow>> GetMembershipsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid userId, string? fullName, string? status, CancellationToken cancellationToken = default);
    Task<bool> UnlockAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<int> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<Guid> CreateAsync(string email, string? fullName, IDbTransaction transaction, string? passwordHash = null, CancellationToken cancellationToken = default);
    Task<bool> SetPasswordAsync(Guid userId, string passwordHash, CancellationToken cancellationToken = default);
}
