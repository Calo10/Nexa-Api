using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace NexaApi.Admin.Services;

/// <summary>
/// Short-lived delegation token for the Nexa-Api billing administration API (v1/admin/billing).
/// Issuer nexa-admin-api, audience nexa-api-billing, signed with Billing:AdminAuth:SigningKey — a key distinct from the console session key,
/// shared only with Nexa-Api (Billing:AdminAuth:SigningKey). It carries the admin identity only: Nexa-Api re-reads the admin's status
/// and billing permissions from dbo.platform_admins / dbo.platform_admin_permissions on every request.
/// </summary>
public interface IBillingTokenService
{
    bool IsConfigured { get; }
    (string Token, DateTimeOffset ExpiresAt) Issue(Guid adminId, string email, string? fullName, string adminRole);
}

public class BillingTokenService : IBillingTokenService
{
    public const string Audience = "nexa-api-billing";

    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _minutes;
    private readonly SymmetricSecurityKey? _key;

    public BillingTokenService(IConfiguration configuration)
    {
        var section = configuration.GetSection("Billing:AdminAuth");
        _issuer = section["Issuer"] ?? "nexa-admin-api";
        _audience = section["Audience"] ?? "nexa-api-billing";
        _minutes = Math.Clamp(int.TryParse(configuration["AdminConsole:BillingTokenMinutes"], out var m) ? m : 10, 1, 30);
        var key = section["SigningKey"];
        if (!string.IsNullOrWhiteSpace(key))
        {
            if (Encoding.UTF8.GetByteCount(key) < 32) throw new InvalidOperationException("Billing:AdminAuth:SigningKey must be at least 32 bytes");
            if (key == configuration["AdminConsole:Jwt:SecretKey"])
                throw new InvalidOperationException("Billing:AdminAuth:SigningKey must differ from AdminConsole:Jwt:SecretKey");
            _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        }
    }

    public bool IsConfigured => _key is not null;

    public (string Token, DateTimeOffset ExpiresAt) Issue(Guid adminId, string email, string? fullName, string adminRole)
    {
        if (_key is null) throw new InvalidOperationException("Billing:AdminAuth:SigningKey is not configured");
        var expires = DateTimeOffset.UtcNow.AddMinutes(_minutes);
        var claims = new Dictionary<string, object> { ["sub"] = adminId.ToString(), ["email"] = email, ["admin_role"] = adminRole };
        if (!string.IsNullOrWhiteSpace(fullName)) claims["name"] = fullName;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _issuer,
            Audience = _audience,
            Claims = claims,
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow.AddSeconds(-5),
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }
}
