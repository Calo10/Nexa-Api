using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace NexaApi.Admin.Services;

/// <summary>Issues admin-console JWTs for platform_admins (own issuer/audience; never accepted by Nexa-Api or the products).</summary>
public class JwtTokenService : IJwtTokenService
{
    public const string AdminRole = "platform_admin";

    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _minutes;
    private readonly SymmetricSecurityKey _signingKey;

    public JwtTokenService(IConfiguration configuration)
    {
        var jwt = configuration.GetSection("AdminConsole:Jwt");
        _issuer = jwt["Issuer"] ?? "nexa-admin-api";
        _audience = jwt["Audience"] ?? "nexa-admin-web";
        _minutes = int.TryParse(jwt["AccessTokenExpirationMinutes"], out var m) && m > 0 ? m : 480;
        var key = jwt["SecretKey"] ?? throw new InvalidOperationException("JwtSettings:SecretKey is not configured");
        _signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
    }

    public (string Token, DateTimeOffset ExpiresAt) GenerateToken(Guid adminId, string email, string? fullName, string adminRole)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(_minutes);
        var claims = new Dictionary<string, object>
        {
            ["sub"] = adminId.ToString(),
            ["email"] = email,
            ["role"] = AdminRole,
            ["admin_role"] = adminRole
        };
        if (!string.IsNullOrWhiteSpace(fullName)) claims["name"] = fullName;

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _issuer,
            Audience = _audience,
            Claims = claims,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256)
        });

        return (token, expires);
    }
}
