using Dapper;

namespace NexaApi.Admin.Data;

public class LicensesRepository : ILicensesRepository
{
    private const string SubscriptionColumns = @"
        id AS Id, org_id AS OrgId, product_key AS ProductKey, plan_id AS PlanId, status AS Status,
        stripe_customer_id AS StripeCustomerId, stripe_subscription_id AS StripeSubscriptionId,
        current_period_start AS CurrentPeriodStart, current_period_end AS CurrentPeriodEnd,
        cancel_at_period_end AS CancelAtPeriodEnd, canceled_at AS CanceledAt,
        created_at AS CreatedAt, updated_at AS UpdatedAt";

    private readonly IDbConnectionFactory _connectionFactory;

    public LicensesRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<ProductSubscriptionRecord>> ListProductSubscriptionsAsync(Guid? orgId = null, CancellationToken cancellationToken = default)
    {
        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<ProductSubscriptionRecord>(new CommandDefinition(
            $"SELECT {SubscriptionColumns} FROM product_subscriptions WHERE (@OrgId IS NULL OR org_id = @OrgId)",
            new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task<ProductSubscriptionRecord?> GetProductSubscriptionAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default)
    {
        return await _connectionFactory.ReadAsync(connection => connection.QueryFirstOrDefaultAsync<ProductSubscriptionRecord>(new CommandDefinition(
            $"SELECT {SubscriptionColumns} FROM product_subscriptions WHERE org_id = @OrgId AND product_key = @ProductKey",
            new { OrgId = orgId, ProductKey = productKey }, cancellationToken: cancellationToken)), cancellationToken);
    }

    public async Task UpsertProductSubscriptionAsync(ProductSubscriptionRecord s, CancellationToken cancellationToken = default)
    {
        // UNIQUE (org_id, product_key): one subscription per organization and product.
        const string sql = @"
            IF EXISTS (SELECT 1 FROM product_subscriptions WHERE org_id = @OrgId AND product_key = @ProductKey)
                UPDATE product_subscriptions
                SET plan_id = @PlanId, status = @Status,
                    current_period_start = @CurrentPeriodStart, current_period_end = @CurrentPeriodEnd,
                    cancel_at_period_end = @CancelAtPeriodEnd,
                    canceled_at = CASE WHEN @Status = 'canceled' THEN COALESCE(canceled_at, @Now) ELSE NULL END,
                    updated_at = @Now
                WHERE org_id = @OrgId AND product_key = @ProductKey;
            ELSE
                INSERT INTO product_subscriptions (id, org_id, product_key, plan_id, status, current_period_start, current_period_end,
                                                   cancel_at_period_end, canceled_at, created_at, updated_at)
                VALUES (NEWID(), @OrgId, @ProductKey, @PlanId, @Status, @CurrentPeriodStart, @CurrentPeriodEnd,
                        @CancelAtPeriodEnd, CASE WHEN @Status = 'canceled' THEN @Now ELSE NULL END, @Now, @Now);";

        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(sql, new
        {
            s.OrgId, s.ProductKey, s.PlanId, s.Status, s.CurrentPeriodStart, s.CurrentPeriodEnd, s.CancelAtPeriodEnd, Now = Sql.UtcNow
        }, cancellationToken: cancellationToken));
    }

    public async Task<bool> DeleteProductSubscriptionAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM product_subscriptions WHERE org_id = @OrgId AND product_key = @ProductKey",
            new { OrgId = orgId, ProductKey = productKey }, cancellationToken: cancellationToken)) > 0;
    }

    public async Task<List<OrgFeatureOverrideRecord>> ListOverridesAsync(Guid? orgId = null, CancellationToken cancellationToken = default)
    {
        var rows = await _connectionFactory.ReadAsync(connection => connection.QueryAsync<OrgFeatureOverrideRecord>(new CommandDefinition(@"
            SELECT org_id AS OrgId, feature_key AS FeatureKey, value_json AS ValueJson, created_at AS CreatedAt
            FROM org_feature_overrides WHERE (@OrgId IS NULL OR org_id = @OrgId)",
            new { OrgId = orgId }, cancellationToken: cancellationToken)), cancellationToken);
        return rows.ToList();
    }

    public async Task UpsertOverrideAsync(Guid orgId, string featureKey, string valueJson, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            IF EXISTS (SELECT 1 FROM org_feature_overrides WHERE org_id = @OrgId AND feature_key = @FeatureKey)
                UPDATE org_feature_overrides SET value_json = @ValueJson WHERE org_id = @OrgId AND feature_key = @FeatureKey;
            ELSE
                INSERT INTO org_feature_overrides (org_id, feature_key, value_json, created_at)
                VALUES (@OrgId, @FeatureKey, @ValueJson, @Now);";

        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(new CommandDefinition(sql,
            new { OrgId = orgId, FeatureKey = featureKey, ValueJson = valueJson, Now = Sql.UtcNow },
            cancellationToken: cancellationToken));
    }

    public async Task<bool> DeleteOverrideAsync(Guid orgId, string featureKey, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM org_feature_overrides WHERE org_id = @OrgId AND feature_key = @FeatureKey",
            new { OrgId = orgId, FeatureKey = featureKey }, cancellationToken: cancellationToken)) > 0;
    }
}
