using NexaApi.Admin.DTOs.Audit;

namespace NexaApi.Admin.Services;

public interface IAuditService
{
    /// <summary>Writes an "admin.*" entry to audit_log. Never throws: auditing must not block the change.</summary>
    Task LogAsync(string action, Guid? orgId, string? entityType, Guid? entityId, object? metadata, CancellationToken cancellationToken = default);

    Task<List<AuditEntryDto>> ListAsync(Guid? orgId, string? actionPrefix, int take, CancellationToken cancellationToken = default);
}
