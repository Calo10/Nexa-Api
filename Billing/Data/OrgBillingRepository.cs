using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Data;
using System.Data;
using System.Text.Json;

namespace NexaApi.Billing.Data;

/// <summary>Per-organization billing state: subscriptions, Stripe customer, overrides, add-ons, invoices, checkouts, audit.</summary>
public class OrgBillingRepository
{
    private readonly IDbConnectionFactory _db;

    public OrgBillingRepository(IDbConnectionFactory db) => _db = db;

    /// <summary>Small targeted statements (status markers) that do not deserve a dedicated method.</summary>
    public async Task<int> ExecuteAsync(string sql, object args, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }

    public const string SubscriptionSelect = @"
        SELECT ps.id AS Id, ps.org_id AS OrgId, ps.product_key AS ProductKey, ps.plan_id AS PlanId,
               p.[key] AS PlanKey, p.name AS PlanName, p.tier_rank AS PlanTierRank, p.is_custom AS PlanIsCustom,
               ps.plan_price_id AS PlanPriceId, COALESCE(pp.billing_interval, ps.billing_interval) AS BillingInterval,
               pp.currency AS Currency, pp.unit_amount_minor AS UnitAmountMinor,
               ps.status AS Status, ps.billing_mode AS BillingMode, ps.is_custom AS IsCustom,
               ps.stripe_customer_id AS StripeCustomerId, ps.stripe_subscription_id AS StripeSubscriptionId,
               ps.stripe_subscription_item_id AS StripeSubscriptionItemId, ps.stripe_schedule_id AS StripeScheduleId,
               ps.current_period_start AS CurrentPeriodStart, ps.current_period_end AS CurrentPeriodEnd,
               ps.cancel_at_period_end AS CancelAtPeriodEnd, ps.canceled_at AS CanceledAt, ps.ended_at AS EndedAt, ps.trial_end AS TrialEnd,
               ps.usage_anchor_at AS UsageAnchorAt, ps.past_due_since AS PastDueSince, ps.suspended_at AS SuspendedAt,
               ps.suspended_reason AS SuspendedReason, ps.pending_plan_price_id AS PendingPlanPriceId, ps.pending_change_at AS PendingChangeAt,
               ps.contract_starts_at AS ContractStartsAt, ps.contract_ends_at AS ContractEndsAt,
               ps.last_stripe_event_at AS LastStripeEventAt, ps.created_at AS CreatedAt, ps.updated_at AS UpdatedAt
        FROM product_subscriptions ps
        JOIN plans p ON p.id = ps.plan_id
        LEFT JOIN plan_prices pp ON pp.id = ps.plan_price_id";

