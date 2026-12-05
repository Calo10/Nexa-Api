using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Data;
using System.Data;
using System.Text.Json;

namespace NexaApi.Billing.Services;

public sealed record CreditBalance(string CreditType, long Remaining, long Reserved, long Available, DateTimeOffset? NextExpiry, IReadOnlyList<CreditGrantRow> Grants);

/// <summary>
/// Purchased (one-time) credits. Each purchase is a grant with its own expiry; consumption takes included allowance first,
/// then grants by earliest expiry (see <see cref="UsageLedger"/>). Every movement is written to credit_transactions.
/// </summary>
public class CreditService
{
    private readonly IDbConnectionFactory _db;
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<CreditService> _logger;

    public CreditService(IDbConnectionFactory db, BillingCatalogRepository catalog, OrgBillingRepository orgs, IOptions<BillingOptions> options,
        TimeProvider clock, ILogger<CreditService> logger)
    {
        _db = db;
        _catalog = catalog;
        _orgs = orgs;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    private const string GrantSelect = @"
        SELECT id AS Id, org_id AS OrgId, product_key AS ProductKey, credit_type AS CreditType, source AS Source, addon_id AS AddonId,
               checkout_session_id AS CheckoutSessionId, stripe_payment_intent_id AS StripePaymentIntentId,
               original_amount AS OriginalAmount, remaining_amount AS RemainingAmount, reserved_amount AS ReservedAmount,
               cost_budget_usd AS CostBudgetUsd, cost_remaining_usd AS CostRemainingUsd, cost_reserved_usd AS CostReservedUsd,
               status AS Status, granted_at AS GrantedAt, expires_at AS ExpiresAt
        FROM credit_grants";

    public async Task<List<CreditGrantRow>> ListGrantsAsync(Guid orgId, string product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<CreditGrantRow>(new CommandDefinition(GrantSelect + " WHERE org_id = @OrgId AND product_key = @Product ORDER BY granted_at DESC",
            new { OrgId = orgId, Product = product }, cancellationToken: ct))).ToList();
    }

    public async Task<CreditBalance> GetBalanceAsync(Guid orgId, string product, string creditType, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var grants = (await ListGrantsAsync(orgId, product, ct))
            .Where(g => g.CreditType == creditType && g.Status == "active" && (g.ExpiresAt is null || g.ExpiresAt > now)).ToList();
        var remaining = grants.Sum(g => g.RemainingAmount);
        var reserved = grants.Sum(g => g.ReservedAmount);
        return new CreditBalance(creditType, remaining, reserved, remaining - reserved, grants.Where(g => g.ExpiresAt is not null).Min(g => g.ExpiresAt), grants);
    }

    /// <summary>
    /// Internal AI cost budget that travels with purchased AI tokens: the add-on's explicit budget, or the plan's budget per token
    /// (ai.budget.monthly / ai.tokens.monthly) times the purchased tokens. Zero when neither is configured.
    /// </summary>
    public async Task<decimal> DeriveCostBudgetAsync(AddonRow addon, long tokens, Guid? planId, CancellationToken ct)
    {
        if (addon.CostBudgetUsd is { } explicitBudget) return explicitBudget * (tokens / (decimal)Math.Max(1, addon.CreditAmount ?? tokens));
        if (planId is null) return 0m;
        var values = await _catalog.GetPlanValuesAsync(planId.Value, ct);
        var budget = values.TryGetValue(FeatureKeys.Full(addon.ProductKey, FeatureKeys.AiBudgetMonthly), out var b) ? EntitlementValue.Parse(b).Limit : null;
        var planTokens = values.TryGetValue(FeatureKeys.Full(addon.ProductKey, FeatureKeys.AiTokensMonthly), out var t) ? EntitlementValue.Parse(t).Limit : null;
        if (budget is not > 0 || planTokens is not > 0) return 0m;
        return Math.Round(budget.Value / planTokens.Value * tokens, 8);
    }

