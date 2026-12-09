using Dapper;

namespace NexaApi.Admin.Data;

public class CatalogRepository : ICatalogRepository
{
    private const string PlanColumns = @"
        p.id AS Id, p.[key] AS [Key], p.product_key AS ProductKey, p.name AS Name, p.interval AS Interval, p.currency AS Currency,
        p.price_cents AS PriceCents, p.trial_days AS TrialDays, p.is_active AS IsActive, p.created_at AS CreatedAt,
        (SELECT COUNT(*) FROM product_subscriptions s WHERE s.plan_id = p.id)
          + (SELECT COUNT(*) FROM subscriptions s WHERE s.plan_id = p.id) AS SubscriptionCount";

    private readonly IDbConnectionFactory _connectionFactory;

    public CatalogRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<FeatureRecord>> ListFeaturesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<FeatureRecord>(new CommandDefinition(
            "SELECT [key] AS [Key], description AS Description, created_at AS CreatedAt FROM features ORDER BY [key]",
            cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<FeatureRecord?> GetFeatureAsync(string key, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<FeatureRecord>(new CommandDefinition(
            "SELECT [key] AS [Key], description AS Description, created_at AS CreatedAt FROM features WHERE [key] = @Key",
            new { Key = key }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task CreateFeatureAsync(string key, string? description, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO features ([key], description, created_at) VALUES (@Key, @Description, @Now)",
            new { Key = key, Description = description, Now = Sql.UtcNow }, cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateFeatureAsync(string key, string? description, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE features SET description = @Description WHERE [key] = @Key",
            new { Key = key, Description = description }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<bool> DeleteFeatureAsync(string key, CancellationToken cancellationToken = default)
    {
        // plan_features and org_feature_overrides cascade on delete (FK ON DELETE CASCADE).
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM features WHERE [key] = @Key", new { Key = key }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<List<PlanRecord>> ListPlansAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<PlanRecord>(new CommandDefinition(
            $"SELECT {PlanColumns} FROM plans p ORDER BY p.product_key, p.is_active DESC, p.price_cents, p.name",
            cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<PlanRecord?> GetPlanAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<PlanRecord>(new CommandDefinition(
            $"SELECT {PlanColumns} FROM plans p WHERE p.id = @Id", new { Id = planId }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<PlanRecord?> GetPlanByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<PlanRecord>(new CommandDefinition(
            $"SELECT {PlanColumns} FROM plans p WHERE p.[key] = @Key", new { Key = key }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task<Guid> CreatePlanAsync(PlanRecord plan, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        const string sql = @"
            INSERT INTO plans (id, [key], product_key, name, interval, currency, price_cents, trial_days, is_active, created_at)
            VALUES (@Id, @Key, @ProductKey, @Name, @Interval, @Currency, @PriceCents, @TrialDays, @IsActive, @Now)";

        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(sql, new
        {
            Id = id, plan.Key, plan.ProductKey, plan.Name, plan.Interval, plan.Currency, plan.PriceCents, plan.TrialDays, plan.IsActive, Now = Sql.UtcNow
        }, cancellationToken: cancellationToken));
        return id;
    }

    public async Task<bool> UpdatePlanAsync(PlanRecord plan, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE plans
            SET name = @Name, interval = @Interval, currency = @Currency, price_cents = @PriceCents,
                trial_days = @TrialDays, is_active = @IsActive
            WHERE id = @Id";

        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(sql, new
        {
            plan.Id, plan.Name, plan.Interval, plan.Currency, plan.PriceCents, plan.TrialDays, plan.IsActive
        }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<bool> DeletePlanAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        // product_subscriptions / subscriptions.plan_id are NO ACTION: callers must check SubscriptionCount first.
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            @"DELETE FROM plans WHERE id = @Id
                AND NOT EXISTS (SELECT 1 FROM subscriptions WHERE plan_id = @Id)
                AND NOT EXISTS (SELECT 1 FROM product_subscriptions WHERE plan_id = @Id)",
            new { Id = planId }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<List<PlanFeatureRecord>> ListPlanFeaturesAsync(Guid? planId = null, CancellationToken cancellationToken = default)
    {
        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<PlanFeatureRecord>(new CommandDefinition(@"
            SELECT plan_id AS PlanId, feature_key AS FeatureKey, value_json AS ValueJson
            FROM plan_features WHERE (@PlanId IS NULL OR plan_id = @PlanId)",
            new { PlanId = planId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task ReplacePlanFeaturesAsync(Guid planId, IReadOnlyCollection<PlanFeatureRecord> features, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();

        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM plan_features WHERE plan_id = @PlanId", new { PlanId = planId }, transaction, cancellationToken: cancellationToken));

        if (features.Count > 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO plan_features (plan_id, feature_key, value_json) VALUES (@PlanId, @FeatureKey, @ValueJson)",
                features.Select(f => new { PlanId = planId, f.FeatureKey, f.ValueJson }), transaction, cancellationToken: cancellationToken));
        }

        transaction.Commit();
    }
}