    // ------------------------------------------------------------------ organizations
    public async Task<OrganizationRow?> GetOrganizationAsync(Guid orgId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<OrganizationRow>(new CommandDefinition(
            "SELECT id AS Id, name AS Name, status AS Status, deleted_at AS DeletedAt FROM organizations WHERE id = @Id",
            new { Id = orgId }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ subscriptions
    public async Task<SubscriptionRow?> GetSubscriptionAsync(Guid orgId, string productKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<SubscriptionRow>(new CommandDefinition(
            SubscriptionSelect + " WHERE ps.org_id = @OrgId AND ps.product_key = @Product", new { OrgId = orgId, Product = productKey }, cancellationToken: ct));
    }

    public async Task<SubscriptionRow?> GetSubscriptionByIdAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<SubscriptionRow>(new CommandDefinition(SubscriptionSelect + " WHERE ps.id = @Id", new { Id = id }, cancellationToken: ct));
    }

    public async Task<SubscriptionRow?> GetSubscriptionByStripeIdAsync(string stripeSubscriptionId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<SubscriptionRow>(new CommandDefinition(
            SubscriptionSelect + " WHERE ps.stripe_subscription_id = @S", new { S = stripeSubscriptionId }, cancellationToken: ct));
    }

    public async Task<List<SubscriptionRow>> ListSubscriptionsAsync(Guid orgId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<SubscriptionRow>(new CommandDefinition(
            SubscriptionSelect + " WHERE ps.org_id = @OrgId ORDER BY ps.product_key", new { OrgId = orgId }, cancellationToken: ct))).ToList();
    }

    /// <summary>
    /// Writes the full subscription state for (org, product). One row per org and product: a new Stripe subscription
    /// for the same product replaces the previous (ended) one.
    /// </summary>
    public async Task<Guid> UpsertSubscriptionAsync(SubscriptionWrite w, CancellationToken ct)
    {
        const string sql = @"
            MERGE product_subscriptions WITH (HOLDLOCK) AS t
            USING (SELECT @OrgId AS org_id, @ProductKey AS product_key) AS s
               ON t.org_id = s.org_id AND t.product_key = s.product_key
            WHEN MATCHED THEN UPDATE SET
                plan_id = @PlanId, plan_price_id = @PlanPriceId, billing_interval = @BillingInterval, status = @Status,
                billing_mode = @BillingMode, is_custom = @IsCustom,
                stripe_customer_id = @StripeCustomerId, stripe_subscription_id = @StripeSubscriptionId,
                stripe_subscription_item_id = @StripeSubscriptionItemId, stripe_schedule_id = @StripeScheduleId,
                current_period_start = @CurrentPeriodStart, current_period_end = @CurrentPeriodEnd,
                cancel_at_period_end = @CancelAtPeriodEnd, canceled_at = @CanceledAt, ended_at = @EndedAt, trial_end = @TrialEnd,
                usage_anchor_at = COALESCE(t.usage_anchor_at, @UsageAnchorAt),
                past_due_since = @PastDueSince,
                pending_plan_price_id = @PendingPlanPriceId, pending_change_at = @PendingChangeAt,
                contract_starts_at = @ContractStartsAt, contract_ends_at = @ContractEndsAt,
                last_stripe_event_at = CASE WHEN @LastStripeEventAt IS NULL THEN t.last_stripe_event_at
                                            WHEN t.last_stripe_event_at IS NULL OR t.last_stripe_event_at < @LastStripeEventAt THEN @LastStripeEventAt
                                            ELSE t.last_stripe_event_at END,
                updated_at = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN INSERT
                (id, org_id, product_key, plan_id, plan_price_id, billing_interval, status, billing_mode, is_custom,
                 stripe_customer_id, stripe_subscription_id, stripe_subscription_item_id, stripe_schedule_id,
                 current_period_start, current_period_end, cancel_at_period_end, canceled_at, ended_at, trial_end, usage_anchor_at,
                 past_due_since, pending_plan_price_id, pending_change_at, contract_starts_at, contract_ends_at, last_stripe_event_at,
                 created_at, updated_at)
            VALUES
                (NEWID(), @OrgId, @ProductKey, @PlanId, @PlanPriceId, @BillingInterval, @Status, @BillingMode, @IsCustom,
                 @StripeCustomerId, @StripeSubscriptionId, @StripeSubscriptionItemId, @StripeScheduleId,
                 @CurrentPeriodStart, @CurrentPeriodEnd, @CancelAtPeriodEnd, @CanceledAt, @EndedAt, @TrialEnd, @UsageAnchorAt,
                 @PastDueSince, @PendingPlanPriceId, @PendingChangeAt, @ContractStartsAt, @ContractEndsAt, @LastStripeEventAt,
                 SYSUTCDATETIME(), SYSUTCDATETIME())
            OUTPUT inserted.id;";
        using var c = _db.CreateConnection();
        var id = await c.ExecuteScalarAsync<Guid>(new CommandDefinition(sql, w, cancellationToken: ct));
        // Stripe delivers events asynchronously and out of order: an invoice (typically the first one of a Checkout) can be stored before this
        // subscription is known, so it has no product. Attribute it now; invoices already attributed are never touched.
        await BackfillInvoiceProductAsync(w.OrgId, w.StripeSubscriptionId, w.ProductKey, ct);
        return id;
    }

    /// <summary>
    /// Attributes to <paramref name="productKey"/> the invoices (and their stored billing events) of a Stripe subscription that were recorded
    /// before the subscription existed locally. Idempotent; only rows with no product are updated; returns the number of invoices updated.
    /// </summary>
    public async Task<int> BackfillInvoiceProductAsync(Guid orgId, string? stripeSubscriptionId, string productKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(stripeSubscriptionId) || string.IsNullOrWhiteSpace(productKey)) return 0;
        using var c = _db.CreateConnection();
        return await c.ExecuteScalarAsync<int>(new CommandDefinition(@"
            DECLARE @Fixed TABLE (stripe_invoice_id NVARCHAR(100));
            UPDATE billing_invoices SET product_key = @ProductKey, updated_at = SYSUTCDATETIME()
            OUTPUT inserted.stripe_invoice_id INTO @Fixed
            WHERE org_id = @OrgId AND stripe_subscription_id = @SubscriptionId AND product_key IS NULL;
            UPDATE e SET product_key = @ProductKey
            FROM billing_events e
            WHERE e.org_id = @OrgId AND e.product_key IS NULL AND e.type IN ('invoice.paid', 'invoice.payment_failed')
              AND JSON_VALUE(e.data_json, '$.invoiceId') IN (SELECT stripe_invoice_id FROM @Fixed);
            SELECT COUNT(*) FROM @Fixed;",
            new { OrgId = orgId, SubscriptionId = stripeSubscriptionId, ProductKey = productKey }, cancellationToken: ct));
    }