    /// <summary>Grants purchased credits once per checkout / payment (idempotent).</summary>
    public async Task<CreditGrantRow?> GrantPurchaseAsync(Guid orgId, AddonRow addon, int quantity, string? checkoutSessionId, string? paymentIntentId,
        string idempotencyKey, CancellationToken ct)
    {
        if (addon.Kind != "one_time_credit" || addon.CreditType is null || addon.CreditAmount is not > 0)
            throw BillingException.BadRequest($"Add-on '{addon.Code}' does not grant credits.");
        var tokens = addon.CreditAmount.Value * Math.Max(1, quantity);
        var subscription = await _orgs.GetSubscriptionAsync(orgId, addon.ProductKey, ct);
        var budget = await DeriveCostBudgetAsync(addon, tokens, subscription?.PlanId, ct);
        var validity = addon.ValidityMonths ?? _options.PurchasedCreditValidityMonths;
        var now = _clock.GetUtcNow();
        var grant = await InsertGrantAsync(orgId, addon.ProductKey, addon.CreditType, "purchase", addon.Id, checkoutSessionId, paymentIntentId, tokens, budget,
            now, now.AddMonths(validity), idempotencyKey, new { addon = addon.Code, quantity, provisional = addon.IsProvisional }, ct);
        if (grant is not null)
        {
            await _orgs.AddBillingEventAsync(orgId, addon.ProductKey, "credits.granted", null,
                new { grantId = grant.Id, addon = addon.Code, quantity, tokens, budget, grant.ExpiresAt }, "stripe", null, null, ct);
            EntitlementService.Invalidate(orgId);
            BillingMetrics.CreditsGranted(addon.ProductKey, tokens);
        }
        return grant;
    }

    /// <summary>Administrative grant (goodwill, migration, correction). Audited.</summary>
    public async Task<CreditGrantRow?> GrantAdjustmentAsync(Guid orgId, string product, string creditType, long amount, decimal costBudgetUsd,
        DateTimeOffset? expiresAt, string reason, string actor, string idempotencyKey, CancellationToken ct)
    {
        if (amount <= 0) throw BillingException.BadRequest("Amount must be greater than zero.");
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required.");
        var now = _clock.GetUtcNow();
        var grant = await InsertGrantAsync(orgId, product, creditType, "adjustment", null, null, null, amount, Math.Max(0, costBudgetUsd), now,
            expiresAt ?? now.AddMonths(_options.PurchasedCreditValidityMonths), idempotencyKey, new { reason, actor }, ct);
        if (grant is not null)
        {
            await _orgs.AddAuditAsync(orgId, "billing.credits_granted", "credit_grant", grant.Id, actor, new { product, creditType, amount, costBudgetUsd, expiresAt, reason }, ct);
            EntitlementService.Invalidate(orgId);
        }
        return grant;
    }

