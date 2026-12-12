using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Data;

namespace NexaApi.Billing.Agreements;

public class AgreementRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public Guid? PlanId { get; set; }
    public string Name { get; set; } = "";
    public string BillingMode { get; set; } = "";
    public string BillingInterval { get; set; } = "";
    public string Currency { get; set; } = "";
    public string Status { get; set; } = "";
    public string? BasePlanKey { get; set; }
    public string? EntitlementsJson { get; set; }
    public DateTimeOffset? ContractStartsAt { get; set; }
    public DateTimeOffset? ContractEndsAt { get; set; }
    public int DaysUntilDue { get; set; }
    public string? BillingEmail { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }
    public string? StripeScheduleId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string Reason { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class AgreementItemRow
{
    public Guid Id { get; set; }
    public Guid AgreementId { get; set; }
    public string ItemKey { get; set; } = "";
    public int Version { get; set; }
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    public long UnitAmountMinor { get; set; }
    public int Quantity { get; set; }
    public string? AddonCode { get; set; }
    public int SortOrder { get; set; }
    public Guid? PriceChangeId { get; set; }
    public Guid? PlanPriceId { get; set; }
    public string? StripeProductId { get; set; }
    public string? StripePriceId { get; set; }

    public AgreementItemTerm ToTerm() => new(ItemKey, Kind, Description, UnitAmountMinor, Quantity, AddonCode, Id.ToString());
}

public class AgreementDiscountRow
{
    public Guid Id { get; set; }
    public Guid AgreementId { get; set; }
    public string DiscountKey { get; set; } = "";
    public string? Description { get; set; }
    public string DiscountType { get; set; } = "";
    public long? AmountOffMinor { get; set; }
    public decimal? PercentOff { get; set; }
    public string Duration { get; set; } = "";
    public int? DurationCycles { get; set; }
    public string Starts { get; set; } = "";
    public DateTimeOffset? StartsAt { get; set; }
    public int SortOrder { get; set; }
    public string? StripeCouponId { get; set; }
    public DateTimeOffset? EffectiveFrom { get; set; }
    public DateTimeOffset? EffectiveUntil { get; set; }

    public AgreementDiscountTerm ToTerm() => new(DiscountKey, DiscountType, AmountOffMinor, PercentOff, Duration, DurationCycles, Starts, StartsAt, Description);
}

public class AgreementPriceChangeRow
{
    public Guid Id { get; set; }
    public Guid AgreementId { get; set; }
    public string ChangeKey { get; set; } = "";
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset? AppliesAt { get; set; }
    public string Status { get; set; } = "";
    public string? IdempotencyKey { get; set; }
    public string Reason { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
}

/// <summary>Everything stored for one agreement.</summary>
public sealed record AgreementBundle(AgreementRow Agreement, IReadOnlyList<AgreementItemRow> Items, IReadOnlyList<AgreementDiscountRow> Discounts,
    IReadOnlyList<AgreementPriceChangeRow> Changes)
{
    /// <summary>Commercial terms (canceled price changes excluded). Item versions carry their row id as <see cref="AgreementItemTerm.Ref"/>.</summary>
    public AgreementTerms Terms()
    {
        var live = Changes.Where(c => c.Status != "canceled").OrderBy(c => c.EffectiveAt).ToList();
        return new AgreementTerms(Agreement.BillingInterval, Agreement.Currency,
            Items.Where(i => i.PriceChangeId is null).OrderBy(i => i.SortOrder).Select(i => i.ToTerm()).ToList(),
            Discounts.OrderBy(d => d.SortOrder).Select(d => d.ToTerm()).ToList(),
            live.Select(c => new AgreementPriceChangeTerm(c.ChangeKey, c.EffectiveAt,
                Items.Where(i => i.PriceChangeId == c.Id).OrderBy(i => i.SortOrder).Select(i => i.ToTerm()).ToList())).ToList());
    }

    public AgreementItemRow? ItemByRef(string? reference) => Guid.TryParse(reference, out var id) ? Items.FirstOrDefault(i => i.Id == id) : null;
}

public class AgreementRepository
{
    private readonly IDbConnectionFactory _db;

    public AgreementRepository(IDbConnectionFactory db) => _db = db;

    private const string AgreementColumns = @"id AS Id, org_id AS OrgId, product_key AS ProductKey, plan_id AS PlanId, name AS Name, billing_mode AS BillingMode,
        billing_interval AS BillingInterval, currency AS Currency, status AS Status, base_plan_key AS BasePlanKey, entitlements_json AS EntitlementsJson,
        contract_starts_at AS ContractStartsAt, contract_ends_at AS ContractEndsAt, days_until_due AS DaysUntilDue, billing_email AS BillingEmail,
        activated_at AS ActivatedAt, stripe_customer_id AS StripeCustomerId, stripe_subscription_id AS StripeSubscriptionId, stripe_schedule_id AS StripeScheduleId,
        idempotency_key AS IdempotencyKey, request_hash AS RequestHash, reason AS Reason, created_by AS CreatedBy, created_at AS CreatedAt, updated_at AS UpdatedAt";

    private const string ItemColumns = @"id AS Id, agreement_id AS AgreementId, item_key AS ItemKey, version AS Version, kind AS Kind, description AS Description,
        unit_amount_minor AS UnitAmountMinor, quantity AS Quantity, addon_code AS AddonCode, sort_order AS SortOrder, price_change_id AS PriceChangeId,
        plan_price_id AS PlanPriceId, stripe_product_id AS StripeProductId, stripe_price_id AS StripePriceId";

    private const string DiscountColumns = @"id AS Id, agreement_id AS AgreementId, discount_key AS DiscountKey, description AS Description,
        discount_type AS DiscountType, amount_off_minor AS AmountOffMinor, percent_off AS PercentOff, duration AS Duration, duration_cycles AS DurationCycles,
        starts AS Starts, starts_at AS StartsAt, sort_order AS SortOrder, stripe_coupon_id AS StripeCouponId, effective_from AS EffectiveFrom,
        effective_until AS EffectiveUntil";

    private const string ChangeColumns = @"id AS Id, agreement_id AS AgreementId, change_key AS ChangeKey, effective_at AS EffectiveAt, applies_at AS AppliesAt,
        status AS Status, idempotency_key AS IdempotencyKey, reason AS Reason, created_by AS CreatedBy, created_at AS CreatedAt, canceled_at AS CanceledAt";

    public async Task<AgreementRow?> GetAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AgreementRow>(new CommandDefinition($"SELECT {AgreementColumns} FROM custom_agreements WHERE id = @Id",
            new { Id = id }, cancellationToken: ct));
    }

    public async Task<AgreementRow?> GetByIdempotencyKeyAsync(string key, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AgreementRow>(new CommandDefinition($"SELECT {AgreementColumns} FROM custom_agreements WHERE idempotency_key = @K",
            new { K = key }, cancellationToken: ct));
    }

    /// <summary>The organization's agreement for the product that is waiting for its first payment (newest first), or null.</summary>
    public async Task<AgreementRow?> GetPendingAsync(Guid orgId, string productKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AgreementRow>(new CommandDefinition(
            $"SELECT TOP 1 {AgreementColumns} FROM custom_agreements WHERE org_id = @O AND product_key = @P AND status = 'pending_activation' AND activated_at IS NULL ORDER BY created_at DESC",
            new { O = orgId, P = productKey }, cancellationToken: ct));
    }

    /// <summary>Stripe ids of the organization's still-open subscription Checkout sessions for the product.</summary>
    public async Task<List<(Guid Id, string StripeSessionId)>> ListOpenCheckoutsAsync(Guid orgId, string productKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = await c.QueryAsync<(Guid Id, string StripeSessionId)>(new CommandDefinition(
            "SELECT id AS Id, stripe_session_id AS StripeSessionId FROM billing_checkout_sessions WHERE org_id = @O AND product_key = @P AND kind = 'subscription' AND status = 'open' AND stripe_session_id IS NOT NULL",
            new { O = orgId, P = productKey }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<AgreementRow?> GetByPlanAsync(Guid planId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AgreementRow>(new CommandDefinition(
            $"SELECT TOP 1 {AgreementColumns} FROM custom_agreements WHERE plan_id = @P ORDER BY created_at DESC", new { P = planId }, cancellationToken: ct));
    }

    public async Task<AgreementBundle?> LoadAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        using var multi = await c.QueryMultipleAsync(new CommandDefinition($@"
            SELECT {AgreementColumns} FROM custom_agreements WHERE id = @Id;
            SELECT {ItemColumns} FROM custom_agreement_items WHERE agreement_id = @Id ORDER BY sort_order, item_key, version;
            SELECT {DiscountColumns} FROM custom_agreement_discounts WHERE agreement_id = @Id ORDER BY sort_order;
            SELECT {ChangeColumns} FROM custom_agreement_price_changes WHERE agreement_id = @Id ORDER BY effective_at, created_at;",
            new { Id = id }, cancellationToken: ct));
        var a = await multi.ReadFirstOrDefaultAsync<AgreementRow>();
        if (a is null) return null;
        return new AgreementBundle(a, (await multi.ReadAsync<AgreementItemRow>()).ToList(), (await multi.ReadAsync<AgreementDiscountRow>()).ToList(),
            (await multi.ReadAsync<AgreementPriceChangeRow>()).ToList());
    }

    /// <summary>Inserts the agreement with its initial items, discounts and price changes in one transaction.
    /// Returns false when another request already used the idempotency key (unique constraint).</summary>
    public async Task<bool> InsertAsync(AgreementRow a, IReadOnlyList<AgreementItemRow> items, IReadOnlyList<AgreementDiscountRow> discounts,
        IReadOnlyList<(AgreementPriceChangeRow Change, IReadOnlyList<AgreementItemRow> Items)> changes, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        try
        {
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO custom_agreements (id, org_id, product_key, plan_id, name, billing_mode, billing_interval, currency, status, base_plan_key,
                    entitlements_json, contract_starts_at, contract_ends_at, days_until_due, billing_email, idempotency_key, request_hash, reason, created_by,
                    created_at, updated_at)
                VALUES (@Id, @OrgId, @ProductKey, @PlanId, @Name, @BillingMode, @BillingInterval, @Currency, @Status, @BasePlanKey, @EntitlementsJson,
                    @ContractStartsAt, @ContractEndsAt, @DaysUntilDue, @BillingEmail, @IdempotencyKey, @RequestHash, @Reason, @CreatedBy,
                    SYSUTCDATETIME(), SYSUTCDATETIME())", a, tx, cancellationToken: ct));
            foreach (var (change, _) in changes) await InsertChangeAsync(c, tx, change, ct);
            foreach (var i in items.Concat(changes.SelectMany(x => x.Items))) await InsertItemAsync(c, tx, i, ct);
            foreach (var d in discounts)
                await c.ExecuteAsync(new CommandDefinition(@"
                    INSERT INTO custom_agreement_discounts (id, agreement_id, discount_key, description, discount_type, amount_off_minor, percent_off, duration,
                        duration_cycles, starts, starts_at, sort_order)
                    VALUES (@Id, @AgreementId, @DiscountKey, @Description, @DiscountType, @AmountOffMinor, @PercentOff, @Duration, @DurationCycles, @Starts,
                        @StartsAt, @SortOrder)", d, tx, cancellationToken: ct));
            tx.Commit();
            return true;
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601 && ex.Message.Contains("UQ_custom_agreements_idempotency", StringComparison.Ordinal))
        {
            tx.Rollback();
            return false;
        }
    }

    private static Task InsertItemAsync(SqlConnection c, SqlTransaction tx, AgreementItemRow i, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO custom_agreement_items (id, agreement_id, item_key, version, kind, description, unit_amount_minor, quantity, addon_code, sort_order,
                price_change_id)
            VALUES (@Id, @AgreementId, @ItemKey, @Version, @Kind, @Description, @UnitAmountMinor, @Quantity, @AddonCode, @SortOrder, @PriceChangeId)",
            i, tx, cancellationToken: ct));

    private static Task InsertChangeAsync(SqlConnection c, SqlTransaction tx, AgreementPriceChangeRow ch, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO custom_agreement_price_changes (id, agreement_id, change_key, effective_at, status, idempotency_key, reason, created_by, created_at)
            VALUES (@Id, @AgreementId, @ChangeKey, @EffectiveAt, @Status, @IdempotencyKey, @Reason, @CreatedBy, SYSUTCDATETIME())",
            ch, tx, cancellationToken: ct));

    /// <summary>Adds a price change and its item versions. Returns false when the change key or idempotency key is already used.</summary>
    public async Task<bool> InsertPriceChangeAsync(AgreementPriceChangeRow change, IReadOnlyList<AgreementItemRow> items, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        try
        {
            await InsertChangeAsync(c, tx, change, ct);
            foreach (var i in items)
            {
                // Next version per item key, computed under the transaction (the unique constraint protects concurrent writers).
                i.Version = await c.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT ISNULL(MAX(version), 0) + 1 FROM custom_agreement_items WITH (UPDLOCK, HOLDLOCK) WHERE agreement_id = @A AND item_key = @K",
                    new { A = change.AgreementId, K = i.ItemKey }, tx, cancellationToken: ct));
                await InsertItemAsync(c, tx, i, ct);
            }
            await Touch(c, tx, change.AgreementId, ct);
            tx.Commit();
            return true;
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            tx.Rollback();
            return false;
        }
    }

    public async Task<AgreementPriceChangeRow?> GetPriceChangeByIdempotencyKeyAsync(Guid agreementId, string key, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AgreementPriceChangeRow>(new CommandDefinition(
            $"SELECT {ChangeColumns} FROM custom_agreement_price_changes WHERE agreement_id = @A AND idempotency_key = @K", new { A = agreementId, K = key },
            cancellationToken: ct));
    }

    private static Task Touch(SqlConnection c, SqlTransaction? tx, Guid id, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("UPDATE custom_agreements SET updated_at = SYSUTCDATETIME() WHERE id = @Id", new { Id = id }, tx, cancellationToken: ct));

    private async Task ExecAsync(string sql, object args, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }

    public Task DeleteDraftAsync(Guid id, CancellationToken ct) => ExecAsync(@"
        IF EXISTS (SELECT 1 FROM custom_agreements WHERE id = @Id AND status = 'draft' AND plan_id IS NULL)
        BEGIN
            DELETE FROM custom_agreement_items WHERE agreement_id = @Id;
            DELETE FROM custom_agreement_discounts WHERE agreement_id = @Id;
            DELETE FROM custom_agreement_price_changes WHERE agreement_id = @Id;
            DELETE FROM custom_agreements WHERE id = @Id AND status = 'draft' AND plan_id IS NULL;
        END", new { Id = id }, ct);

    public Task SetPlanAsync(Guid id, Guid planId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreements SET plan_id = @P, updated_at = SYSUTCDATETIME() WHERE id = @Id AND plan_id IS NULL", new { Id = id, P = planId }, ct);

    public Task SetStatusAsync(Guid id, string status, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreements SET status = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id", new { Id = id, S = status }, ct);

    public Task SetStripeCustomerAsync(Guid id, string customerId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreements SET stripe_customer_id = @C, updated_at = SYSUTCDATETIME() WHERE id = @Id", new { Id = id, C = customerId }, ct);

    public Task SetItemStripeAsync(Guid itemId, string productId, string priceId, Guid? planPriceId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreement_items SET stripe_product_id = @Prod, stripe_price_id = @Price, plan_price_id = COALESCE(@PP, plan_price_id) WHERE id = @Id",
            new { Id = itemId, Prod = productId, Price = priceId, PP = planPriceId }, ct);

    public Task SetItemPlanPriceAsync(Guid itemId, Guid planPriceId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreement_items SET plan_price_id = @PP WHERE id = @Id", new { Id = itemId, PP = planPriceId }, ct);

    public Task SetCouponAsync(Guid discountId, string couponId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreement_discounts SET stripe_coupon_id = @C WHERE id = @Id", new { Id = discountId, C = couponId }, ct);

    public Task SetDiscountWindowAsync(Guid discountId, DateTimeOffset from, DateTimeOffset? until, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreement_discounts SET effective_from = @F, effective_until = @U WHERE id = @Id", new { Id = discountId, F = from, U = until }, ct);

    public Task SetChangeScheduleAsync(Guid changeId, DateTimeOffset appliesAt, string status, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreement_price_changes SET applies_at = @A, status = @S WHERE id = @Id AND status <> 'canceled'",
            new { Id = changeId, A = appliesAt, S = status }, ct);

    public async Task<bool> CancelPriceChangeAsync(Guid changeId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteAsync(new CommandDefinition(
            "UPDATE custom_agreement_price_changes SET status = 'canceled', canceled_at = SYSUTCDATETIME() WHERE id = @Id AND status <> 'canceled'",
            new { Id = changeId }, cancellationToken: ct)) == 1;
    }

    public Task SetSubscriptionAsync(Guid id, string subscriptionId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreements SET stripe_subscription_id = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id AND (stripe_subscription_id IS NULL OR stripe_subscription_id = @S)",
            new { Id = id, S = subscriptionId }, ct);

    public Task SetScheduleAsync(Guid id, string? scheduleId, CancellationToken ct) =>
        ExecAsync("UPDATE custom_agreements SET stripe_schedule_id = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id", new { Id = id, S = scheduleId }, ct);

    /// <summary>Marks the agreement active exactly once (concurrent webhook deliveries race here). Returns true for the caller that activated it.</summary>
    public async Task<bool> TryActivateAsync(Guid id, DateTimeOffset activatedAt, string? subscriptionId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE custom_agreements SET status = 'active', activated_at = @At, stripe_subscription_id = COALESCE(stripe_subscription_id, @S), updated_at = SYSUTCDATETIME()
            WHERE id = @Id AND activated_at IS NULL AND status IN ('pending_activation', 'draft')",
            new { Id = id, At = activatedAt, S = subscriptionId }, cancellationToken: ct)) == 1;
    }

    public async Task<List<object>> ListAuditAsync(Guid agreementId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = await c.QueryAsync<(string Action, string? Metadata, DateTimeOffset CreatedAt)>(new CommandDefinition(@"
            SELECT TOP 50 action, metadata, created_at FROM audit_log WHERE entity_type = 'custom_agreement' AND entity_id = @Id ORDER BY created_at DESC",
            new { Id = agreementId }, cancellationToken: ct));
        return rows.Select(r =>
        {
            System.Text.Json.JsonElement? meta = null;
            try { if (r.Metadata is not null) meta = System.Text.Json.JsonDocument.Parse(r.Metadata).RootElement.Clone(); } catch (System.Text.Json.JsonException) { }
            return (object)new { action = r.Action, createdAt = r.CreatedAt, actor = meta?.TryGetProperty("actor", out var ac) == true ? ac.GetString() : null,
                data = meta?.TryGetProperty("data", out var d) == true ? d : (System.Text.Json.JsonElement?)null };
        }).ToList();
    }

    /// <summary>Lightweight list for the console (current standard recurring total from the initial items and applied changes).</summary>
    public async Task<List<Guid>> ListActiveIdsAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<Guid>(new CommandDefinition(
            "SELECT id FROM custom_agreements WHERE status = 'active' AND activated_at IS NOT NULL", cancellationToken: ct))).ToList();
    }

    public async Task<List<dynamic>> ListAsync(Guid? orgId, string? product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT a.id, a.org_id AS orgId, o.name AS orgName, a.product_key AS productKey, a.name, a.billing_mode AS billingMode,
                   a.billing_interval AS interval, a.currency, a.status, a.activated_at AS activatedAt, a.created_at AS createdAt, p.[key] AS planKey,
                   (SELECT SUM(i.unit_amount_minor * i.quantity) FROM custom_agreement_items i WHERE i.agreement_id = a.id AND i.price_change_id IS NULL) AS initialRecurringMinor,
                   (SELECT COUNT(1) FROM custom_agreement_discounts d WHERE d.agreement_id = a.id) AS discounts,
                   (SELECT COUNT(1) FROM custom_agreement_price_changes ch WHERE ch.agreement_id = a.id AND ch.status <> 'canceled') AS priceChanges
            FROM custom_agreements a
            LEFT JOIN organizations o ON o.id = a.org_id
            LEFT JOIN plans p ON p.id = a.plan_id
            WHERE (@Org IS NULL OR a.org_id = @Org) AND (@Product IS NULL OR a.product_key = @Product)
            ORDER BY a.created_at DESC", new { Org = orgId, Product = product }, cancellationToken: ct))).ToList();
    }
}
