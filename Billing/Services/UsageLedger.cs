using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Data;
using System.Data;
using System.Text.Json;

namespace NexaApi.Billing.Services;

/// <summary>What a reservation / consumption is measured against.</summary>
public sealed record LedgerScope(
    Guid OrgId,
    string ProductKey,
    string FeatureKey,          // full key, e.g. nexthire.ai.tokens.monthly
    UsagePeriod Period,
    decimal? IncludedLimit,     // null = unlimited allowance
    string? CreditType,         // purchased credits that can cover the overflow (null = none)
    bool TrackCost,             // AI: also reserve / consume internal cost budget
    decimal? CostBudget);       // null = unlimited budget (only when TrackCost)

public sealed record CreditAllocation(Guid GrantId, long Tokens, decimal Cost);

public sealed record ReserveOutcome(bool Success, string Reason, ReservationRow? Reservation, bool Replayed, long AvailableIncluded = 0, long AvailableCredits = 0);

public sealed record ConsumeOutcome(
    Guid? ReservationId,
    long Quantity,
    long FromIncluded,
    long FromCredits,
    long Overage,
    decimal Cost,
    decimal CostFromBudget,
    decimal CostFromCredits,
    decimal CostOverage,
    bool Replayed);

/// <summary>
/// Atomic quota ledger on SQL Server. Every operation runs in one transaction and locks the rows it reads
/// (UPDLOCK on the period counter, the credit grants and the cost counter), so concurrent reservations for
/// the same organization are serialized and can never exceed included allowance + purchased credits + budget.
///
/// Consumption order: included monthly allowance first, then purchased credits (earliest expiry first).
/// Committing more than reserved is recorded (never lost) — whatever cannot be covered is stored as overage.
/// </summary>
public class UsageLedger
{
    private readonly IDbConnectionFactory _db;

    public UsageLedger(IDbConnectionFactory db) => _db = db;