    /// <summary>Manual subscriptions with a pending change or an ended contract.</summary>
    public async Task<List<SubscriptionRow>> ListManualSubscriptionsDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<SubscriptionRow>(new CommandDefinition(SubscriptionSelect + @"
            WHERE ps.billing_mode = 'manual' AND ps.status IN ('active', 'trialing', 'past_due')
              AND ((ps.pending_plan_price_id IS NOT NULL AND ps.pending_change_at <= @Now) OR (ps.contract_ends_at IS NOT NULL AND ps.contract_ends_at <= @Now))",
            new { Now = now }, cancellationToken: ct))).ToList();
    }

    public async Task SetSuspensionAsync(Guid subscriptionId, bool suspended, string? reason, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE product_subscriptions SET suspended_at = CASE WHEN @Suspended = 1 THEN COALESCE(suspended_at, SYSUTCDATETIME()) ELSE NULL END,
                suspended_reason = CASE WHEN @Suspended = 1 THEN @Reason ELSE NULL END, updated_at = SYSUTCDATETIME()
            WHERE id = @Id", new { Id = subscriptionId, Suspended = suspended, Reason = reason }, cancellationToken: ct));
    }

    public async Task ClearUsageAnchorAsync(Guid subscriptionId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE product_subscriptions SET usage_anchor_at = NULL WHERE id = @Id", new { Id = subscriptionId }, cancellationToken: ct));
    }

    public async Task SetPendingChangeAsync(Guid subscriptionId, Guid? pendingPriceId, DateTimeOffset? changeAt, string? scheduleId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE product_subscriptions SET pending_plan_price_id = @Price, pending_change_at = @At,
                stripe_schedule_id = COALESCE(@Schedule, stripe_schedule_id), updated_at = SYSUTCDATETIME()
            WHERE id = @Id", new { Id = subscriptionId, Price = pendingPriceId, At = changeAt, Schedule = scheduleId }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ billing customer
    public async Task<BillingCustomerRow?> GetCustomerAsync(Guid orgId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<BillingCustomerRow>(new CommandDefinition(CustomerSelect + " WHERE org_id = @OrgId",
            new { OrgId = orgId }, cancellationToken: ct));
    }

    public async Task<BillingCustomerRow?> GetCustomerByStripeIdAsync(string stripeCustomerId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<BillingCustomerRow>(new CommandDefinition(CustomerSelect + " WHERE stripe_customer_id = @S",
            new { S = stripeCustomerId }, cancellationToken: ct));
    }

    /// <summary>
    /// Get-or-create under an application lock per organization, so concurrent requests never create two Stripe customers.
    /// <paramref name="create"/> runs inside the lock only when no customer exists.
    /// </summary>
    public async Task<BillingCustomerRow> GetOrCreateCustomerAsync(Guid orgId, Func<Task<(string StripeId, bool Livemode, string? Email, string? Name)>> create, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        await AcquireAppLockAsync(c, tx, $"billing-customer:{orgId}", ct);
        var existing = await c.QueryFirstOrDefaultAsync<BillingCustomerRow>(new CommandDefinition(CustomerSelect + " WHERE org_id = @OrgId",
            new { OrgId = orgId }, tx, cancellationToken: ct));
        if (existing is not null)
        {
            tx.Commit();
            return existing;
        }
        var created = await create();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO billing_customers (id, org_id, stripe_customer_id, livemode, email, name, created_at, updated_at)
            VALUES (NEWID(), @OrgId, @S, @Live, @Email, @Name, SYSUTCDATETIME(), SYSUTCDATETIME())",
            new { OrgId = orgId, S = created.StripeId, Live = created.Livemode, created.Email, created.Name }, tx, cancellationToken: ct));
        var row = await c.QueryFirstAsync<BillingCustomerRow>(new CommandDefinition(CustomerSelect + " WHERE org_id = @OrgId",
            new { OrgId = orgId }, tx, cancellationToken: ct));
        tx.Commit();
        return row;
    }

    public async Task UpdateCustomerSnapshotAsync(string stripeCustomerId, string? email, string? name, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE billing_customers SET email = @Email, name = @Name, updated_at = SYSUTCDATETIME() WHERE stripe_customer_id = @S",
            new { S = stripeCustomerId, Email = email, Name = name }, cancellationToken: ct));
    }

    private const string CustomerSelect = @"SELECT id AS Id, org_id AS OrgId, stripe_customer_id AS StripeCustomerId, livemode AS Livemode,
        email AS Email, name AS Name FROM billing_customers";

    public static async Task AcquireAppLockAsync(SqlConnection c, IDbTransaction tx, string resource, CancellationToken ct)
    {
        await c.ExecuteAsync(new CommandDefinition(
            "DECLARE @r INT; EXEC @r = sp_getapplock @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; IF @r < 0 THROW 50010, 'Could not acquire billing lock.', 1;",
            new { Resource = resource }, tx, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ overrides
    public async Task<List<OverrideRow>> ListOverridesAsync(Guid orgId, string? productCode, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<OverrideRow>(new CommandDefinition(@"
            SELECT org_id AS OrgId, feature_key AS FeatureKey, value_json AS ValueJson, effective_from AS EffectiveFrom, expires_at AS ExpiresAt,
                   reason AS Reason, created_by AS CreatedBy, created_at AS CreatedAt
            FROM org_feature_overrides WHERE org_id = @OrgId AND (@Prefix IS NULL OR feature_key LIKE @Prefix)",
            new { OrgId = orgId, Prefix = productCode is null ? null : productCode + ".%" }, cancellationToken: ct))).ToList();
    }

    public async Task UpsertOverrideAsync(OverrideRow row, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            MERGE org_feature_overrides WITH (HOLDLOCK) AS t
            USING (SELECT @OrgId AS org_id, @FeatureKey AS feature_key) AS s ON t.org_id = s.org_id AND t.feature_key = s.feature_key
            WHEN MATCHED THEN UPDATE SET value_json = @ValueJson, effective_from = @EffectiveFrom, expires_at = @ExpiresAt, reason = @Reason,
                created_by = @CreatedBy, updated_at = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN INSERT (org_id, feature_key, value_json, effective_from, expires_at, reason, created_by, created_at, updated_at)
                VALUES (@OrgId, @FeatureKey, @ValueJson, @EffectiveFrom, @ExpiresAt, @Reason, @CreatedBy, SYSUTCDATETIME(), SYSUTCDATETIME());",
            row, cancellationToken: ct));
    }

    public async Task<bool> DeleteOverrideAsync(Guid orgId, string featureKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteAsync(new CommandDefinition("DELETE FROM org_feature_overrides WHERE org_id = @OrgId AND feature_key = @Key",
            new { OrgId = orgId, Key = featureKey }, cancellationToken: ct)) > 0;
    }

    // ------------------------------------------------------------------ subscription add-ons (recurring)
    public async Task<List<SubscriptionAddonRow>> ListActiveAddonsAsync(Guid orgId, string productKey, DateTimeOffset now, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<SubscriptionAddonRow>(new CommandDefinition(@"
            SELECT sa.id AS Id, sa.org_id AS OrgId, sa.product_key AS ProductKey, sa.addon_id AS AddonId, a.code AS AddonCode,
                   sa.addon_price_id AS AddonPriceId, sa.quantity AS Quantity, sa.status AS Status, sa.stripe_subscription_id AS StripeSubscriptionId,
                   sa.starts_at AS StartsAt, sa.ends_at AS EndsAt
            FROM subscription_addons sa JOIN addons a ON a.id = sa.addon_id
            WHERE sa.org_id = @OrgId AND sa.product_key = @Product AND sa.status = 'active'
              AND sa.starts_at <= @Now AND (sa.ends_at IS NULL OR sa.ends_at > @Now)",
            new { OrgId = orgId, Product = productKey, Now = now }, cancellationToken: ct))).ToList();
    }

    public async Task UpsertSubscriptionAddonFromStripeAsync(Guid orgId, string productKey, Guid addonId, Guid? addonPriceId, int quantity, string status,
        string stripeSubscriptionId, string? stripeItemId, DateTimeOffset startsAt, DateTimeOffset? endsAt, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            IF EXISTS (SELECT 1 FROM subscription_addons WITH (UPDLOCK, HOLDLOCK) WHERE stripe_subscription_id = @Sub AND addon_id = @AddonId)
                UPDATE subscription_addons SET quantity = @Qty, status = @Status, addon_price_id = @PriceId, stripe_subscription_item_id = @Item,
                    ends_at = @EndsAt, updated_at = SYSUTCDATETIME()
                WHERE stripe_subscription_id = @Sub AND addon_id = @AddonId;
            ELSE
                INSERT INTO subscription_addons (id, org_id, product_key, addon_id, addon_price_id, quantity, status, stripe_subscription_id,
                    stripe_subscription_item_id, starts_at, ends_at, created_at, updated_at)
                VALUES (NEWID(), @OrgId, @Product, @AddonId, @PriceId, @Qty, @Status, @Sub, @Item, @StartsAt, @EndsAt, SYSUTCDATETIME(), SYSUTCDATETIME());",
            new
            {
                OrgId = orgId, Product = productKey, AddonId = addonId, PriceId = addonPriceId, Qty = quantity, Status = status,
                Sub = stripeSubscriptionId, Item = stripeItemId, StartsAt = startsAt, EndsAt = endsAt
            }, cancellationToken: ct));
    }

    /// <summary>Add-on items that are no longer on the Stripe subscription are ended (the row is kept as history; business data is never touched).</summary>
    public async Task<int> EndStripeAddonsNotInAsync(string stripeSubscriptionId, IReadOnlyCollection<Guid> keepAddonIds, DateTimeOffset endsAt, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE subscription_addons SET status = 'canceled', ends_at = @EndsAt, updated_at = SYSUTCDATETIME()
            WHERE stripe_subscription_id = @Sub AND status = 'active'" + (keepAddonIds.Count > 0 ? " AND addon_id NOT IN @Keep" : ""),
            new { Sub = stripeSubscriptionId, Keep = keepAddonIds, EndsAt = endsAt }, cancellationToken: ct));
    }

    public async Task<SubscriptionAddonRow?> GetActiveAddonAsync(Guid orgId, string productKey, Guid addonId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QuerySingleOrDefaultAsync<SubscriptionAddonRow>(new CommandDefinition(@"
            SELECT TOP 1 sa.id AS Id, sa.org_id AS OrgId, sa.product_key AS ProductKey, sa.addon_id AS AddonId, a.code AS AddonCode,
                   sa.addon_price_id AS AddonPriceId, sa.quantity AS Quantity, sa.status AS Status, sa.stripe_subscription_id AS StripeSubscriptionId,
                   sa.stripe_subscription_item_id AS StripeSubscriptionItemId, sa.starts_at AS StartsAt, sa.ends_at AS EndsAt
            FROM subscription_addons sa JOIN addons a ON a.id = sa.addon_id
            WHERE sa.org_id = @OrgId AND sa.product_key = @Product AND sa.addon_id = @AddonId AND sa.status = 'active'
            ORDER BY sa.created_at DESC",
            new { OrgId = orgId, Product = productKey, AddonId = addonId }, cancellationToken: ct));
    }

    /// <summary>Sets the quantity of a manually billed recurring add-on (no Stripe). Quantity 0 ends it.</summary>
    public async Task SetManualAddonAsync(Guid orgId, string productKey, Guid addonId, Guid? addonPriceId, int quantity, DateTimeOffset now, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            IF EXISTS (SELECT 1 FROM subscription_addons WITH (UPDLOCK, HOLDLOCK)
                       WHERE org_id = @OrgId AND product_key = @Product AND addon_id = @AddonId AND stripe_subscription_id IS NULL AND status = 'active')
                UPDATE subscription_addons
                SET quantity = CASE WHEN @Qty > 0 THEN @Qty ELSE quantity END,
                    status = CASE WHEN @Qty > 0 THEN 'active' ELSE 'canceled' END,
                    ends_at = CASE WHEN @Qty > 0 THEN NULL ELSE @Now END,
                    addon_price_id = COALESCE(@PriceId, addon_price_id), updated_at = SYSUTCDATETIME()
                WHERE org_id = @OrgId AND product_key = @Product AND addon_id = @AddonId AND stripe_subscription_id IS NULL AND status = 'active';
            ELSE IF @Qty > 0
                INSERT INTO subscription_addons (id, org_id, product_key, addon_id, addon_price_id, quantity, status, starts_at, created_at, updated_at)
                VALUES (NEWID(), @OrgId, @Product, @AddonId, @PriceId, @Qty, 'active', @Now, SYSUTCDATETIME(), SYSUTCDATETIME());",
            new { OrgId = orgId, Product = productKey, AddonId = addonId, PriceId = addonPriceId, Qty = quantity, Now = now }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ capacity snapshots
    public async Task<Dictionary<string, long>> GetCapacitySnapshotsAsync(Guid orgId, string productKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = await c.QueryAsync<(string FeatureKey, long Quantity)>(new CommandDefinition(
            "SELECT feature_key, quantity FROM capacity_snapshots WHERE org_id = @OrgId AND product_key = @Product",
            new { OrgId = orgId, Product = productKey }, cancellationToken: ct));
        return rows.ToDictionary(r => r.FeatureKey, r => r.Quantity, StringComparer.OrdinalIgnoreCase);
    }

    public async Task UpsertCapacitySnapshotAsync(Guid orgId, string productKey, string featureKey, long quantity, DateTimeOffset reportedAt, string? source, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            MERGE capacity_snapshots WITH (HOLDLOCK) AS t
            USING (SELECT @OrgId AS org_id, @Product AS product_key, @Key AS feature_key) AS s
               ON t.org_id = s.org_id AND t.product_key = s.product_key AND t.feature_key = s.feature_key
            WHEN MATCHED AND t.reported_at <= @At THEN UPDATE SET quantity = @Qty, reported_at = @At, source = @Source
            WHEN NOT MATCHED THEN INSERT (org_id, product_key, feature_key, quantity, reported_at, source) VALUES (@OrgId, @Product, @Key, @Qty, @At, @Source);",
            new { OrgId = orgId, Product = productKey, Key = featureKey, Qty = quantity, At = reportedAt, Source = source }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ invoices
    public async Task UpsertInvoiceAsync(InvoiceRow row, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            MERGE billing_invoices WITH (HOLDLOCK) AS t
            USING (SELECT @StripeInvoiceId AS stripe_invoice_id) AS s ON t.stripe_invoice_id = s.stripe_invoice_id
            WHEN MATCHED THEN UPDATE SET status = @Status, amount_due_minor = @AmountDueMinor, amount_paid_minor = @AmountPaidMinor,
                hosted_invoice_url = @HostedInvoiceUrl, invoice_pdf_url = @InvoicePdfUrl, number = @Number,
                product_key = COALESCE(@ProductKey, t.product_key), updated_at = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN INSERT (id, org_id, product_key, stripe_invoice_id, stripe_subscription_id, number, status, currency,
                amount_due_minor, amount_paid_minor, hosted_invoice_url, invoice_pdf_url, period_start, period_end, stripe_created_at, created_at, updated_at)
                VALUES (NEWID(), @OrgId, @ProductKey, @StripeInvoiceId, @StripeSubscriptionId, @Number, @Status, @Currency,
                @AmountDueMinor, @AmountPaidMinor, @HostedInvoiceUrl, @InvoicePdfUrl, @PeriodStart, @PeriodEnd, @StripeCreatedAt, SYSUTCDATETIME(), SYSUTCDATETIME());",
            row, cancellationToken: ct));
    }

    public async Task<List<InvoiceRow>> ListInvoicesAsync(Guid orgId, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<InvoiceRow>(new CommandDefinition(@"
            SELECT TOP (@Take) id AS Id, org_id AS OrgId, product_key AS ProductKey, stripe_invoice_id AS StripeInvoiceId,
                   stripe_subscription_id AS StripeSubscriptionId, number AS Number, status AS Status, currency AS Currency,
                   amount_due_minor AS AmountDueMinor, amount_paid_minor AS AmountPaidMinor, hosted_invoice_url AS HostedInvoiceUrl,
                   invoice_pdf_url AS InvoicePdfUrl, period_start AS PeriodStart, period_end AS PeriodEnd, stripe_created_at AS StripeCreatedAt
            FROM billing_invoices WHERE org_id = @OrgId ORDER BY stripe_created_at DESC", new { OrgId = orgId, Take = take }, cancellationToken: ct))).ToList();
    }

    // ------------------------------------------------------------------ checkout sessions
    public async Task<Guid> CreateCheckoutSessionAsync(Guid orgId, string productKey, string kind, Guid? planPriceId, Guid? addonPriceId, int quantity,
        Guid? userId, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO billing_checkout_sessions (id, org_id, product_key, kind, plan_price_id, addon_price_id, quantity, status, created_by_user_id, created_at)
            VALUES (@Id, @OrgId, @Product, @Kind, @PlanPriceId, @AddonPriceId, @Qty, 'open', @UserId, SYSUTCDATETIME())",
            new { Id = id, OrgId = orgId, Product = productKey, Kind = kind, PlanPriceId = planPriceId, AddonPriceId = addonPriceId, Qty = quantity, UserId = userId },
            cancellationToken: ct));
        return id;
    }

    public async Task SetCheckoutStripeIdAsync(Guid id, string stripeSessionId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE billing_checkout_sessions SET stripe_session_id = @S WHERE id = @Id",
            new { Id = id, S = stripeSessionId }, cancellationToken: ct));
    }

    public async Task<CheckoutSessionRow?> GetCheckoutSessionAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<CheckoutSessionRow>(new CommandDefinition(CheckoutSelect + " WHERE id = @Id", new { Id = id }, cancellationToken: ct));
    }

    public async Task<CheckoutSessionRow?> GetCheckoutSessionByStripeIdAsync(string stripeSessionId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<CheckoutSessionRow>(new CommandDefinition(CheckoutSelect + " WHERE stripe_session_id = @S",
            new { S = stripeSessionId }, cancellationToken: ct));
    }

    public async Task SetCheckoutStatusAsync(Guid id, string status, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE billing_checkout_sessions SET status = @Status,
                completed_at = CASE WHEN @Status = 'completed' THEN COALESCE(completed_at, SYSUTCDATETIME()) ELSE completed_at END
            WHERE id = @Id AND status <> 'completed'", new { Id = id, Status = status }, cancellationToken: ct));
    }

    private const string CheckoutSelect = @"SELECT id AS Id, org_id AS OrgId, product_key AS ProductKey, kind AS Kind, plan_price_id AS PlanPriceId,
        addon_price_id AS AddonPriceId, quantity AS Quantity, stripe_session_id AS StripeSessionId, status AS Status,
        created_by_user_id AS CreatedByUserId, created_at AS CreatedAt, completed_at AS CompletedAt FROM billing_checkout_sessions";

    // ------------------------------------------------------------------ events & audit
    public async Task AddBillingEventAsync(Guid? orgId, string? productKey, string type, Guid? subscriptionId, object data, string? actor,
        string? stripeEventId, string? correlationId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO billing_events (id, org_id, product_key, type, subscription_id, actor, stripe_event_id, correlation_id, data_json, created_at)
            VALUES (NEWID(), @OrgId, @Product, @Type, @SubId, @Actor, @EventId, @Correlation, @Data, SYSUTCDATETIME())",
            new
            {
                OrgId = orgId, Product = productKey, Type = type, SubId = subscriptionId, Actor = actor, EventId = stripeEventId,
                Correlation = correlationId, Data = JsonSerializer.Serialize(data)
            }, cancellationToken: ct));
    }

    /// <summary>Records a Stripe-driven billing event once per (Stripe event, type): webhook replays do not duplicate it.</summary>
    public async Task AddStripeBillingEventOnceAsync(Guid? orgId, string? productKey, string type, object data, string stripeEventId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO billing_events (id, org_id, product_key, type, subscription_id, actor, stripe_event_id, correlation_id, data_json, created_at)
            SELECT NEWID(), @OrgId, @Product, @Type, NULL, 'stripe', @EventId, NULL, @Data, SYSUTCDATETIME()
            WHERE NOT EXISTS (SELECT 1 FROM billing_events WHERE stripe_event_id = @EventId AND type = @Type)",
            new { OrgId = orgId, Product = productKey, Type = type, EventId = stripeEventId, Data = JsonSerializer.Serialize(data) }, cancellationToken: ct));
    }

    public async Task<List<object>> ListBillingEventsAsync(Guid orgId, string? productKey, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT TOP (@Take) id, product_key AS productKey, type, subscription_id AS subscriptionId, actor, stripe_event_id AS stripeEventId,
                   correlation_id AS correlationId, data_json AS dataJson, created_at AS createdAt
            FROM billing_events WHERE org_id = @OrgId AND (@Product IS NULL OR product_key = @Product) ORDER BY created_at DESC",
            new { OrgId = orgId, Product = productKey, Take = take }, cancellationToken: ct))).Cast<object>().ToList();
    }

    /// <summary>Administrative changes also go to the shared audit_log (actor kept in metadata, like the admin console).</summary>
    public async Task AddAuditAsync(Guid? orgId, string action, string entityType, Guid? entityId, string actor, object data, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO audit_log (id, org_id, actor_user_id, action, entity_type, entity_id, metadata, created_at)
            VALUES (NEWID(), @OrgId, NULL, @Action, @EntityType, @EntityId, @Metadata, SYSUTCDATETIME())",
            new
            {
                OrgId = orgId, Action = action, EntityType = entityType, EntityId = entityId,
                Metadata = JsonSerializer.Serialize(new { source = "nexa-billing", actor, data })
            }, cancellationToken: ct));
    }
}

