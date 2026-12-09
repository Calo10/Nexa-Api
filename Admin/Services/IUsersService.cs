using NexaApi.Admin.DTOs.Users;

namespace NexaApi.Admin.Services;

public interface IUsersService
{
    Task<List<UserSummaryDto>> ListAsync(string? search, string? status, int take, CancellationToken cancellationToken = default, Guid? orgId = null);
    Task<UserDetailDto> GetAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserDetailDto> UpdateAsync(Guid userId, UpdateUserRequest request, CancellationToken cancellationToken = default);
    Task<UserDetailDto> UnlockAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserDetailDto> SetPasswordAsync(Guid userId, string password, CancellationToken cancellationToken = default);
    Task<int> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken = default);
}
