using NexaApi.Admin.DTOs.Organizations;

namespace NexaApi.Admin.DTOs.Users;

public record UserSummaryDto(
    Guid Id,
    string Email,
    string? FullName,
    string Status,
    DateTimeOffset? EmailVerifiedAt,
    bool HasPassword,
    int FailedLoginCount,
    DateTimeOffset? LockedUntil,
    bool IsLocked,
    DateTimeOffset CreatedAt,
    int OrgCount,
    DateTimeOffset? LastSessionAt,
    string? OrgRole = null,
    List<string>? Products = null);

public record UserMembershipDto(Guid MembershipId, Guid OrgId, string OrgName, string OrgStatus, string Role, string Status, DateTimeOffset? JoinedAt);

public record UserDetailDto(UserSummaryDto User, List<UserMembershipDto> Memberships);

public record UpdateUserRequest(string? FullName, string? Status);

public record SetPasswordRequest(string Password);
