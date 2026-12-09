using NexaApi.Admin.DTOs.Auth;

namespace NexaApi.Admin.Services;

public interface IAuthService
{
    Task<AuthResponse?> LoginAsync(string email, string password, CancellationToken cancellationToken = default);
    Task<AdminUserDto?> GetCurrentAsync(CancellationToken cancellationToken = default);
}
