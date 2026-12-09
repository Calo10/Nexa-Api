namespace NexaApi.Admin.Services;

/// <summary>The signed-in platform admin (dbo.platform_admins) for the current request.</summary>
public interface IAdminContext
{
    Guid? AdminId { get; }
    string? Email { get; }
    string? Ip { get; }
    string? UserAgent { get; }
}
