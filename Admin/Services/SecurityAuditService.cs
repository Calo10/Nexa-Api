using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using NexaApi.Admin.Data;
using NexaApi.Billing.Auth;

namespace NexaApi.Admin.Services;

/// <summary>
/// Security events of the administration APIs (sign-in, denied access). Written to the existing audit_log as "admin.security.*".
/// Never stores passwords, tokens, API keys or request bodies. Failed attempts are minimized: no raw e-mail (a short hash and whether the
/// account exists), the client network instead of the full address, and a truncated user agent. Auditing never blocks or fails a request.
/// </summary>
public interface ISecurityAuditService
{
    Task LoginSucceededAsync(Guid adminId, string role, CancellationToken ct = default);
    /// <summary>reason: unknown_account | disabled | locked | invalid_password.</summary>
    Task LoginFailedAsync(string? submittedEmail, Guid? adminId, string reason, CancellationToken ct = default);
    Task BillingTokenIssuedAsync(Guid adminId, CancellationToken ct = default);
    Task AccessDeniedAsync(HttpContext http, string policy, CancellationToken ct = default);
}

public sealed class SecurityAuditService : ISecurityAuditService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IAuditRepository _repository;
    private readonly IHttpContextAccessor _accessor;
    private readonly IPlatformAdminDirectory _directory;
    private readonly ILogger<SecurityAuditService> _logger;

    public SecurityAuditService(IAuditRepository repository, IHttpContextAccessor accessor, IPlatformAdminDirectory directory, ILogger<SecurityAuditService> logger)
    {
        _repository = repository; _accessor = accessor; _directory = directory; _logger = logger;
    }

    public Task LoginSucceededAsync(Guid adminId, string role, CancellationToken ct = default) =>
        WriteAsync("admin.security.login_succeeded", adminId, new { role }, ct);

    public Task LoginFailedAsync(string? submittedEmail, Guid? adminId, string reason, CancellationToken ct = default) =>
        WriteAsync(reason == "disabled" ? "admin.security.login_disabled_account" : "admin.security.login_failed", adminId,
            new { reason, accountKnown = adminId is not null, emailHash = adminId is null ? ShortHash(submittedEmail) : null }, ct);

    public Task BillingTokenIssuedAsync(Guid adminId, CancellationToken ct = default) =>
        WriteAsync("admin.security.billing_token_issued", adminId, new { }, ct);

    public async Task AccessDeniedAsync(HttpContext http, string policy, CancellationToken ct = default)
    {
        Guid? adminId = null; string? role = null;
        if (Guid.TryParse(http.User.FindFirst("sub")?.Value, out var id))
        {
            adminId = id;
            try { role = (await _directory.GetAsync(id, CancellationToken.None))?.Role; } catch { /* auditing only */ }
        }
        var write = !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method);
        var endpoint = http.GetEndpoint() as RouteEndpoint;
        // A known administrator denied a write, or a superadmin-only operation, is a privilege attempt worth alerting on.
        var privilegeAttempt = adminId is not null && (write || policy == BillingPermissions.ConsoleSuperadminPolicy);
        await WriteAsync("admin.security.access_denied", adminId,
            new { policy, method = http.Request.Method, route = endpoint?.RoutePattern.RawText, role, privilegeAttempt }, ct);
    }

    private async Task WriteAsync(string action, Guid? adminId, object data, CancellationToken ct)
    {
        try
        {
            var http = _accessor.HttpContext;
            var payload = new Dictionary<string, object?>
            {
                ["source"] = "nexa-admin-security", ["adminId"] = adminId, ["correlationId"] = http?.TraceIdentifier,
                ["traceId"] = System.Diagnostics.Activity.Current?.TraceId.ToString(), ["at"] = DateTimeOffset.UtcNow, ["data"] = data,
            };
            await _repository.InsertAsync(null, null, action, "platform_admin", adminId, JsonSerializer.Serialize(payload, Json),
                Network(http?.Connection.RemoteIpAddress), Truncate(http?.Request.Headers.UserAgent.ToString(), 80), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write security audit entry {Action}", action);
        }
    }

    /// <summary>IPv4 /24 and IPv6 /48: enough to investigate, not the full client address.</summary>
    public static string? Network(IPAddress? ip)
    {
        if (ip is null) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 4) return $"{b[0]}.{b[1]}.{b[2]}.0/24";
        return b.Length == 16 ? $"{b[0]:x2}{b[1]:x2}:{b[2]:x2}{b[3]:x2}:{b[4]:x2}{b[5]:x2}::/48" : null;
    }

    public static string? ShortHash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim().ToLowerInvariant())))[..12].ToLowerInvariant();

    private static string? Truncate(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];
}

/// <summary>Writes an audit entry whenever an authenticated administrator is refused by an admin policy, then defers to the default behaviour.</summary>
public sealed class AdminAuditAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private static readonly string[] AdminPolicyPrefixes = ["console-perm:", "billing-perm:", BillingPermissions.ConsoleSuperadminPolicy, AdminConsoleAuth.Policy, BillingPermissions.ConsolePolicy];
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            var name = context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy)
                .LastOrDefault(p => p is not null && AdminPolicyPrefixes.Any(x => p.StartsWith(x, StringComparison.Ordinal)));
            if (name is not null)
                await context.RequestServices.GetRequiredService<ISecurityAuditService>().AccessDeniedAsync(context, name);
        }
        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
