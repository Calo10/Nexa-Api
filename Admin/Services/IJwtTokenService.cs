namespace NexaApi.Admin.Services;

public interface IJwtTokenService
{
    (string Token, DateTimeOffset ExpiresAt) GenerateToken(Guid adminId, string email, string? fullName, string adminRole);
}
