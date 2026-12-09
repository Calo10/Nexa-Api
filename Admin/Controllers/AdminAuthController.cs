using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Admin.DTOs.Auth;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/auth")]
public class AdminAuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IBillingTokenService _billingTokens;
    private readonly ISecurityAuditService _security;

    public AdminAuthController(IAuthService authService, IBillingTokenService billingTokens, ISecurityAuditService security)
    {
        _security = security;
        _authService = authService;
        _billingTokens = billingTokens;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("admin-login")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(AuthResponse))]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.LoginAsync(request.Email, request.Password, cancellationToken);
        return result is null
            ? Unauthorized(new { error = "Invalid credentials or not authorized for the admin console.", code = "invalid_credentials" })
            : Ok(result);
    }

    [HttpGet("me")]
    [Authorize(Policy = AdminConsoleAuth.Policy)]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(AdminUserDto))]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var user = await _authService.GetCurrentAsync(cancellationToken);
        return user is null ? Unauthorized(new { error = "Session is no longer valid." }) : Ok(user);
    }

    /// <summary>
    /// Short-lived (≤ 30 min, default 10) delegation token for the Nexa-Api billing administration API.
    /// Requires an active platform admin session; billing permissions are evaluated by Nexa-Api from the database, not from this token.
    /// </summary>
    [HttpPost("billing-token")]
    [Authorize(Policy = AdminConsoleAuth.Policy)]
    [EnableRateLimiting("admin-billing-token")]
    public async Task<IActionResult> BillingToken(CancellationToken cancellationToken)
    {
        if (!_billingTokens.IsConfigured)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "The billing administration API is not configured for this environment.", code = "billing_api_not_configured" });
        var user = await _authService.GetCurrentAsync(cancellationToken);
        if (user is null) return Unauthorized(new { error = "Session is no longer valid." });
        var (token, expiresAt) = _billingTokens.Issue(user.Id, user.Email, user.FullName, user.Role);
        await _security.BillingTokenIssuedAsync(user.Id, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Ok(new { token, expiresAt });
    }
}
