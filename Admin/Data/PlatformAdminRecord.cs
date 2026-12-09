namespace NexaApi.Admin.Data;

/// <summary>Row of dbo.platform_admins: CreativeOne staff accounts, unrelated to dbo.users.</summary>
public class PlatformAdminRecord
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = "admin";
    public string Status { get; set; } = "active";
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
