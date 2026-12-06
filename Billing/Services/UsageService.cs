using Dapper;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Data;

namespace NexaApi.Billing.Services;

public sealed record ReconciliationLine(string FeatureKey, DateTimeOffset PeriodStart, long CounterUsed, long LedgerUsed, long CounterReserved,
    long ActiveReserved, bool Fixed);

/// <summary>Consumption metering (reserve → commit/release, direct usage) and capacity reporting for any product feature.</summary>
public class UsageService
{
    private readonly EntitlementService _entitlements;
    private readonly UsageLedger _ledger;
    private readonly OrgBillingRepository _orgs;
    private readonly IDbConnectionFactory _db;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;

    public UsageService(EntitlementService entitlements, UsageLedger ledger, OrgBillingRepository orgs, IDbConnectionFactory db,
        IOptions<BillingOptions> options, TimeProvider clock)
    {
        _entitlements = entitlements;
        _ledger = ledger;
        _orgs = orgs;
        _db = db;
        _options = options.Value;
        _clock = clock;
    }

    /// <summary>Builds the ledger scope for a consumption feature after the access / inclusion checks.</summary>
    public static LedgerScope BuildScope(BillingContext ctx, string shortKey, bool requireFullAccess = true)
    {
        var feature = ctx.Entitlements.Get(shortKey) ?? throw BillingException.NotFound($"Feature '{shortKey}' not found for product '{ctx.ProductCode}'.");
        if (feature.ValueType != FeatureValueType.Consumption)
            throw BillingException.BadRequest($"Feature '{shortKey}' is a {feature.ValueType} feature; only consumption features are metered.", "not_consumption_feature");
        if (ctx.Period is null || ctx.Access.Level == AccessLevel.None)
            throw new BillingException(402, ctx.Access.Reason is "organization_suspended" or "subscription_suspended" ? "access_suspended" : "no_access",
                "The organization has no active subscription for this product.", new { reason = ctx.Access.Reason });
        if (requireFullAccess && !ctx.Access.IsFull)
            throw new BillingException(402, "access_restricted", "Billing is restricted for this subscription; new usage is not allowed.",
                new { reason = ctx.Access.Reason, graceEndsAt = ctx.Access.GraceEndsAt });
        if (feature.RolloutStatus == RolloutStatus.Disabled)
            throw new BillingException(403, "feature_disabled", $"Feature '{shortKey}' is disabled.");

        var creditType = CreditTypes.ForFeature(shortKey, ctx.ProductCode);
        if (!feature.Enabled && creditType is null)
            throw new BillingException(403, "feature_not_included", $"Feature '{shortKey}' is not included in the current plan.");

        return new LedgerScope(ctx.Organization.Id, ctx.ProductCode, FeatureKeys.Full(ctx.ProductCode, shortKey), ctx.Period.Value,
            feature.Unlimited ? null : feature.Limit ?? 0m, creditType, TrackCost: false, CostBudget: null);
    }

    public DateTimeOffset ReservationExpiry(int? ttlSeconds)
    {
        var max = TimeSpan.FromMinutes(Math.Max(1, _options.MaxReservationTtlMinutes));
        var ttl = ttlSeconds is > 0 ? TimeSpan.FromSeconds(ttlSeconds.Value) : TimeSpan.FromMinutes(Math.Max(1, _options.ReservationTtlMinutes));
        return _clock.GetUtcNow().Add(ttl > max ? max : ttl);
    }

    public async Task<ReserveOutcome> ReserveAsync(Guid orgId, string product, string featureKey, long quantity, string idempotencyKey, int? ttlSeconds,
        string? correlationId, CancellationToken ct)
    {
        using var activity = BillingMetrics.Start("billing.usage.reserve", product, featureKey);
        RequireKey(idempotencyKey);
        var existing = await _ledger.GetReservationByKeyAsync(orgId, product, idempotencyKey, ct);
        if (existing is not null) return new ReserveOutcome(true, "replayed", existing, true);

        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var scope = BuildScope(ctx, featureKey);
        var outcome = await _ledger.ReserveAsync(scope, quantity, 0m, idempotencyKey, correlationId, ReservationExpiry(ttlSeconds), ct);
        if (outcome.Success) EntitlementService.Invalidate(orgId);
        BillingMetrics.Reservation(product, featureKey, outcome.Success ? (outcome.Replayed ? "replayed" : "reserved") : outcome.Reason);
        return outcome;
    }

    public async Task<ConsumeOutcome> CommitAsync(Guid orgId, string product, Guid reservationId, long actualQuantity, CancellationToken ct)
    {
        var reservation = await _ledger.GetReservationAsync(orgId, product, reservationId, ct) ?? throw BillingException.NotFound("Reservation not found.");
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var scope = BuildScope(ctx, FeatureKeys.Short(product, reservation.FeatureKey), requireFullAccess: false);
        var result = await _ledger.CommitAsync(scope, reservationId, actualQuantity, null, ct);
        EntitlementService.Invalidate(orgId);
        return result;
    }

    public async Task<ReservationRow> ReleaseAsync(Guid orgId, string product, Guid reservationId, CancellationToken ct)
    {
        var r = await _ledger.ReleaseAsync(orgId, product, reservationId, "released", ct);
        EntitlementService.Invalidate(orgId);
        return r;
    }