    // ================================================================== reserve
    public async Task<ReserveOutcome> ReserveAsync(LedgerScope scope, long quantity, decimal cost, string idempotencyKey, string? correlationId,
        DateTimeOffset expiresAt, CancellationToken ct)
    {
        if (quantity <= 0) throw BillingException.BadRequest("Quantity must be greater than zero.");
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            var existing = await GetReservationByKeyAsync(c, tx, scope.OrgId, scope.ProductKey, idempotencyKey, ct);
            if (existing is not null)
            {
                tx.Commit();
                return new ReserveOutcome(true, "replayed", existing, true);
            }

            var counter = await LockCounterAsync(c, tx, scope, ct);
            var availableIncluded = scope.IncludedLimit is null ? long.MaxValue : Math.Max(0L, (long)scope.IncludedLimit.Value - counter.Used - counter.Reserved);
            var fromIncluded = Math.Min(quantity, availableIncluded);
            var remainder = quantity - fromIncluded;

            var allocations = new List<CreditAllocation>();
            List<CreditGrantRow> grants = new();
            if (remainder > 0 || (scope.TrackCost && cost > 0))
                grants = scope.CreditType is null ? new() : await LockGrantsAsync(c, tx, scope, ct);

            if (remainder > 0)
            {
                var availableCredits = grants.Sum(g => g.RemainingAmount - g.ReservedAmount);
                if (scope.CreditType is null || availableCredits < remainder)
                {
                    tx.Rollback();
                    return new ReserveOutcome(false, scope.CreditType is null ? "limit_exceeded" : "insufficient_balance", null, false,
                        availableIncluded == long.MaxValue ? 0 : availableIncluded, availableCredits);
                }
                foreach (var g in grants)
                {
                    if (remainder == 0) break;
                    var take = Math.Min(remainder, g.RemainingAmount - g.ReservedAmount);
                    if (take <= 0) continue;
                    allocations.Add(new CreditAllocation(g.Id, take, 0m));
                    remainder -= take;
                }
            }

            // Internal cost budget (AI): monthly budget first, then the budget extension bought with credits.
            decimal costFromIncluded = 0m;
            if (scope.TrackCost && cost > 0)
            {
                var costCounter = await LockCostCounterAsync(c, tx, scope, ct);
                var availableBudget = scope.CostBudget is null ? decimal.MaxValue : Math.Max(0m, scope.CostBudget.Value - costCounter.Used - costCounter.Reserved);
                costFromIncluded = Math.Min(cost, availableBudget);
                var costRemainder = cost - costFromIncluded;
                if (costRemainder > 0)
                {
                    var availableCostCredits = grants.Sum(g => g.CostRemainingUsd - g.CostReservedUsd);
                    if (availableCostCredits < costRemainder)
                    {
                        tx.Rollback();
                        return new ReserveOutcome(false, "ai_budget_exceeded", null, false);
                    }
                    foreach (var g in grants)
                    {
                        if (costRemainder <= 0) break;
                        var take = Math.Min(costRemainder, g.CostRemainingUsd - g.CostReservedUsd);
                        if (take <= 0) continue;
                        var idx = allocations.FindIndex(a => a.GrantId == g.Id);
                        if (idx >= 0) allocations[idx] = allocations[idx] with { Cost = allocations[idx].Cost + take };
                        else allocations.Add(new CreditAllocation(g.Id, 0, take));
                        costRemainder -= take;
                    }
                }
                await c.ExecuteAsync(new CommandDefinition("UPDATE ai_cost_counters SET cost_reserved = cost_reserved + @Cost, updated_at = SYSUTCDATETIME() WHERE id = @Id",
                    new { Id = costCounter.Id, Cost = costFromIncluded }, tx, cancellationToken: ct));
            }

            await c.ExecuteAsync(new CommandDefinition("UPDATE usage_counters SET reserved = reserved + @Q, updated_at = SYSUTCDATETIME() WHERE id = @Id",
                new { Id = counter.Id, Q = fromIncluded }, tx, cancellationToken: ct));
            foreach (var a in allocations)
                await c.ExecuteAsync(new CommandDefinition(@"
                    UPDATE credit_grants SET reserved_amount = reserved_amount + @T, cost_reserved_usd = cost_reserved_usd + @C, updated_at = SYSUTCDATETIME()
                    WHERE id = @Id", new { Id = a.GrantId, T = a.Tokens, C = a.Cost }, tx, cancellationToken: ct));

            var id = Guid.NewGuid();
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO usage_reservations (id, org_id, product_key, feature_key, period_start, quantity, from_included, from_credits,
                    credit_allocations_json, cost_reserved_usd, cost_from_included_usd, status, idempotency_key, correlation_id, expires_at, created_at)
                VALUES (@Id, @OrgId, @Product, @Feature, @Period, @Q, @Incl, @Cred, @Alloc, @Cost, @CostIncl, 'active', @Key, @Corr, @Expires, SYSUTCDATETIME())",
                new
                {
                    Id = id, scope.OrgId, Product = scope.ProductKey, Feature = scope.FeatureKey, Period = scope.Period.Start, Q = quantity,
                    Incl = fromIncluded, Cred = allocations.Sum(a => a.Tokens), Alloc = JsonSerializer.Serialize(allocations),
                    Cost = scope.TrackCost ? cost : 0m, CostIncl = costFromIncluded, Key = idempotencyKey, Corr = correlationId, Expires = expiresAt
                }, tx, cancellationToken: ct));

            var row = await GetReservationAsync(c, tx, id, ct);
            tx.Commit();
            return new ReserveOutcome(true, "reserved", row, false);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            // A concurrent request with the same idempotency key won the race: return its reservation.
            SafeRollback(tx);
            using var c2 = _db.CreateConnection();
            await c2.OpenAsync(ct);
            var winner = await GetReservationByKeyAsync(c2, null, scope.OrgId, scope.ProductKey, idempotencyKey, ct);
            return new ReserveOutcome(winner is not null, "replayed", winner, true);
        }
        catch
        {
            SafeRollback(tx);
            throw;
        }
    }

    // ================================================================== commit / release
    public async Task<ConsumeOutcome> CommitAsync(LedgerScope scope, Guid reservationId, long actualQuantity, decimal? actualCost, CancellationToken ct)
    {
        if (actualQuantity < 0) throw BillingException.BadRequest("Actual quantity cannot be negative.");
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            var r = await LockReservationAsync(c, tx, scope.OrgId, scope.ProductKey, reservationId, ct)
                    ?? throw BillingException.NotFound("Reservation not found.");
            if (r.Status == "committed")
            {
                tx.Commit();
                return new ConsumeOutcome(r.Id, r.CommittedQuantity ?? 0, 0, 0, 0, r.CommittedCostUsd ?? 0, 0, 0, 0, true);
            }
            if (r.Status == "released") throw BillingException.Conflict("Reservation was released; record the usage as a new event.", "reservation_released");

            // The scope period is the reservation's period (usage is charged where it was reserved).
            scope = scope with { Period = new UsagePeriod(r.PeriodStart, scope.Period.End) };
            if (r.Status == "active") await ReleaseAmountsAsync(c, tx, scope, r, ct);

            var cost = actualCost ?? r.CostReservedUsd;
            var outcome = await ConsumeAsync(c, tx, scope, actualQuantity, cost, ct);
            await InsertUsageEventAsync(c, tx, scope, actualQuantity, "reservation_commit", r.Id, $"commit:{r.Id}", r.CorrelationId, null, null,
                new { outcome.FromIncluded, outcome.FromCredits, outcome.Overage, cost, wasExpired = r.Status == "expired" }, DateTimeOffset.UtcNow, ct);
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE usage_reservations SET status = 'committed', committed_quantity = @Q, committed_cost_usd = @Cost, settled_at = SYSUTCDATETIME()
                WHERE id = @Id", new { Id = r.Id, Q = actualQuantity, Cost = cost }, tx, cancellationToken: ct));
            tx.Commit();
            return outcome with { ReservationId = r.Id };
        }
        catch
        {
            SafeRollback(tx);
            throw;
        }
    }

    /// <summary>Releases an active reservation (status 'released', or 'expired' when called by the sweeper).</summary>
    public async Task<ReservationRow> ReleaseAsync(Guid orgId, string productKey, Guid reservationId, string finalStatus, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            var r = await LockReservationAsync(c, tx, orgId, productKey, reservationId, ct) ?? throw BillingException.NotFound("Reservation not found.");
            if (r.Status == "active")
            {
                var scope = new LedgerScope(orgId, productKey, r.FeatureKey, new UsagePeriod(r.PeriodStart, r.PeriodStart), null, null, r.CostReservedUsd > 0, null);
                await ReleaseAmountsAsync(c, tx, scope, r, ct);
                await c.ExecuteAsync(new CommandDefinition("UPDATE usage_reservations SET status = @S, settled_at = SYSUTCDATETIME() WHERE id = @Id",
                    new { Id = r.Id, S = finalStatus }, tx, cancellationToken: ct));
                r.Status = finalStatus;
            }
            tx.Commit();
            return r;
        }
        catch
        {
            SafeRollback(tx);
            throw;
        }
    }

    public async Task<List<(Guid Id, Guid OrgId, string ProductKey)>> ListExpiredReservationsAsync(DateTimeOffset now, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<(Guid, Guid, string)>(new CommandDefinition(
            "SELECT TOP (@Take) id, org_id, product_key FROM usage_reservations WHERE status = 'active' AND expires_at < @Now ORDER BY expires_at",
            new { Take = take, Now = now }, cancellationToken: ct))).ToList();
    }

    // ================================================================== direct usage & adjustments
    /// <summary>Records usage that already happened (no reservation). Idempotent on the key; never blocked by limits.</summary>
    public async Task<ConsumeOutcome> RecordAsync(LedgerScope scope, long quantity, decimal cost, string idempotencyKey, string source,
        string? correlationId, DateTimeOffset occurredAt, object? metadata, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            if (await UsageEventExistsAsync(c, tx, scope, idempotencyKey, ct))
            {
                tx.Commit();
                return new ConsumeOutcome(null, quantity, 0, 0, 0, cost, 0, 0, 0, true);
            }
            var outcome = await ConsumeAsync(c, tx, scope, quantity, cost, ct);
            await InsertUsageEventAsync(c, tx, scope, quantity, source, null, idempotencyKey, correlationId, null, null,
                new { outcome.FromIncluded, outcome.FromCredits, outcome.Overage, cost, extra = metadata }, occurredAt, ct);
            tx.Commit();
            return outcome;
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            SafeRollback(tx);
            return new ConsumeOutcome(null, quantity, 0, 0, 0, cost, 0, 0, 0, true);
        }
        catch
        {
            SafeRollback(tx);
            throw;
        }
    }

    /// <summary>Audited correction of the included-usage counter (positive or negative), e.g. after reconciliation.</summary>
    public async Task AdjustAsync(LedgerScope scope, long delta, string reason, string actor, string idempotencyKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            if (await UsageEventExistsAsync(c, tx, scope, idempotencyKey, ct)) { tx.Commit(); return; }
            var counter = await LockCounterAsync(c, tx, scope, ct);
            await c.ExecuteAsync(new CommandDefinition(
                "UPDATE usage_counters SET used = CASE WHEN used + @D < 0 THEN 0 ELSE used + @D END, updated_at = SYSUTCDATETIME() WHERE id = @Id",
                new { Id = counter.Id, D = delta }, tx, cancellationToken: ct));
            await InsertUsageEventAsync(c, tx, scope, delta, "adjustment", null, idempotencyKey, null, reason, actor, new { previousUsed = counter.Used },
                DateTimeOffset.UtcNow, ct);
            tx.Commit();
        }
        catch
        {
            SafeRollback(tx);
            throw;
        }
    }

    // ================================================================== reads
    public async Task<List<UsageCounterRow>> GetCountersAsync(Guid orgId, string productKey, DateTimeOffset periodStart, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<UsageCounterRow>(new CommandDefinition(@"
            SELECT id AS Id, feature_key AS FeatureKey, period_start AS PeriodStart, period_end AS PeriodEnd, used AS Used, reserved AS Reserved
            FROM usage_counters WHERE org_id = @OrgId AND product_key = @Product AND period_start = @Start",
            new { OrgId = orgId, Product = productKey, Start = periodStart }, cancellationToken: ct))).ToList();
    }

    public async Task<(decimal Used, decimal Reserved)> GetCostCounterAsync(Guid orgId, string productKey, DateTimeOffset periodStart, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var row = await c.QueryFirstOrDefaultAsync<(decimal, decimal)?>(new CommandDefinition(
            "SELECT cost_used, cost_reserved FROM ai_cost_counters WHERE org_id = @OrgId AND product_key = @Product AND period_start = @Start",
            new { OrgId = orgId, Product = productKey, Start = periodStart }, cancellationToken: ct));
        return row ?? (0m, 0m);
    }

    public async Task<List<UsageCounterRow>> GetCounterHistoryAsync(Guid orgId, string productKey, int periods, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<UsageCounterRow>(new CommandDefinition(@"
            SELECT id AS Id, feature_key AS FeatureKey, period_start AS PeriodStart, period_end AS PeriodEnd, used AS Used, reserved AS Reserved
            FROM usage_counters
            WHERE org_id = @OrgId AND product_key = @Product
              AND period_start IN (SELECT DISTINCT TOP (@Periods) period_start FROM usage_counters WHERE org_id = @OrgId AND product_key = @Product ORDER BY period_start DESC)
            ORDER BY period_start DESC, feature_key", new { OrgId = orgId, Product = productKey, Periods = periods }, cancellationToken: ct))).ToList();
    }

    public async Task<List<UsageEventRow>> ListEventsAsync(Guid orgId, string productKey, string? featureKey, DateTimeOffset? from, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<UsageEventRow>(new CommandDefinition(@"
            SELECT TOP (@Take) id AS Id, feature_key AS FeatureKey, quantity AS Quantity, source AS Source, period_start AS PeriodStart,
                   reservation_id AS ReservationId, reason AS Reason, occurred_at AS OccurredAt
            FROM usage_events
            WHERE org_id = @OrgId AND product_key = @Product AND (@Feature IS NULL OR feature_key = @Feature) AND (@From IS NULL OR occurred_at >= @From)
            ORDER BY occurred_at DESC", new { OrgId = orgId, Product = productKey, Feature = featureKey, From = from, Take = take }, cancellationToken: ct))).ToList();
    }

    public async Task<ReservationRow?> GetReservationAsync(Guid orgId, string productKey, Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        var r = await GetReservationAsync(c, null, id, ct);
        return r is not null && r.OrgId == orgId && r.ProductKey == productKey ? r : null;
    }

    public async Task<ReservationRow?> GetReservationByKeyAsync(Guid orgId, string productKey, string idempotencyKey, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        return await GetReservationByKeyAsync(c, null, orgId, productKey, idempotencyKey, ct);
    }

    // ================================================================== internals
    private async Task<ConsumeOutcome> ConsumeAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, long quantity, decimal cost, CancellationToken ct)
    {
        var counter = await LockCounterAsync(c, tx, scope, ct);
        var headroom = scope.IncludedLimit is null ? long.MaxValue : Math.Max(0L, (long)scope.IncludedLimit.Value - counter.Used - counter.Reserved);
        var fromIncluded = Math.Min(quantity, headroom);
        var remainder = quantity - fromIncluded;

        var grants = scope.CreditType is null ? new List<CreditGrantRow>() : await LockGrantsAsync(c, tx, scope, ct);
        long fromCredits = 0;
        var consumedPerGrant = new Dictionary<Guid, (long Tokens, decimal Cost)>();
        foreach (var g in grants)
        {
            if (remainder == 0) break;
            var take = Math.Min(remainder, g.RemainingAmount - g.ReservedAmount);
            if (take <= 0) continue;
            consumedPerGrant[g.Id] = (take, 0m);
            remainder -= take;
            fromCredits += take;
        }
        var overage = remainder;

        decimal costFromBudget = 0m, costFromCredits = 0m, costOverage = 0m;
        if (scope.TrackCost && cost > 0)
        {
            var cc = await LockCostCounterAsync(c, tx, scope, ct);
            var budgetHeadroom = scope.CostBudget is null ? decimal.MaxValue : Math.Max(0m, scope.CostBudget.Value - cc.Used - cc.Reserved);
            costFromBudget = Math.Min(cost, budgetHeadroom);
            var costRemainder = cost - costFromBudget;
            foreach (var g in grants)
            {
                if (costRemainder <= 0) break;
                var take = Math.Min(costRemainder, g.CostRemainingUsd - g.CostReservedUsd);
                if (take <= 0) continue;
                consumedPerGrant[g.Id] = consumedPerGrant.TryGetValue(g.Id, out var prev) ? (prev.Tokens, prev.Cost + take) : (0, take);
                costRemainder -= take;
                costFromCredits += take;
            }
            costOverage = costRemainder;
            // Overage cost is still recorded against the monthly budget counter so spend is never hidden.
            await c.ExecuteAsync(new CommandDefinition("UPDATE ai_cost_counters SET cost_used = cost_used + @C, updated_at = SYSUTCDATETIME() WHERE id = @Id",
                new { Id = cc.Id, C = costFromBudget + costOverage }, tx, cancellationToken: ct));
        }

        await c.ExecuteAsync(new CommandDefinition("UPDATE usage_counters SET used = used + @Q, updated_at = SYSUTCDATETIME() WHERE id = @Id",
            new { Id = counter.Id, Q = fromIncluded + overage }, tx, cancellationToken: ct));

        foreach (var (grantId, consumed) in consumedPerGrant)
        {
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE credit_grants SET remaining_amount = remaining_amount - @T, cost_remaining_usd = cost_remaining_usd - @C,
                    status = CASE WHEN remaining_amount - @T = 0 THEN 'exhausted' ELSE status END, updated_at = SYSUTCDATETIME()
                WHERE id = @Id", new { Id = grantId, T = consumed.Tokens, C = consumed.Cost }, tx, cancellationToken: ct));
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO credit_transactions (id, org_id, product_key, grant_id, type, amount, cost_usd, reference_type, reference_id, created_at)
                VALUES (NEWID(), @OrgId, @Product, @GrantId, 'consume', @Amount, @Cost, 'usage', @Feature, SYSUTCDATETIME())",
                new { scope.OrgId, Product = scope.ProductKey, GrantId = grantId, Amount = -consumed.Tokens, Cost = -consumed.Cost, Feature = scope.FeatureKey },
                tx, cancellationToken: ct));
        }

        return new ConsumeOutcome(null, quantity, fromIncluded, fromCredits, overage, cost, costFromBudget, costFromCredits, costOverage, false);
    }

    private static async Task ReleaseAmountsAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, ReservationRow r, CancellationToken ct)
    {
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE usage_counters SET reserved = CASE WHEN reserved - @Q < 0 THEN 0 ELSE reserved - @Q END, updated_at = SYSUTCDATETIME()
            WHERE org_id = @OrgId AND product_key = @Product AND feature_key = @Feature AND period_start = @Start",
            new { r.OrgId, Product = r.ProductKey, Feature = r.FeatureKey, Start = r.PeriodStart, Q = r.FromIncluded }, tx, cancellationToken: ct));
        if (r.CostFromIncludedUsd > 0)
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE ai_cost_counters SET cost_reserved = CASE WHEN cost_reserved - @C < 0 THEN 0 ELSE cost_reserved - @C END, updated_at = SYSUTCDATETIME()
                WHERE org_id = @OrgId AND product_key = @Product AND period_start = @Start",
                new { r.OrgId, Product = r.ProductKey, Start = r.PeriodStart, C = r.CostFromIncludedUsd }, tx, cancellationToken: ct));
        var allocations = string.IsNullOrEmpty(r.CreditAllocationsJson)
            ? new List<CreditAllocation>()
            : JsonSerializer.Deserialize<List<CreditAllocation>>(r.CreditAllocationsJson) ?? new();
        foreach (var a in allocations)
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE credit_grants SET
                    reserved_amount = CASE WHEN reserved_amount - @T < 0 THEN 0 ELSE reserved_amount - @T END,
                    cost_reserved_usd = CASE WHEN cost_reserved_usd - @C < 0 THEN 0 ELSE cost_reserved_usd - @C END,
                    updated_at = SYSUTCDATETIME()
                WHERE id = @Id", new { Id = a.GrantId, T = a.Tokens, C = a.Cost }, tx, cancellationToken: ct));
    }

    private static async Task<UsageCounterRow> LockCounterAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, CancellationToken ct)
    {
        var p = new { scope.OrgId, Product = scope.ProductKey, Feature = scope.FeatureKey, Start = scope.Period.Start, End = scope.Period.End };
        await c.ExecuteAsync(new CommandDefinition(@"
            IF NOT EXISTS (SELECT 1 FROM usage_counters WITH (UPDLOCK, HOLDLOCK)
                           WHERE org_id = @OrgId AND product_key = @Product AND feature_key = @Feature AND period_start = @Start)
                INSERT INTO usage_counters (id, org_id, product_key, feature_key, period_start, period_end, used, reserved, updated_at)
                VALUES (NEWID(), @OrgId, @Product, @Feature, @Start, @End, 0, 0, SYSUTCDATETIME());", p, tx, cancellationToken: ct));
        return await c.QueryFirstAsync<UsageCounterRow>(new CommandDefinition(@"
            SELECT id AS Id, feature_key AS FeatureKey, period_start AS PeriodStart, period_end AS PeriodEnd, used AS Used, reserved AS Reserved
            FROM usage_counters WITH (UPDLOCK, ROWLOCK)
            WHERE org_id = @OrgId AND product_key = @Product AND feature_key = @Feature AND period_start = @Start", p, tx, cancellationToken: ct));
    }

    private sealed class CostCounter { public Guid Id { get; set; } public decimal Used { get; set; } public decimal Reserved { get; set; } }

    private static async Task<CostCounter> LockCostCounterAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, CancellationToken ct)
    {
        var p = new { scope.OrgId, Product = scope.ProductKey, Start = scope.Period.Start, End = scope.Period.End };
        await c.ExecuteAsync(new CommandDefinition(@"
            IF NOT EXISTS (SELECT 1 FROM ai_cost_counters WITH (UPDLOCK, HOLDLOCK) WHERE org_id = @OrgId AND product_key = @Product AND period_start = @Start)
                INSERT INTO ai_cost_counters (id, org_id, product_key, period_start, period_end, cost_used, cost_reserved, updated_at)
                VALUES (NEWID(), @OrgId, @Product, @Start, @End, 0, 0, SYSUTCDATETIME());", p, tx, cancellationToken: ct));
        return await c.QueryFirstAsync<CostCounter>(new CommandDefinition(@"
            SELECT id AS Id, cost_used AS Used, cost_reserved AS Reserved FROM ai_cost_counters WITH (UPDLOCK, ROWLOCK)
            WHERE org_id = @OrgId AND product_key = @Product AND period_start = @Start", p, tx, cancellationToken: ct));
    }

    private static async Task<List<CreditGrantRow>> LockGrantsAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, CancellationToken ct) =>
        (await c.QueryAsync<CreditGrantRow>(new CommandDefinition(@"
            SELECT id AS Id, org_id AS OrgId, product_key AS ProductKey, credit_type AS CreditType, source AS Source, addon_id AS AddonId,
                   original_amount AS OriginalAmount, remaining_amount AS RemainingAmount, reserved_amount AS ReservedAmount,
                   cost_budget_usd AS CostBudgetUsd, cost_remaining_usd AS CostRemainingUsd, cost_reserved_usd AS CostReservedUsd,
                   status AS Status, granted_at AS GrantedAt, expires_at AS ExpiresAt
            FROM credit_grants WITH (UPDLOCK, ROWLOCK)
            WHERE org_id = @OrgId AND product_key = @Product AND credit_type = @Type AND status = 'active'
              AND (expires_at IS NULL OR expires_at > SYSUTCDATETIME())
            ORDER BY CASE WHEN expires_at IS NULL THEN 1 ELSE 0 END, expires_at, granted_at",
            new { scope.OrgId, Product = scope.ProductKey, Type = scope.CreditType }, tx, cancellationToken: ct))).ToList();

    private const string ReservationSelect = @"
        SELECT id AS Id, org_id AS OrgId, product_key AS ProductKey, feature_key AS FeatureKey, period_start AS PeriodStart, quantity AS Quantity,
               from_included AS FromIncluded, from_credits AS FromCredits, credit_allocations_json AS CreditAllocationsJson,
               cost_reserved_usd AS CostReservedUsd, cost_from_included_usd AS CostFromIncludedUsd, committed_quantity AS CommittedQuantity,
               committed_cost_usd AS CommittedCostUsd, status AS Status, idempotency_key AS IdempotencyKey, correlation_id AS CorrelationId,
               expires_at AS ExpiresAt, created_at AS CreatedAt, settled_at AS SettledAt
        FROM usage_reservations";

    private static Task<ReservationRow?> GetReservationAsync(SqlConnection c, IDbTransaction? tx, Guid id, CancellationToken ct) =>
        c.QueryFirstOrDefaultAsync<ReservationRow>(new CommandDefinition(ReservationSelect + " WHERE id = @Id", new { Id = id }, tx, cancellationToken: ct));

    private static Task<ReservationRow?> GetReservationByKeyAsync(SqlConnection c, IDbTransaction? tx, Guid orgId, string product, string key, CancellationToken ct) =>
        c.QueryFirstOrDefaultAsync<ReservationRow>(new CommandDefinition(ReservationSelect + " WHERE org_id = @OrgId AND product_key = @Product AND idempotency_key = @Key",
            new { OrgId = orgId, Product = product, Key = key }, tx, cancellationToken: ct));

    private static Task<ReservationRow?> LockReservationAsync(SqlConnection c, IDbTransaction tx, Guid orgId, string product, Guid id, CancellationToken ct) =>
        c.QueryFirstOrDefaultAsync<ReservationRow>(new CommandDefinition(
            ReservationSelect.Replace("FROM usage_reservations", "FROM usage_reservations WITH (UPDLOCK, ROWLOCK)") +
            " WHERE id = @Id AND org_id = @OrgId AND product_key = @Product", new { Id = id, OrgId = orgId, Product = product }, tx, cancellationToken: ct));

    private static async Task<bool> UsageEventExistsAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, string key, CancellationToken ct) =>
        await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM usage_events WITH (UPDLOCK, HOLDLOCK) WHERE org_id = @OrgId AND product_key = @Product AND idempotency_key = @Key",
            new { scope.OrgId, Product = scope.ProductKey, Key = key }, tx, cancellationToken: ct)) > 0;

    private static Task InsertUsageEventAsync(SqlConnection c, IDbTransaction tx, LedgerScope scope, long quantity, string source, Guid? reservationId,
        string idempotencyKey, string? correlationId, string? reason, string? actor, object? metadata, DateTimeOffset occurredAt, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO usage_events (id, org_id, product_key, feature_key, quantity, source, period_start, reservation_id, idempotency_key,
                correlation_id, reason, actor, metadata_json, occurred_at, created_at)
            VALUES (NEWID(), @OrgId, @Product, @Feature, @Q, @Source, @Start, @ReservationId, @Key, @Corr, @Reason, @Actor, @Meta, @At, SYSUTCDATETIME())",
            new
            {
                scope.OrgId, Product = scope.ProductKey, Feature = scope.FeatureKey, Q = quantity, Source = source, Start = scope.Period.Start,
                ReservationId = reservationId, Key = idempotencyKey, Corr = correlationId, Reason = reason, Actor = actor,
                Meta = metadata is null ? null : JsonSerializer.Serialize(metadata), At = occurredAt
            }, tx, cancellationToken: ct));

    private static void SafeRollback(IDbTransaction tx)
    {
        try { tx.Rollback(); } catch { /* already completed */ }
    }
}
