namespace NexaApi.Admin.Data;

public interface IPlatformAdminsRepository
{
    Task<PlatformAdminRecord?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<PlatformAdminRecord?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> IsActiveAsync(Guid id, CancellationToken cancellationToken = default);
    Task RecordFailedLoginAsync(Guid id, int maxAttempts, TimeSpan lockout, CancellationToken cancellationToken = default);
    Task RecordSuccessfulLoginAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Guid> UpsertAsync(string email, string? fullName, string role, string passwordHash, CancellationToken cancellationToken = default);
}