    /// <summary>Usage that already happened (no reservation): always recorded, overage is stored for review.</summary>
    public async Task<ConsumeOutcome> RecordAsync(Guid orgId, string product, string featureKey, long quantity, string idempotencyKey, string? source,
        DateTimeOffset? occurredAt, string? correlationId, CancellationToken ct)
    {
        RequireKey(idempotencyKey);
        if (quantity <= 0) throw BillingException.BadRequest("Quantity must be greater than zero.");
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var scope = BuildScope(ctx, featureKey, requireFullAccess: false);
        var result = await _ledger.RecordAsync(scope, quantity, 0m, idempotencyKey, source ?? "direct", correlationId, occurredAt ?? _clock.GetUtcNow(), null, ct);
        EntitlementService.Invalidate(orgId);
        return result;
    }

    /// <summary>Products own their resources; they report the current quantity of capacity features (users, active jobs, storage...).</summary>
    public async Task ReportCapacityAsync(Guid orgId, string product, string featureKey, long quantity, DateTimeOffset? reportedAt, string? source, CancellationToken ct)
    {
        if (quantity < 0) throw BillingException.BadRequest("Quantity cannot be negative.");
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var feature = ctx.Entitlements.Get(featureKey) ?? throw BillingException.NotFound($"Feature '{featureKey}' not found.");
        if (feature.ValueType != FeatureValueType.Capacity) throw BillingException.BadRequest($"Feature '{featureKey}' is not a capacity feature.", "not_capacity_feature");
        await _orgs.UpsertCapacitySnapshotAsync(orgId, ctx.ProductCode, FeatureKeys.Full(ctx.ProductCode, featureKey), quantity, reportedAt ?? _clock.GetUtcNow(), source, ct);
        EntitlementService.Invalidate(orgId);
    }

    public async Task AdjustAsync(Guid orgId, string product, string featureKey, long delta, string reason, string actor, string idempotencyKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required for usage adjustments.");
        RequireKey(idempotencyKey);
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var scope = BuildScope(ctx, featureKey, requireFullAccess: false);
        await _ledger.AdjustAsync(scope, delta, reason, actor, idempotencyKey, ct);
        await _orgs.AddAuditAsync(orgId, "billing.usage_adjusted", "usage_counter", null, actor, new { product, featureKey, delta, reason }, ct);
        EntitlementService.Invalidate(orgId);
    }

    /// <summary>
    /// Compares period counters with the immutable usage ledger and the active reservations.
    /// Counter "used" must equal the included + overage portion of every committed/direct event plus adjustments;
    /// "reserved" must equal the included portion of active reservations. With <paramref name="fix"/> the counters are corrected.
    /// </summary>
    public async Task<List<ReconciliationLine>> ReconcileAsync(Guid orgId, string product, bool fix, string actor, CancellationToken ct)
    {
        const string sql = @"
            SELECT c.feature_key AS FeatureKey, c.period_start AS PeriodStart, c.used AS CounterUsed,
                   CAST(ISNULL((SELECT SUM(CASE WHEN e.source = 'adjustment' THEN e.quantity
                                            ELSE ISNULL(TRY_CAST(JSON_VALUE(e.metadata_json, '$.FromIncluded') AS BIGINT), 0)
                                               + ISNULL(TRY_CAST(JSON_VALUE(e.metadata_json, '$.Overage') AS BIGINT), 0) END)
                           FROM usage_events e
                           WHERE e.org_id = c.org_id AND e.product_key = c.product_key AND e.feature_key = c.feature_key
                             AND e.period_start = c.period_start), 0) AS BIGINT) AS LedgerUsed,
                   c.reserved AS CounterReserved,
                   CAST(ISNULL((SELECT SUM(r.from_included) FROM usage_reservations r
                           WHERE r.org_id = c.org_id AND r.product_key = c.product_key AND r.feature_key = c.feature_key
                             AND r.period_start = c.period_start AND r.status = 'active'), 0) AS BIGINT) AS ActiveReserved,
                   CAST(0 AS BIT) AS Fixed
            FROM usage_counters c WHERE c.org_id = @OrgId AND c.product_key = @Product
            ORDER BY c.period_start DESC, c.feature_key";
        using var c = _db.CreateConnection();
        var rows = (await c.QueryAsync<ReconciliationLine>(new CommandDefinition(sql, new { OrgId = orgId, Product = product }, cancellationToken: ct))).ToList();
        var result = new List<ReconciliationLine>();
        foreach (var r in rows)
        {
            var drift = r.CounterUsed != Math.Max(0, r.LedgerUsed) || r.CounterReserved != r.ActiveReserved;
            if (drift && fix)
            {
                await c.ExecuteAsync(new CommandDefinition(@"
                    UPDATE usage_counters SET used = @Used, reserved = @Reserved, updated_at = SYSUTCDATETIME()
                    WHERE org_id = @OrgId AND product_key = @Product AND feature_key = @Feature AND period_start = @Start",
                    new { Used = Math.Max(0, r.LedgerUsed), Reserved = r.ActiveReserved, OrgId = orgId, Product = product, Feature = r.FeatureKey, Start = r.PeriodStart },
                    cancellationToken: ct));
                await _orgs.AddAuditAsync(orgId, "billing.usage_reconciled", "usage_counter", null, actor,
                    new { product, r.FeatureKey, r.PeriodStart, r.CounterUsed, r.LedgerUsed, r.CounterReserved, r.ActiveReserved }, ct);
            }
            if (drift)
            {
                result.Add(r with { Fixed = fix });
                BillingMetrics.ReconciliationDiscrepancy(product, r.FeatureKey);
            }
        }
        if (fix && result.Count > 0) EntitlementService.Invalidate(orgId);
        return result;
    }

    private static void RequireKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) throw BillingException.BadRequest("An Idempotency-Key (1-200 chars) is required.", "idempotency_key_required");
    }
}
