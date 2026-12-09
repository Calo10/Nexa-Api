using Dapper;

namespace NexaApi.Admin.Data;

public class DashboardRepository : IDashboardRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public DashboardRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<DashboardCounts> GetCountsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT
                (SELECT COUNT(*) FROM organizations WHERE deleted_at IS NULL) AS Organizations,
                (SELECT COUNT(*) FROM organizations WHERE deleted_at IS NULL AND status = 'active') AS ActiveOrganizations,
                (SELECT COUNT(*) FROM organizations WHERE deleted_at IS NULL AND status = 'suspended') AS SuspendedOrganizations,
                (SELECT COUNT(*) FROM users WHERE deleted_at IS NULL) AS Users,
                (SELECT COUNT(*) FROM users WHERE deleted_at IS NULL AND status = 'disabled') AS DisabledUsers,
                (SELECT COUNT(*) FROM users WHERE deleted_at IS NULL AND locked_until > @Now) AS LockedUsers,
                (SELECT COUNT(*) FROM org_memberships WHERE status = 'active') AS ActiveMemberships,
                (SELECT COUNT(*) FROM org_invites WHERE accepted_at IS NULL AND expires_at > @Now) AS PendingInvites,
                (SELECT COUNT(*) FROM sessions WHERE revoked_at IS NULL AND expires_at > @Now) AS ActiveSessions,
                (SELECT COUNT(*) FROM organizations WHERE deleted_at IS NULL AND created_at > @Since) AS NewOrganizations30d,
                (SELECT COUNT(*) FROM users WHERE deleted_at IS NULL AND created_at > @Since) AS NewUsers30d";

        var now = Sql.UtcNow;
        return await _connectionFactory.ReadAsync(connection => connection.QuerySingleAsync<DashboardCounts>(new CommandDefinition(sql,
            new { Now = now, Since = now.AddDays(-30) }, cancellationToken: cancellationToken)), cancellationToken);
    }
}
