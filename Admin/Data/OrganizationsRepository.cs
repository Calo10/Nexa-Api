using System.Data;
using Dapper;

namespace NexaApi.Admin.Data;

public class OrganizationsRepository : IOrganizationsRepository
{
    private const string OrgColumns = @"
        o.id AS Id, o.name AS Name, o.slug AS Slug, o.status AS Status,
        s.timezone AS Timezone, s.logo_url AS LogoUrl,
        o.created_at AS CreatedAt, o.updated_at AS UpdatedAt, o.deleted_at AS DeletedAt";

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly IUsersRepository _usersRepository;

    public OrganizationsRepository(IDbConnectionFactory connectionFactory, IUsersRepository usersRepository)
    {
        _connectionFactory = connectionFactory;
        _usersRepository = usersRepository;
    }

    public async Task<List<OrganizationListRow>> ListAsync(string? search, string? status, CancellationToken cancellationToken = default)
    {
        var sql = $@"
            SELECT {OrgColumns},
                (SELECT COUNT(*) FROM org_memberships m WHERE m.org_id = o.id AND m.status = 'active') AS MemberCount,
                (SELECT TOP 1 u.email FROM org_memberships m JOIN users u ON u.id = m.user_id
                   WHERE m.org_id = o.id AND m.role = 'owner' AND m.status = 'active' ORDER BY m.created_at) AS OwnerEmail
            FROM organizations o
            LEFT JOIN org_settings s ON s.org_id = o.id
            WHERE o.deleted_at IS NULL
              AND (@Status IS NULL OR o.status = @Status)
              AND (@Search IS NULL OR o.name LIKE @Search OR o.slug LIKE @Search)
            ORDER BY o.created_at DESC";

        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<OrganizationListRow>(new CommandDefinition(sql, new
        {
            Status = string.IsNullOrWhiteSpace(status) ? null : status,
            Search = string.IsNullOrWhiteSpace(search) ? null : Sql.LikeContains(search)
        }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<OrganizationRecord?> GetByIdAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        var sql = $@"SELECT {OrgColumns} FROM organizations o LEFT JOIN org_settings s ON s.org_id = o.id
                     WHERE o.id = @OrgId AND o.deleted_at IS NULL";
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<OrganizationRecord>(
            new CommandDefinition(sql, new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<List<MembershipRow>> GetMembersAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT m.id AS MembershipId, m.org_id AS OrgId, o.name AS OrgName, o.status AS OrgStatus,
                   u.id AS UserId, u.email AS Email, u.full_name AS FullName, u.status AS UserStatus,
                   m.role AS Role, m.status AS Status, m.joined_at AS JoinedAt, m.created_at AS CreatedAt
            FROM org_memberships m
            JOIN organizations o ON o.id = m.org_id
            JOIN users u ON u.id = m.user_id
            WHERE m.org_id = @OrgId
            ORDER BY CASE m.role WHEN 'owner' THEN 0 WHEN 'admin' THEN 1 ELSE 2 END, u.email";

        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<MembershipRow>(
            new CommandDefinition(sql, new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<List<InviteRow>> GetPendingInvitesAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT id AS Id, email AS Email, role AS Role, expires_at AS ExpiresAt, accepted_at AS AcceptedAt, created_at AS CreatedAt
            FROM org_invites
            WHERE org_id = @OrgId AND accepted_at IS NULL
            ORDER BY created_at DESC";

        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<InviteRow>(
            new CommandDefinition(sql, new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM organizations WHERE slug = @Slug", new { Slug = slug },
            cancellationToken: cancellationToken)), cancellationToken) > 0;
    }

    public async Task<Guid> CreateAsync(string name, string slug, string timezone, string ownerEmail, string? ownerFullName, CancellationToken cancellationToken = default)
    {
        var orgId = Guid.NewGuid();
        var now = Sql.UtcNow;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();

        var ownerId = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            "SELECT TOP 1 id FROM users WHERE email_normalized = LOWER(LTRIM(RTRIM(@Email))) AND deleted_at IS NULL",
            new { Email = ownerEmail }, transaction, cancellationToken: cancellationToken))
            ?? await _usersRepository.CreateAsync(ownerEmail, ownerFullName, transaction, null, cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO organizations (id, name, slug, status, created_at, updated_at)
            VALUES (@Id, @Name, @Slug, 'active', @Now, @Now);
            INSERT INTO org_settings (org_id, timezone) VALUES (@Id, @Timezone);
            INSERT INTO org_memberships (id, org_id, user_id, role, status, joined_at, created_at)
            VALUES (NEWID(), @Id, @OwnerId, 'owner', 'active', @Now, @Now);",
            new { Id = orgId, Name = name, Slug = slug, Timezone = timezone, OwnerId = ownerId, Now = now },
            transaction, cancellationToken: cancellationToken));

        transaction.Commit();
        return orgId;
    }

    // Users of this org that have no non-removed membership in any other org.
    private const string OrphanUsersSql = @"
        SELECT u.id
        FROM users u
        WHERE EXISTS (SELECT 1 FROM org_memberships m WHERE m.user_id = u.id AND m.org_id = @OrgId)
          AND NOT EXISTS (SELECT 1 FROM org_memberships o WHERE o.user_id = u.id AND o.org_id <> @OrgId AND o.status <> 'removed')";

    private static async Task<OrganizationDeletionImpact> LoadImpactAsync(IDbConnection connection, IDbTransaction? transaction, Guid orgId, CancellationToken cancellationToken)
    {
        var sql = $@"
            SELECT
                (SELECT COUNT(*) FROM org_memberships WHERE org_id = @OrgId) AS Memberships,
                (SELECT COUNT(*) FROM org_invites WHERE org_id = @OrgId AND accepted_at IS NULL) AS PendingInvites,
                (SELECT COUNT(*) FROM org_feature_overrides WHERE org_id = @OrgId) AS FeatureOverrides,
                (SELECT COUNT(*) FROM product_subscriptions WHERE org_id = @OrgId) AS Subscriptions,
                (SELECT COUNT(*) FROM audit_log WHERE org_id = @OrgId) AS AuditEntries,
                (SELECT TOP 1 x.stripe_subscription_id FROM (
                    SELECT stripe_subscription_id, status FROM product_subscriptions WHERE org_id = @OrgId
                    UNION ALL
                    SELECT stripe_subscription_id, status FROM subscriptions WHERE org_id = @OrgId) x
                   WHERE x.stripe_subscription_id IS NOT NULL AND x.status IN ('active','trialing','past_due')) AS ActiveStripeSubscriptionId;
            SELECT u.email FROM users u WHERE u.id IN ({OrphanUsersSql}) ORDER BY u.email;
            SELECT u.email FROM users u
            WHERE EXISTS (SELECT 1 FROM org_memberships m WHERE m.user_id = u.id AND m.org_id = @OrgId)
              AND u.id NOT IN ({OrphanUsersSql}) ORDER BY u.email;";
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new { OrgId = orgId }, transaction, cancellationToken: cancellationToken));
        var impact = await grid.ReadSingleAsync<OrganizationDeletionImpact>();
        impact.UsersDeleted = (await grid.ReadAsync<string>()).ToList();
        impact.UsersKept = (await grid.ReadAsync<string>()).ToList();
        return impact;
    }

