namespace NexaApi.Admin.Data;

public interface IAuditRepository
{
    Task InsertAsync(Guid? orgId, Guid? actorUserId, string action, string? entityType, Guid? entityId,
        string metadataJson, string? ip, string? userAgent, CancellationToken cancellationToken = default);

    Task<List<AuditLogRow>> ListAsync(Guid? orgId, string? actionPrefix, int take, CancellationToken cancellationToken = default);
}
