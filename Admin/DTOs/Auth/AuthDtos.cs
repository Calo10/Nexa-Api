namespace NexaApi.Admin.DTOs.Auth;

public record LoginRequest(string Email, string Password);

/// <summary>A CreativeOne platform administrator (dbo.platform_admins).</summary>
public record AdminUserDto(Guid Id, string Email, string? FullName, string Role);

public record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, AdminUserDto User);
