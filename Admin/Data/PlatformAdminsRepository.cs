using Dapper;

namespace NexaApi.Admin.Data;

public class PlatformAdminsRepository : IPlatformAdminsRepository
{
    private const string Columns = @"
        id AS Id, email AS Email, full_name AS FullName, password_hash AS PasswordHash, role AS Role, status AS Status,
        failed_login_count AS FailedLoginCount, locked_until AS LockedUntil, last_login_at AS LastLoginAt, created_at AS CreatedAt";

    private readonly IDbConnectionFactory _connectionFactory;

    public PlatformAdminsRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<PlatformAdminRecord?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<PlatformAdminRecord>(new CommandDefinition(
            $"SELECT {Columns} FROM platform_admins WHERE email_normalized = LOWER(LTRIM(RTRIM(@Email)))",
            new { Email = email }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<PlatformAdminRecord?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<PlatformAdminRecord>(new CommandDefinition(
            $"SELECT {Columns} FROM platform_admins WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<bool> IsActiveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM platform_admins WHERE id = @Id AND status = 'active'",
            new { Id = id }, cancellationToken: cancellationToken)), cancellationToken) > 0;
    }

    public async Task RecordFailedLoginAsync(Guid id, int maxAttempts, TimeSpan lockout, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE platform_admins
            SET failed_login_count = failed_login_count + 1,
                locked_until = CASE WHEN failed_login_count + 1 >= @Max THEN @LockedUntil ELSE locked_until END,
                updated_at = @Now
            WHERE id = @Id";
        var now = Sql.UtcNow;
        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(sql,
            new { Id = id, Max = maxAttempts, LockedUntil = now.Add(lockout), Now = now }, cancellationToken: cancellationToken));
    }

    public async Task RecordSuccessfulLoginAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(@"
            UPDATE platform_admins SET failed_login_count = 0, locked_until = NULL, last_login_at = @Now, updated_at = @Now
            WHERE id = @Id", new { Id = id, Now = Sql.UtcNow }, cancellationToken: cancellationToken));
    }

    public async Task<Guid> UpsertAsync(string email, string? fullName, string role, string passwordHash, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            DECLARE @Id UNIQUEIDENTIFIER = (SELECT id FROM platform_admins WHERE email_normalized = LOWER(LTRIM(RTRIM(@Email))));
            IF @Id IS NULL
            BEGIN
                SET @Id = NEWID();
                INSERT INTO platform_admins (id, email, full_name, password_hash, role, status, password_set_at, created_at, updated_at)
                VALUES (@Id, LTRIM(RTRIM(@Email)), @FullName, @Hash, @Role, 'active', @Now, @Now, @Now);
            END
            ELSE
                UPDATE platform_admins
                SET full_name = COALESCE(@FullName, full_name), password_hash = @Hash, role = @Role, status = 'active',
                    failed_login_count = 0, locked_until = NULL, password_set_at = @Now, updated_at = @Now
                WHERE id = @Id;
            SELECT @Id;";
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteScalarAsync<Guid>(new CommandDefinition(sql,
            new { Email = email, FullName = fullName, Hash = passwordHash, Role = role, Now = Sql.UtcNow },
            cancellationToken: cancellationToken));
    }
}