    public async Task<OrganizationDeletionImpact> GetDeletionImpactAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await LoadImpactAsync(connection, null, orgId, cancellationToken);
    }

    public async Task<OrganizationDeletionImpact> DeleteAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

        var impact = await LoadImpactAsync(connection, transaction, orgId, cancellationToken);
        var orphanIds = (await connection.QueryAsync<Guid>(new CommandDefinition(OrphanUsersSql,
            new { OrgId = orgId }, transaction, cancellationToken: cancellationToken))).ToList();

        // FK cascades remove memberships, invites, overrides, settings, subscription and the org's audit rows;
        // sessions bound to the org get org_id = NULL.
        await connection.ExecuteAsync(new CommandDefinition("DELETE FROM organizations WHERE id = @OrgId",
            new { OrgId = orgId }, transaction, cancellationToken: cancellationToken));

        if (orphanIds.Count > 0)
        {
            const string deleteUsers = @"
                IF OBJECT_ID(N'dbo.password_reset_tokens', N'U') IS NOT NULL
                    EXEC sp_executesql N'DELETE FROM password_reset_tokens WHERE user_id IN (SELECT value FROM OPENJSON(@Ids) WITH (value UNIQUEIDENTIFIER ''$''))', N'@Ids NVARCHAR(MAX)', @Ids;
                DELETE FROM users WHERE id IN (SELECT value FROM OPENJSON(@Ids) WITH (value UNIQUEIDENTIFIER '$'));";
            // sessions and magic_links cascade from users.
            await connection.ExecuteAsync(new CommandDefinition(deleteUsers,
                new { Ids = System.Text.Json.JsonSerializer.Serialize(orphanIds) }, transaction, cancellationToken: cancellationToken));
        }

        transaction.Commit();
        return impact;
    }

    public async Task<AddMemberResult> AddMemberAsync(Guid orgId, string email, string? fullName, string role, string? passwordHash, CancellationToken cancellationToken = default)
    {
        var now = Sql.UtcNow;
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();

        var userId = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            "SELECT TOP 1 id FROM users WHERE email_normalized = LOWER(LTRIM(RTRIM(@Email))) AND deleted_at IS NULL",
            new { Email = email }, transaction, cancellationToken: cancellationToken));
        var userCreated = userId is null;
        userId ??= await _usersRepository.CreateAsync(email, fullName, transaction, passwordHash, cancellationToken);

        var existing = await connection.QueryFirstOrDefaultAsync<(Guid Id, string Status)?>(new CommandDefinition(
            "SELECT id AS Id, status AS Status FROM org_memberships WHERE org_id = @OrgId AND user_id = @UserId",
            new { OrgId = orgId, UserId = userId }, transaction, cancellationToken: cancellationToken));

        if (existing is { Status: "active" } active)
        {
            transaction.Rollback();
            return new AddMemberResult(active.Id, userId.Value, false, false, true);
        }

        Guid membershipId;
        if (existing is { } previous)
        {
            membershipId = previous.Id;
            await connection.ExecuteAsync(new CommandDefinition(@"
                UPDATE org_memberships SET role = @Role, status = 'active', joined_at = COALESCE(joined_at, @Now)
                WHERE id = @Id", new { Id = membershipId, Role = role, Now = now }, transaction, cancellationToken: cancellationToken));
        }
        else
        {
            membershipId = Guid.NewGuid();
            await connection.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO org_memberships (id, org_id, user_id, role, status, joined_at, created_at)
                VALUES (@Id, @OrgId, @UserId, @Role, 'active', @Now, @Now)",
                new { Id = membershipId, OrgId = orgId, UserId = userId, Role = role, Now = now }, transaction, cancellationToken: cancellationToken));
        }

        transaction.Commit();
        return new AddMemberResult(membershipId, userId.Value, userCreated, existing is not null, false);
    }

    public async Task<bool> UpdateAsync(Guid orgId, string? name, string? status, string? timezone, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE organizations
            SET name = COALESCE(@Name, name), status = COALESCE(@Status, status), updated_at = @Now
            WHERE id = @OrgId AND deleted_at IS NULL;

            IF @@ROWCOUNT > 0 AND @Timezone IS NOT NULL
            BEGIN
                IF EXISTS (SELECT 1 FROM org_settings WHERE org_id = @OrgId)
                    UPDATE org_settings SET timezone = @Timezone, updated_at = @Now WHERE org_id = @OrgId;
                ELSE
                    INSERT INTO org_settings (org_id, timezone) VALUES (@OrgId, @Timezone);
            END

            SELECT COUNT(1) FROM organizations WHERE id = @OrgId AND deleted_at IS NULL;";

        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, new
        {
            OrgId = orgId,
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            Status = status,
            Timezone = string.IsNullOrWhiteSpace(timezone) ? null : timezone.Trim(),
            Now = Sql.UtcNow
        }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<MembershipRow?> GetMembershipAsync(Guid orgId, Guid membershipId, CancellationToken cancellationToken = default)
    {
        var members = await GetMembersAsync(orgId, cancellationToken);
        return members.FirstOrDefault(m => m.MembershipId == membershipId);
    }

    public async Task<int> CountActiveOwnersAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM org_memberships WHERE org_id = @OrgId AND role = 'owner' AND status = 'active'",
            new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<bool> UpdateMembershipAsync(Guid membershipId, string? role, string? status, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE org_memberships
            SET role = COALESCE(@Role, role),
                status = COALESCE(@Status, status),
                joined_at = CASE WHEN @Status = 'active' AND joined_at IS NULL THEN @Now ELSE joined_at END
            WHERE id = @MembershipId";

        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(sql,
            new { MembershipId = membershipId, Role = role, Status = status, Now = Sql.UtcNow },
            cancellationToken: cancellationToken)) > 0;
    }
}
