using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Auth;

namespace NexaApi.Admin.Services;

/// <summary>
/// Signs in CreativeOne staff against dbo.platform_admins (BCrypt). Organization users (dbo.users)
/// can never sign in here. 5 failed attempts lock the admin account for 15 minutes.
/// </summary>
public class AuthService : IAuthService
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private readonly IPlatformAdminsRepository _admins;
    private readonly IJwtTokenService _tokens;
    private readonly IAdminContext _admin;
    private readonly ILogger<AuthService> _logger;

    public AuthService(IPlatformAdminsRepository admins, IJwtTokenService tokens, IAdminContext admin, ILogger<AuthService> logger)
    {
        _admins = admins;
        _tokens = tokens;
        _admin = admin;
        _logger = logger;
    }

    public async Task<AuthResponse?> LoginAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        var normalized = Validation.NormalizeEmail(email);
        if (normalized is null || string.IsNullOrEmpty(password)) return null;

        var admin = await _admins.GetByEmailAsync(normalized, cancellationToken);
        if (admin is null || admin.Status != "active") return null;
        if (admin.LockedUntil.HasValue && admin.LockedUntil.Value > Sql.UtcNow)
        {
            _logger.LogWarning("Login attempt for locked platform admin {AdminId}", admin.Id);
            return null;
        }

        bool valid;
        try
        {
            valid = BCrypt.Net.BCrypt.Verify(password, admin.PasswordHash);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Password hash verification failed for platform admin {AdminId}", admin.Id);
            valid = false;
        }

        if (!valid)
        {
            await _admins.RecordFailedLoginAsync(admin.Id, MaxFailedAttempts, LockoutDuration, cancellationToken);
            return null;
        }

        await _admins.RecordSuccessfulLoginAsync(admin.Id, cancellationToken);
        var (token, expiresAt) = _tokens.GenerateToken(admin.Id, admin.Email, admin.FullName, admin.Role);
        _logger.LogInformation("Platform admin {Email} signed in", admin.Email);
        return new AuthResponse(token, expiresAt, new AdminUserDto(admin.Id, admin.Email, admin.FullName, admin.Role));
    }

    public async Task<AdminUserDto?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (_admin.AdminId is not Guid id) return null;
        var admin = await _admins.GetByIdAsync(id, cancellationToken);
        return admin is null || admin.Status != "active" ? null : new AdminUserDto(admin.Id, admin.Email, admin.FullName, admin.Role);
    }
}
