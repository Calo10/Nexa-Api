using Microsoft.AspNetCore.Authorization;
using NexaApi.Admin.Data;

namespace NexaApi.Admin.Services;

/// <summary>
/// Every [Authorize] endpoint requires an admin-console token whose platform_admins row is still active,
/// so disabling an admin in the database revokes access immediately.
/// </summary>
public class PlatformAdminRequirement : IAuthorizationRequirement;

public class PlatformAdminHandler : AuthorizationHandler<PlatformAdminRequirement>
{
    private readonly IPlatformAdminsRepository _admins;

    public PlatformAdminHandler(IPlatformAdminsRepository admins)
    {
        _admins = admins;
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PlatformAdminRequirement requirement)
    {
        if (context.User.FindFirst("role")?.Value != JwtTokenService.AdminRole) return;
        if (!Guid.TryParse(context.User.FindFirst("sub")?.Value, out var adminId)) return;
        if (await _admins.IsActiveAsync(adminId)) context.Succeed(requirement);
    }
}
