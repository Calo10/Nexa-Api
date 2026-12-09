using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Users;
using NexaApi.Admin.Exceptions;

namespace NexaApi.Admin.Services;

public class UsersService : IUsersService
{
    private readonly IUsersRepository _users;
    private readonly IAuditService _audit;

    public UsersService(IUsersRepository users, IAuditService audit)
    {
        _users = users;
        _audit = audit;
    }

    public async Task<List<UserSummaryDto>> ListAsync(string? search, string? status, int take, CancellationToken cancellationToken = default, Guid? orgId = null)
    {
        var rows = await _users.ListAsync(search, status, Math.Clamp(take, 1, 1000), cancellationToken, orgId);
        return rows.Select(r => ToSummary(r, r.OrgCount, r.LastSessionAt) with
        {
            OrgRole = r.OrgRole,
            Products = orgId is null ? null : (r.ProductKeys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
        }).ToList();
    }

    public async Task<UserDetailDto> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await _users.GetByIdAsync(userId, cancellationToken);
        if (user is null || user.DeletedAt is not null) throw AdminApiException.NotFound("User not found.");
        var memberships = await _users.GetMembershipsAsync(userId, cancellationToken);
        var lastSession = (await _users.ListAsync(user.Email, null, 1, cancellationToken)).FirstOrDefault(u => u.Id == userId)?.LastSessionAt;

        return new UserDetailDto(
            ToSummary(user, memberships.Count(m => m.Status != "removed"), lastSession),
            memberships.Select(m => new UserMembershipDto(m.MembershipId, m.OrgId, m.OrgName, m.OrgStatus, m.Role, m.Status, m.JoinedAt)).ToList());
    }

    public async Task<UserDetailDto> UpdateAsync(Guid userId, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        var before = await GetAsync(userId, cancellationToken);
        if (request.Status is not null && !Validation.OneOf(request.Status, Validation.UserStatuses))
            throw AdminApiException.BadRequest("Status must be 'active' or 'disabled'.");
        if (request.FullName is { Length: > 200 })
            throw AdminApiException.BadRequest("Full name is too long (max 200 characters).");

        await _users.UpdateAsync(userId, request.FullName, request.Status, cancellationToken);

        var revoked = 0;
        if (request.Status == "disabled" && before.User.Status != "disabled")
            revoked = await _users.RevokeSessionsAsync(userId, cancellationToken);

        var action = request.Status is not null && request.Status != before.User.Status
            ? (request.Status == "disabled" ? "user.disabled" : "user.enabled")
            : "user.updated";
        await _audit.LogAsync(action, null, "user", userId, new
        {
            before.User.Email,
            before = new { before.User.FullName, before.User.Status },
            after = new { request.FullName, request.Status },
            revokedSessions = revoked
        }, cancellationToken);
        return await GetAsync(userId, cancellationToken);
    }

    public async Task<UserDetailDto> UnlockAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var before = await GetAsync(userId, cancellationToken);
        await _users.UnlockAsync(userId, cancellationToken);
        await _audit.LogAsync("user.unlocked", null, "user", userId,
            new { before.User.Email, before.User.FailedLoginCount, before.User.LockedUntil }, cancellationToken);
        return await GetAsync(userId, cancellationToken);
    }

    public async Task<UserDetailDto> SetPasswordAsync(Guid userId, string password, CancellationToken cancellationToken = default)
    {
        var user = await GetAsync(userId, cancellationToken);
        var policyError = Validation.PasswordPolicyError(password);
        if (policyError is not null) throw AdminApiException.BadRequest(policyError);

        await _users.SetPasswordAsync(userId, Validation.HashUserPassword(password), cancellationToken);
        await _audit.LogAsync("user.password_set", null, "user", userId, new { user.User.Email }, cancellationToken);
        return await GetAsync(userId, cancellationToken);
    }

    public async Task<int> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await GetAsync(userId, cancellationToken);
        var count = await _users.RevokeSessionsAsync(userId, cancellationToken);
        await _audit.LogAsync("user.sessions_revoked", null, "user", userId, new { user.User.Email, count }, cancellationToken);
        return count;
    }

    private static UserSummaryDto ToSummary(UserRecord u, int orgCount, DateTimeOffset? lastSession) => new(
        u.Id, u.Email, u.FullName, u.Status, u.EmailVerifiedAt, !string.IsNullOrEmpty(u.PasswordHash),
        u.FailedLoginCount, u.LockedUntil, u.LockedUntil.HasValue && u.LockedUntil.Value > Sql.UtcNow,
        u.CreatedAt, orgCount, lastSession);
}