    private async Task<CreditGrantRow?> InsertGrantAsync(Guid orgId, string product, string creditType, string source, Guid? addonId, string? checkoutSessionId,
        string? paymentIntentId, long amount, decimal budget, DateTimeOffset grantedAt, DateTimeOffset? expiresAt, string idempotencyKey, object metadata, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        try
        {
            var id = Guid.NewGuid();
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO credit_grants (id, org_id, product_key, credit_type, source, addon_id, checkout_session_id, stripe_payment_intent_id,
                    original_amount, remaining_amount, reserved_amount, cost_budget_usd, cost_remaining_usd, cost_reserved_usd, status, granted_at, expires_at,
                    idempotency_key, created_at, updated_at)
                VALUES (@Id, @OrgId, @Product, @Type, @Source, @AddonId, @Checkout, @PI, @Amount, @Amount, 0, @Budget, @Budget, 0, 'active', @GrantedAt, @ExpiresAt,
                    @Key, SYSUTCDATETIME(), SYSUTCDATETIME())",
                new
                {
                    Id = id, OrgId = orgId, Product = product, Type = creditType, Source = source, AddonId = addonId, Checkout = checkoutSessionId,
                    PI = paymentIntentId, Amount = amount, Budget = budget, GrantedAt = grantedAt, ExpiresAt = expiresAt, Key = idempotencyKey
                }, tx, cancellationToken: ct));
            await AddTransactionAsync(c, tx, orgId, product, id, "grant", amount, budget, source, checkoutSessionId ?? paymentIntentId, $"grant:{idempotencyKey}", metadata, ct);
            var row = await c.QueryFirstAsync<CreditGrantRow>(new CommandDefinition(GrantSelect + " WHERE id = @Id", new { Id = id }, tx, cancellationToken: ct));
            tx.Commit();
            return row;
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            tx.Rollback();
            return null; // already granted for this key
        }
    }

    /// <summary>
    /// Refund: revokes the refunded share of the grant's ORIGINAL amount that is still unused. Tokens already consumed cannot be taken
    /// back; the unrecoverable part is recorded for finance. Idempotent per refund id.
    /// </summary>
    public async Task<int> RevokeForRefundAsync(string paymentIntentId, long amountRefundedMinor, long amountPaidMinor, string refundRef, CancellationToken ct)
    {
        if (amountPaidMinor <= 0) return 0;
        var fraction = Math.Min(1m, amountRefundedMinor / (decimal)amountPaidMinor);
        return await RevokeAsync(paymentIntentId, fraction, "refund_revoke", fraction >= 1m ? "revoked" : null, $"refund:{refundRef}", ct);
    }

    /// <summary>Dispute opened: credits are frozen (status 'disputed', not consumable). Lost: remaining revoked. Won: restored.</summary>
    public async Task<int> HandleDisputeAsync(string paymentIntentId, string disputeStatus, string disputeId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var grants = (await c.QueryAsync<CreditGrantRow>(new CommandDefinition(GrantSelect + " WHERE stripe_payment_intent_id = @PI",
            new { PI = paymentIntentId }, cancellationToken: ct))).ToList();
        var changed = 0;
        foreach (var g in grants)
        {
            string? newStatus = disputeStatus switch
            {
                "won" or "warning_closed" => g.Status == "disputed" ? (g.ExpiresAt is { } e && e <= _clock.GetUtcNow() ? "expired" : g.RemainingAmount == 0 ? "exhausted" : "active") : null,
                "lost" => null,
                _ => g.Status == "active" ? "disputed" : null,
            };
            if (disputeStatus == "lost")
            {
                changed += await RevokeAsync(paymentIntentId, 1m, "dispute_revoke", "revoked", $"dispute:{disputeId}:lost", ct);
                break;
            }
            if (newStatus is null) continue;
            var n = await c.ExecuteAsync(new CommandDefinition("UPDATE credit_grants SET status = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id AND status = @Old",
                new { Id = g.Id, S = newStatus, Old = g.Status }, cancellationToken: ct));
            if (n > 0)
            {
                changed++;
                await _orgs.AddBillingEventAsync(g.OrgId, g.ProductKey, newStatus == "disputed" ? "credits.frozen" : "credits.restored", null,
                    new { grantId = g.Id, disputeId, disputeStatus }, "stripe", null, null, ct);
                EntitlementService.Invalidate(g.OrgId);
            }
        }
        return changed;
    }

    private async Task<int> RevokeAsync(string paymentIntentId, decimal fraction, string txType, string? finalStatus, string idemPrefix, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        var grants = (await c.QueryAsync<CreditGrantRow>(new CommandDefinition(
            GrantSelect.Replace("FROM credit_grants", "FROM credit_grants WITH (UPDLOCK, ROWLOCK)") + " WHERE stripe_payment_intent_id = @PI",
            new { PI = paymentIntentId }, tx, cancellationToken: ct))).ToList();
        var changed = 0;
        foreach (var g in grants)
        {
            var key = $"{idemPrefix}:{g.Id}";
            var done = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(1) FROM credit_transactions WHERE idempotency_key = @K",
                new { K = key }, tx, cancellationToken: ct));
            if (done > 0) continue;
            var alreadyRevoked = -await c.ExecuteScalarAsync<long>(new CommandDefinition(@"
                SELECT ISNULL(SUM(amount), 0) FROM credit_transactions WHERE grant_id = @Id AND type IN ('refund_revoke', 'dispute_revoke')",
                new { Id = g.Id }, tx, cancellationToken: ct));
            var target = (long)Math.Ceiling(g.OriginalAmount * fraction) - alreadyRevoked;
            var revocable = Math.Max(0, g.RemainingAmount - g.ReservedAmount);
            var revoke = Math.Clamp(target, 0, revocable);
            var costRevoke = g.OriginalAmount == 0 ? 0m : Math.Min(g.CostRemainingUsd - g.CostReservedUsd, Math.Round(g.CostBudgetUsd * revoke / g.OriginalAmount, 8));
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE credit_grants SET remaining_amount = remaining_amount - @R, cost_remaining_usd = cost_remaining_usd - @C,
                    status = COALESCE(@Final, CASE WHEN remaining_amount - @R = 0 THEN 'exhausted' ELSE status END), updated_at = SYSUTCDATETIME()
                WHERE id = @Id", new { Id = g.Id, R = revoke, C = Math.Max(0, costRevoke), Final = finalStatus }, tx, cancellationToken: ct));
            await AddTransactionAsync(c, tx, g.OrgId, g.ProductKey, g.Id, txType, -revoke, -Math.Max(0, costRevoke), "stripe", paymentIntentId, key,
                new { fraction, target, revoked = revoke, unrecoverable = Math.Max(0, target - revoke) }, ct);
            if (target > revoke)
                _logger.LogWarning("Credit grant {GrantId}: {Unrecoverable} refunded/disputed tokens were already consumed and cannot be revoked", g.Id, target - revoke);
            changed++;
            EntitlementService.Invalidate(g.OrgId);
        }
        tx.Commit();
        foreach (var g in grants)
            await _orgs.AddBillingEventAsync(g.OrgId, g.ProductKey, $"credits.{txType}", null, new { grantId = g.Id, paymentIntentId, fraction }, "stripe", null, null, ct);
        return changed;
    }

    /// <summary>Marks expired grants and writes the expired balance to the ledger. Grants with active reservations wait for them to settle.</summary>
    public async Task<int> ExpireDueGrantsAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var due = (await c.QueryAsync<CreditGrantRow>(new CommandDefinition(GrantSelect +
            " WHERE status IN ('active', 'disputed') AND expires_at IS NOT NULL AND expires_at <= SYSUTCDATETIME() AND reserved_amount = 0",
            cancellationToken: ct))).ToList();
        var n = 0;
        foreach (var g in due)
        {
            await c.OpenAsync(ct).ConfigureAwait(false);
            using var tx = c.BeginTransaction();
            var updated = await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE credit_grants SET status = 'expired', remaining_amount = 0, cost_remaining_usd = 0, updated_at = SYSUTCDATETIME()
                WHERE id = @Id AND status IN ('active', 'disputed') AND reserved_amount = 0", new { Id = g.Id }, tx, cancellationToken: ct));
            if (updated > 0)
            {
                await AddTransactionAsync(c, tx, g.OrgId, g.ProductKey, g.Id, "expire", -g.RemainingAmount, -g.CostRemainingUsd, "system", null, $"expire:{g.Id}", null, ct);
                n++;
            }
            tx.Commit();
            c.Close();
            EntitlementService.Invalidate(g.OrgId);
        }
        return n;
    }

    public async Task<List<object>> ListTransactionsAsync(Guid orgId, string product, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT TOP (@Take) id, grant_id AS grantId, type, amount, cost_usd AS costUsd, reference_type AS referenceType, reference_id AS referenceId, created_at AS createdAt
            FROM credit_transactions WHERE org_id = @OrgId AND product_key = @Product ORDER BY created_at DESC",
            new { OrgId = orgId, Product = product, Take = take }, cancellationToken: ct))).Cast<object>().ToList();
    }

    private static Task AddTransactionAsync(SqlConnection c, IDbTransaction tx, Guid orgId, string product, Guid? grantId, string type, long amount, decimal? cost,
        string? refType, string? refId, string? idempotencyKey, object? metadata, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO credit_transactions (id, org_id, product_key, grant_id, type, amount, cost_usd, reference_type, reference_id, idempotency_key, metadata_json, created_at)
            VALUES (NEWID(), @OrgId, @Product, @GrantId, @Type, @Amount, @Cost, @RefType, @RefId, @Key, @Meta, SYSUTCDATETIME())",
            new
            {
                OrgId = orgId, Product = product, GrantId = grantId, Type = type, Amount = amount, Cost = cost, RefType = refType, RefId = refId,
                Key = idempotencyKey, Meta = metadata is null ? null : JsonSerializer.Serialize(metadata)
            }, tx, cancellationToken: ct));
}
