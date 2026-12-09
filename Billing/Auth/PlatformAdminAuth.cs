using System.Text;
using Dapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using NexaApi.Data;

namespace NexaApi.Billing.Auth;

/// <summary>
/// Human access to the billing administration API for CreativeOne platform administrators (dbo.platform_admins).
/// The Nexa admin console API (Nexa-Web/server) authenticates the admin and issues a short-lived token
/// (issuer nexa-admin-api, audience nexa-api-billing, signed with Billing:AdminAuth:SigningKey). Nexa-Api only trusts the token for the
/// admin's identity: status and permissions are read from the database on every request (cached briefly), so disabling an admin or
/// revoking a grant takes effect within the cache window. Organization JWTs are never accepted on admin routes.
/// </summary>
public class PlatformAdminAuthOptions
{
    public const string SectionName = "Billing:AdminAuth";
    public bool Enabled { get; set; } = true;
    public string Issuer { get; set; } = "nexa-admin-api";
    public string Audience { get; set; } = "nexa-api-billing";
    /// <summary>HS256 key shared only with the admin console API (env Billing__AdminAuth__SigningKey / Key Vault). At least 32 bytes.</summary>
    public string SigningKey { get; set; } = "";
    /// <summary>Tokens living longer than this are rejected even if signed (they must be short-lived).</summary>
    public int MaxTokenLifetimeMinutes { get; set; } = 30;
    /// <summary>
    /// 0 (default) = status and permissions are read from the database on every request, so disabling an administrator or changing a permission
    /// takes effect on the next request, on every API instance. A value above 0 trades that guarantee for fewer queries and is not recommended.
    /// </summary>
    public int PermissionCacheSeconds { get; set; } = 0;
}

public static class PlatformAdminAuth
{
    public const string Scheme = "NexaPlatformAdmin";

    public static void Configure(JwtBearerOptions options, PlatformAdminAuthOptions cfg)
    {
        options.MapInboundClaims = false;
        var key = string.IsNullOrWhiteSpace(cfg.SigningKey) ? null : new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg.SigningKey));
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = cfg.Issuer,
            ValidateAudience = true,
            ValidAudience = cfg.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            // Without a configured key nothing validates (feature off).
            IssuerSigningKey = key ?? new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"))),
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            // The identity is tagged with the scheme name; BillingPermissionHandler only trusts identities of this scheme.
            AuthenticationType = Scheme,
            NameClaimType = "email",
            ClockSkew = TimeSpan.FromMinutes(1),
            LifetimeValidator = (notBefore, expires, _, _) =>
                expires is { } exp && exp > DateTime.UtcNow.AddMinutes(-1)
                && (notBefore is null || exp - notBefore.Value <= TimeSpan.FromMinutes(cfg.MaxTokenLifetimeMinutes)),
        };
        options.Events = new JwtBearerEvents
        {
            // Only bearer tokens of this issuer are handled here; other bearer tokens (org JWTs) simply fail this scheme.
            OnMessageReceived = ctx =>
            {
                if (!cfg.Enabled || key is null) ctx.NoResult();
                return Task.CompletedTask;
            },
        };
    }
}

public sealed record PlatformAdmin(Guid Id, string Email, string? FullName, string Role, bool IsActive, IReadOnlySet<string> Permissions, IReadOnlyList<string> Grants);

public interface IPlatformAdminDirectory
{
    Task<PlatformAdmin?> GetAsync(Guid adminId, CancellationToken ct);
}

/// <summary>Reads platform_admins + platform_admin_permissions (cached for a few seconds).</summary>
public sealed class PlatformAdminDirectory : IPlatformAdminDirectory
{
    private readonly IDbConnectionFactory _db;
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _ttl;
    private readonly ILogger<PlatformAdminDirectory> _logger;

    public PlatformAdminDirectory(IDbConnectionFactory db, IMemoryCache cache, Microsoft.Extensions.Options.IOptions<PlatformAdminAuthOptions> options,
        ILogger<PlatformAdminDirectory> logger)
    {
        _db = db;
        _cache = cache;
        _ttl = TimeSpan.FromSeconds(Math.Clamp(options.Value.PermissionCacheSeconds, 0, 300));
        _logger = logger;
    }

    public async Task<PlatformAdmin?> GetAsync(Guid adminId, CancellationToken ct)
    {
        if (_ttl > TimeSpan.Zero && _cache.TryGetValue(("platform-admin", adminId), out PlatformAdmin? cached)) return cached;
        PlatformAdmin? admin;
        try
        {
            using var c = _db.CreateConnection();
            var row = await c.QueryFirstOrDefaultAsync<(Guid Id, string Email, string? FullName, string Role, string Status, DateTimeOffset? LockedUntil)>(
                new CommandDefinition("SELECT id, email, full_name, role, status, locked_until FROM dbo.platform_admins WHERE id = @Id",
                    new { Id = adminId }, cancellationToken: ct));
            if (row.Id == Guid.Empty) admin = null;
            else
            {
                var grants = (await c.QueryAsync<string>(new CommandDefinition(@"
                    IF OBJECT_ID(N'dbo.platform_admin_permissions', N'U') IS NOT NULL
                        SELECT permission FROM dbo.platform_admin_permissions WHERE admin_id = @Id",
                    new { Id = adminId }, cancellationToken: ct))).ToList();
                var permissions = new HashSet<string>(BillingPermissions.ForRole(row.Role), StringComparer.Ordinal);
                foreach (var g in grants.Where(BillingPermissions.IsKnown)) permissions.Add(g);
                admin = new PlatformAdmin(row.Id, row.Email, row.FullName, row.Role, row.Status == "active", permissions, grants);
            }
        }
        catch (SqlException ex) when (ex.Number == 208)
        {
            _logger.LogWarning("dbo.platform_admins does not exist; platform admin access to billing is unavailable");
            admin = null;
        }
        if (_ttl > TimeSpan.Zero) _cache.Set(("platform-admin", adminId), admin, _ttl);
        return admin;
    }
}
