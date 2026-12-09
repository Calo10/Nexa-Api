using System.Data;
using Dapper;

namespace NexaApi.Admin.Data;

public class UsersRepository : IUsersRepository
{
    private const string UserColumns = @"
        u.id AS Id, u.email AS Email, u.full_name AS FullName, u.avatar_url AS AvatarUrl, u.status AS Status,
        u.email_verified_at AS EmailVerifiedAt, u.password_hash AS PasswordHash, u.password_set_at AS PasswordSetAt,
        ISNULL(u.failed_login_count, 0) AS FailedLoginCount, u.locked_until AS LockedUntil,
        u.created_at AS CreatedAt, u.updated_at AS UpdatedAt, u.deleted_at AS DeletedAt";

    private readonly IDbConnectionFactory _connectionFactory;

    public UsersRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<UserRecord?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var sql = $"SELECT TOP 1 {UserColumns} FROM users u WHERE u.email_normalized = LOWER(LTRIM(RTRIM(@Email))) AND u.deleted_at IS NULL";
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<UserRecord>(
            new CommandDefinition(sql, new { Email = email }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<UserRecord?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var sql = $"SELECT {UserColumns} FROM users u WHERE u.id = @UserId";
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<UserRecord>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<List<UserListRow>> ListAsync(string? search, string? status, int take, CancellationToken cancellationToken = default, Guid? orgId = null)
    {
        var sql = $@"
            SELECT TOP (@Take) {UserColumns},
                (SELECT COUNT(*) FROM org_memberships m WHERE m.user_id = u.id AND m.status <> 'removed') AS OrgCount,
                (SELECT MAX(s.created_at) FROM sessions s WHERE s.user_id = u.id) AS LastSessionAt,
                om.role AS OrgRole,
                (SELECT STRING_AGG(pm.product_key, ',') FROM product_members pm
                 WHERE pm.user_id = u.id AND pm.org_id = @OrgId) AS ProductKeys
            FROM users u
            OUTER APPLY (SELECT TOP 1 m.role FROM org_memberships m
                         WHERE m.user_id = u.id AND m.org_id = @OrgId AND m.status <> 'removed') om
            WHERE u.deleted_at IS NULL
              AND (@OrgId IS NULL OR om.role IS NOT NULL)
              AND (@Status IS NULL OR u.status = @Status)
              AND (@Search IS NULL OR u.email LIKE @Search OR u.full_name LIKE @Search)
            ORDER BY u.created_at DESC";

        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<UserListRow>(new CommandDefinition(sql, new
        {
            Take = take,
            OrgId = orgId,
            Status = string.IsNullOrWhiteSpace(status) ? null : status,
            Search = string.IsNullOrWhiteSpace(search) ? null : Sql.LikeContains(search)
        }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<List<MembershipRow>> GetMembershipsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT m.id AS MembershipId, m.org_id AS OrgId, o.name AS OrgName, o.status AS OrgStatus,
                   u.id AS UserId, u.email AS Email, u.full_name AS FullName, u.status AS UserStatus,
                   m.role AS Role, m.status AS Status, m.joined_at AS JoinedAt, m.created_at AS CreatedAt
            FROM org_memberships m
            JOIN organizations o ON o.id = m.org_id
            JOIN users u ON u.id = m.user_id
            WHERE m.user_id = @UserId AND o.deleted_at IS NULL
            ORDER BY o.name";

        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<MembershipRow>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<bool> UpdateAsync(Guid userId, string? fullName, string? status, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE users
            SET full_name = CASE WHEN @SetName = 1 THEN @FullName ELSE full_name END,
                status = COALESCE(@Status, status),
                updated_at = @Now
            WHERE id = @UserId AND deleted_at IS NULL";

        using var connection = _connectionFactory.CreateConnection();
        var affected = await connection.ExecuteAsync(new CommandDefinition(sql, new
        {
            UserId = userId,
            SetName = fullName is null ? 0 : 1,
            FullName = string.IsNullOrWhiteSpace(fullName) ? null : fullName.Trim(),
            Status = status,
            Now = Sql.UtcNow
        }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<bool> UnlockAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE users SET failed_login_count = 0, locked_until = NULL, updated_at = @Now
            WHERE id = @UserId AND deleted_at IS NULL";

        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(sql,
            new { UserId = userId, Now = Sql.UtcNow }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<bool> SetPasswordAsync(Guid userId, string passwordHash, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE users
            SET password_hash = @Hash, password_set_at = @Now, failed_login_count = 0, locked_until = NULL, updated_at = @Now
            WHERE id = @UserId AND deleted_at IS NULL";
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(sql,
            new { UserId = userId, Hash = passwordHash, Now = Sql.UtcNow }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<int> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = "UPDATE sessions SET revoked_at = @Now WHERE user_id = @UserId AND revoked_at IS NULL";
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(sql,
            new { UserId = userId, Now = Sql.UtcNow }, cancellationToken: cancellationToken));
    }

    public async Task<Guid> CreateAsync(string email, string? fullName, IDbTransaction transaction, string? passwordHash = null, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        var now = Sql.UtcNow;
        const string sql = @"
            INSERT INTO users (id, email, full_name, status, password_hash, password_set_at, created_at, updated_at)
            VALUES (@Id, @Email, @FullName, 'active', @PasswordHash, CASE WHEN @PasswordHash IS NULL THEN NULL ELSE @Now END, @Now, @Now)";

        await transaction.Connection!.ExecuteAsync(new CommandDefinition(sql, new
        {
            Id = id,
            Email = email.Trim(),
            FullName = string.IsNullOrWhiteSpace(fullName) ? null : fullName.Trim(),
            PasswordHash = passwordHash,
            Now = now
        }, transaction, cancellationToken: cancellationToken));
        return id;
    }
}
