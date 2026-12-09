using Dapper;

namespace NexaApi.Admin.Data;

public class AuditRepository : IAuditRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public AuditRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task InsertAsync(Guid? orgId, Guid? actorUserId, string action, string? entityType, Guid? entityId,
        string metadataJson, string? ip, string? userAgent, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            INSERT INTO audit_log (id, org_id, actor_user_id, action, entity_type, entity_id, metadata, ip, user_agent, created_at)
            VALUES (NEWID(), @OrgId, @ActorUserId, @Action, @EntityType, @EntityId, @Metadata, @Ip, @UserAgent, @Now)";

        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(sql, new
        {
            OrgId = orgId,
            ActorUserId = actorUserId,
            Action = action.Length > 120 ? action[..120] : action,
            EntityType = entityType,
            EntityId = entityId,
            Metadata = metadataJson,
            Ip = ip is { Length: > 45 } ? ip[..45] : ip,
            UserAgent = userAgent is { Length: > 500 } ? userAgent[..500] : userAgent,
            Now = Sql.UtcNow
        }, cancellationToken: cancellationToken));
    }

    public async Task<List<AuditLogRow>> ListAsync(Guid? orgId, string? actionPrefix, int take, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT TOP (@Take) a.id AS Id, a.org_id AS OrgId, o.name AS OrgName, a.actor_user_id AS ActorUserId,
                   COALESCE(JSON_VALUE(a.metadata, '$.adminEmail'), u.email) AS ActorEmail, a.action AS Action, a.entity_type AS EntityType, a.entity_id AS EntityId,
                   a.metadata AS Metadata, a.ip AS Ip, a.created_at AS CreatedAt
            FROM audit_log a
            LEFT JOIN organizations o ON o.id = a.org_id
            LEFT JOIN users u ON u.id = a.actor_user_id
            WHERE (@OrgId IS NULL OR a.org_id = @OrgId)
              AND (@ActionPrefix IS NULL OR a.action LIKE @ActionPrefix)
            ORDER BY a.created_at DESC";

        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<AuditLogRow>(new CommandDefinition(sql, new
        {
            Take = take,
            OrgId = orgId,
            ActionPrefix = string.IsNullOrWhiteSpace(actionPrefix) ? null : actionPrefix.Trim().Replace("%", "[%]") + "%"
        }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }
}
