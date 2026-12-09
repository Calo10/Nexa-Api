using Dapper;

namespace NexaApi.Admin.Data;

public class ProductMemberRow
{
    public Guid UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string UserStatus { get; set; } = string.Empty;
    public string ProductKey { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? OrgRole { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>dbo.product_members: which org users work in each product, with a product role (admin | member).</summary>
public interface IProductMembersRepository
{
    Task<List<ProductMemberRow>> ListAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid orgId, Guid userId, string productKey, CancellationToken cancellationToken = default);
    Task AddAsync(Guid orgId, Guid userId, string productKey, string role, CancellationToken cancellationToken = default);
    Task<bool> UpdateRoleAsync(Guid orgId, Guid userId, string productKey, string role, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(Guid orgId, Guid userId, string productKey, CancellationToken cancellationToken = default);
    Task<int> RemoveAllForProductAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default);
    Task<int> RemoveAllForUserAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default);
    /// <summary>Gives every active org member access to the product (owner/admin -> admin, member -> member).</summary>
    Task<int> AddAllOrgMembersAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default);
}

public class ProductMembersRepository : IProductMembersRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProductMembersRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<ProductMemberRow>> ListAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT pm.user_id AS UserId, u.email AS Email, u.full_name AS FullName, u.status AS UserStatus,
                   pm.product_key AS ProductKey, pm.role AS Role, m.role AS OrgRole, pm.created_at AS CreatedAt
            FROM product_members pm
            JOIN users u ON u.id = pm.user_id
            LEFT JOIN org_memberships m ON m.org_id = pm.org_id AND m.user_id = pm.user_id
            WHERE pm.org_id = @OrgId
            ORDER BY pm.product_key, CASE pm.role WHEN 'admin' THEN 0 ELSE 1 END, u.email";
        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<ProductMemberRow>(new CommandDefinition(sql, new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<bool> ExistsAsync(Guid orgId, Guid userId, string productKey, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM product_members WHERE org_id = @OrgId AND user_id = @UserId AND product_key = @ProductKey",
            new { OrgId = orgId, UserId = userId, ProductKey = productKey }, cancellationToken: cancellationToken)), cancellationToken) > 0;
    }

    public async Task AddAsync(Guid orgId, Guid userId, string productKey, string role, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO product_members (id, org_id, user_id, product_key, role, created_at, updated_at)
            VALUES (NEWID(), @OrgId, @UserId, @ProductKey, @Role, @Now, @Now)",
            new { OrgId = orgId, UserId = userId, ProductKey = productKey, Role = role, Now = Sql.UtcNow }, cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateRoleAsync(Guid orgId, Guid userId, string productKey, string role, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(@"
            UPDATE product_members SET role = @Role, updated_at = @Now
            WHERE org_id = @OrgId AND user_id = @UserId AND product_key = @ProductKey",
            new { OrgId = orgId, UserId = userId, ProductKey = productKey, Role = role, Now = Sql.UtcNow }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<bool> RemoveAsync(Guid orgId, Guid userId, string productKey, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM product_members WHERE org_id = @OrgId AND user_id = @UserId AND product_key = @ProductKey",
            new { OrgId = orgId, UserId = userId, ProductKey = productKey }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<int> RemoveAllForProductAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM product_members WHERE org_id = @OrgId AND product_key = @ProductKey",
            new { OrgId = orgId, ProductKey = productKey }, cancellationToken: cancellationToken));
    }

    public async Task<int> RemoveAllForUserAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM product_members WHERE org_id = @OrgId AND user_id = @UserId",
            new { OrgId = orgId, UserId = userId }, cancellationToken: cancellationToken));
    }

    public async Task<int> AddAllOrgMembersAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            INSERT INTO product_members (id, org_id, user_id, product_key, role, created_at, updated_at)
            SELECT NEWID(), m.org_id, m.user_id, @ProductKey,
                   CASE WHEN m.role IN ('owner', 'admin') THEN 'admin' ELSE 'member' END, @Now, @Now
            FROM org_memberships m
            WHERE m.org_id = @OrgId AND m.status = 'active'
              AND NOT EXISTS (SELECT 1 FROM product_members pm
                              WHERE pm.org_id = m.org_id AND pm.user_id = m.user_id AND pm.product_key = @ProductKey)";
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(sql,
            new { OrgId = orgId, ProductKey = productKey, Now = Sql.UtcNow }, cancellationToken: cancellationToken));
    }
}