/// <summary>Complete subscription state written by <see cref="OrgBillingRepository.UpsertSubscriptionAsync"/>.</summary>
public class SubscriptionWrite
{
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public Guid PlanId { get; set; }
    public Guid? PlanPriceId { get; set; }
    public string? BillingInterval { get; set; }
    public string Status { get; set; } = "";
    public string BillingMode { get; set; } = "manual";
    public bool IsCustom { get; set; }
    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }
    public string? StripeSubscriptionItemId { get; set; }
    public string? StripeScheduleId { get; set; }
    public DateTimeOffset? CurrentPeriodStart { get; set; }
    public DateTimeOffset? CurrentPeriodEnd { get; set; }
    public bool CancelAtPeriodEnd { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public DateTimeOffset? TrialEnd { get; set; }
    public DateTimeOffset? UsageAnchorAt { get; set; }
    public DateTimeOffset? PastDueSince { get; set; }
    public Guid? PendingPlanPriceId { get; set; }
    public DateTimeOffset? PendingChangeAt { get; set; }
    public DateTimeOffset? ContractStartsAt { get; set; }
    public DateTimeOffset? ContractEndsAt { get; set; }
    public DateTimeOffset? LastStripeEventAt { get; set; }

    public static SubscriptionWrite From(SubscriptionRow r) => new()
    {
        OrgId = r.OrgId, ProductKey = r.ProductKey, PlanId = r.PlanId, PlanPriceId = r.PlanPriceId, BillingInterval = r.BillingInterval,
        Status = r.Status, BillingMode = r.BillingMode, IsCustom = r.IsCustom, StripeCustomerId = r.StripeCustomerId,
        StripeSubscriptionId = r.StripeSubscriptionId, StripeSubscriptionItemId = r.StripeSubscriptionItemId, StripeScheduleId = r.StripeScheduleId,
        CurrentPeriodStart = r.CurrentPeriodStart, CurrentPeriodEnd = r.CurrentPeriodEnd, CancelAtPeriodEnd = r.CancelAtPeriodEnd,
        CanceledAt = r.CanceledAt, EndedAt = r.EndedAt, TrialEnd = r.TrialEnd, UsageAnchorAt = r.UsageAnchorAt, PastDueSince = r.PastDueSince,
        PendingPlanPriceId = r.PendingPlanPriceId, PendingChangeAt = r.PendingChangeAt, ContractStartsAt = r.ContractStartsAt,
        ContractEndsAt = r.ContractEndsAt, LastStripeEventAt = r.LastStripeEventAt
    };
}
