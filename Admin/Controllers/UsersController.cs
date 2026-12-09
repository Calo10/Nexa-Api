using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Users;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/users")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class UsersController : ControllerBase
{
    private readonly IUsersService _usersService;

    public UsersController(IUsersService usersService)
    {
        _usersService = usersService;
    }

    [Authorize(Policy = ConsolePolicies.OrganizationsRead)]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<UserSummaryDto>))]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? status, [FromQuery] Guid? orgId, [FromQuery] int take = 200, CancellationToken cancellationToken = default) =>
        Ok(await _usersService.ListAsync(search, status, take, cancellationToken, orgId));

    [Authorize(Policy = ConsolePolicies.OrganizationsRead)]
    [HttpGet("{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(UserDetailDto))]
    public async Task<IActionResult> Get(Guid userId, CancellationToken cancellationToken) =>
        Ok(await _usersService.GetAsync(userId, cancellationToken));

    [Authorize(Policy = ConsolePolicies.SuperadminOnly)]
    [HttpPatch("{userId:guid}")]
    public async Task<IActionResult> Update(Guid userId, [FromBody] UpdateUserRequest request, CancellationToken cancellationToken) =>
        Ok(await _usersService.UpdateAsync(userId, request, cancellationToken));

    [Authorize(Policy = ConsolePolicies.SuperadminOnly)]
    [HttpPost("{userId:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid userId, CancellationToken cancellationToken) =>
        Ok(await _usersService.UnlockAsync(userId, cancellationToken));

    [Authorize(Policy = ConsolePolicies.SuperadminOnly)]
    [HttpPost("{userId:guid}/password")]
    public async Task<IActionResult> SetPassword(Guid userId, [FromBody] SetPasswordRequest request, CancellationToken cancellationToken) =>
        Ok(await _usersService.SetPasswordAsync(userId, request.Password, cancellationToken));

    [Authorize(Policy = ConsolePolicies.SuperadminOnly)]
    [HttpPost("{userId:guid}/revoke-sessions")]
    public async Task<IActionResult> RevokeSessions(Guid userId, CancellationToken cancellationToken) =>
        Ok(new { revoked = await _usersService.RevokeSessionsAsync(userId, cancellationToken) });
}
