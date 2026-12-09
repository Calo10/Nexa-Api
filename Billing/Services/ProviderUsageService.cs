using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Data;

namespace NexaApi.Billing.Services;

public sealed class ProviderPricingRow
{
    public Guid Id { get; set; }
    public string Provider { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Currency { get; set; } = "USD";
    public decimal UnitCost { get; set; }
    public DateTimeOffset EffectiveFrom { get; set; }
    public DateTimeOffset? EffectiveTo { get; set; }
    public string Source { get; set; } = "";
    public DateTimeOffset VerifiedAt { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ProviderUsageEventRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Status { get; set; } = "";
    public long UnitsReserved { get; set; }
    public long Units { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostReserved { get; set; }
    public decimal Cost { get; set; }
    public decimal CostOverBudget { get; set; }
    public DateTimeOffset PeriodStart { get; set; }
    public string? ExecutionId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record ProviderPricingInput(string Provider, string Operation, string Unit, decimal UnitCost, DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveTo, string Source, DateTimeOffset? VerifiedAt, string? Notes, string Currency = "USD");

public sealed record ProviderReserveResult(Guid ReservationId, string Provider, string Operation, string Unit, long Units, decimal UnitCost, decimal Cost, bool Replayed);

public sealed record ProviderSettleResult(Guid Id, string Status, long Units, decimal Cost, decimal CostOverBudget, bool Replayed);

public sealed record ProviderCostSummary(DateTimeOffset? PeriodStart, DateTimeOffset? PeriodEnd, decimal? Budget, decimal Used, decimal Reserved, long Units,
    List<ProviderCostLine> ByProvider);

public sealed record ProviderCostLine(string Provider, string Operation, long Units, decimal Cost, decimal CostOverBudget, int Events);

/// <summary>
/// Internal metering of paid external data providers (search APIs...), independent from AI tokens. Prices are versioned
/// (<c>provider_usage_pricing</c>) and never invented: a provider/operation without a verified price is refused
/// (<c>provider_pricing_missing</c>) so that Enforced products fail closed. Cost is reserved against the organization's internal
/// <c>{product}.data_providers.budget.monthly</c> (never shown to customers) before the provider is called, confirmed with the units
/// the provider actually billed, released when the call did not happen. Usage that already happened (retries, ObserveOnly) is always
/// recorded; cost above the budget is stored as <c>cost_over_budget</c>, never hidden. Idempotent by key.
/// </summary>
public class ProviderUsageService
{
    public const string BudgetFeature = "data_providers.budget.monthly";

    private readonly IDbConnectionFactory _db;
    private readonly EntitlementService _entitlements;
    private readonly OrgBillingRepository _orgs;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;

    public ProviderUsageService(IDbConnectionFactory db, EntitlementService entitlements, OrgBillingRepository orgs, IOptions<BillingOptions> options, TimeProvider clock)
    {
        _db = db;
        _entitlements = entitlements;
        _orgs = orgs;
        _options = options.Value;
        _clock = clock;
    }

    private const string PricingColumns = @"id AS Id, provider AS Provider, operation AS Operation, unit AS Unit, currency AS Currency, unit_cost AS UnitCost,
        effective_from AS EffectiveFrom, effective_to AS EffectiveTo, source AS Source, verified_at AS VerifiedAt, notes AS Notes,
        created_by AS CreatedBy, created_at AS CreatedAt";

    private const string EventColumns = @"id AS Id, org_id AS OrgId, product_key AS ProductKey, provider AS Provider, operation AS Operation, unit AS Unit,
        status AS Status, units_reserved AS UnitsReserved, units AS Units, unit_cost AS UnitCost, cost_reserved AS CostReserved, cost AS Cost,
        cost_over_budget AS CostOverBudget, period_start AS PeriodStart, execution_id AS ExecutionId, idempotency_key AS IdempotencyKey,
        expires_at AS ExpiresAt, created_at AS CreatedAt";

    public static string Normalize(string value) => (value ?? "").Trim().ToLowerInvariant();

    // ------------------------------------------------------------------ pricing
    public async Task<ProviderPricingRow?> GetEffectivePricingAsync(string provider, string operation, DateTimeOffset at, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<ProviderPricingRow>(new CommandDefinition($@"
            SELECT TOP 1 {PricingColumns} FROM provider_usage_pricing
            WHERE provider = @P AND operation = @O AND effective_from <= @At AND (effective_to IS NULL OR effective_to > @At)
            ORDER BY effective_from DESC", new { P = Normalize(provider), O = Normalize(operation), At = at }, cancellationToken: ct));
    }

    public async Task<List<ProviderPricingRow>> ListPricingAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<ProviderPricingRow>(new CommandDefinition(
            $"SELECT {PricingColumns} FROM provider_usage_pricing ORDER BY provider, operation, effective_from DESC", cancellationToken: ct))).ToList();
    }

    /// <summary>New price version (history kept): the current open version of the same provider/operation ends where the new one starts.</summary>
    public async Task<ProviderPricingRow> AddPricingAsync(ProviderPricingInput body, string actor, CancellationToken ct)
    {
        var provider = Normalize(body.Provider);
        var operation = Normalize(body.Operation);
        if (provider.Length is 0 or > 50 || operation.Length is 0 or > 50) throw BillingException.BadRequest("provider and operation are required (max 50).");
        if (string.IsNullOrWhiteSpace(body.Unit) || body.Unit.Length > 30) throw BillingException.BadRequest("unit is required (max 30).");
        if (body.UnitCost < 0) throw BillingException.BadRequest("unitCost cannot be negative.");
        if (string.IsNullOrWhiteSpace(body.Source)) throw BillingException.BadRequest("source is required: provider pricing must be verifiable.", "pricing_source_required");
        var from = body.EffectiveFrom ?? _clock.GetUtcNow();
        if (body.EffectiveTo is { } to && to <= from) throw BillingException.BadRequest("effectiveTo must be after effectiveFrom.");
        var id = Guid.NewGuid();
        using var c = _db.CreateConnection();
        await ((SqlConnection)c).OpenAsync(ct);
        using (var tx = c.BeginTransaction())
        {
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE provider_usage_pricing SET effective_to = @From
                WHERE provider = @P AND operation = @O AND effective_from < @From AND (effective_to IS NULL OR effective_to > @From)",
                new { P = provider, O = operation, From = from }, tx, cancellationToken: ct));
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO provider_usage_pricing (id, provider, operation, unit, currency, unit_cost, effective_from, effective_to, source, verified_at, notes, created_by)
                VALUES (@Id, @P, @O, @Unit, @Cur, @Cost, @From, @To, @Source, @Verified, @Notes, @Actor)",
                new
                {
                    Id = id, P = provider, O = operation, Unit = body.Unit.Trim(), Cur = (body.Currency ?? "USD").ToUpperInvariant(), Cost = body.UnitCost,
                    From = from, To = body.EffectiveTo, Source = body.Source.Trim(), Verified = body.VerifiedAt ?? _clock.GetUtcNow(), body.Notes, Actor = actor,
                }, tx, cancellationToken: ct));
            tx.Commit();
        }
        await _orgs.AddAuditAsync(null, "billing.provider_pricing_added", "provider_usage_pricing", id, actor, new { provider, operation, body.UnitCost, body.Source, from }, ct);
        return (await ListPricingAsync(ct)).First(p => p.Id == id);
    }

    // ------------------------------------------------------------------ metering
    public async Task<ProviderReserveResult> ReserveAsync(Guid orgId, string product, string provider, string operation, long units, string idempotencyKey,
        string? executionId, int? ttlSeconds, string? correlationId, CancellationToken ct)
    {
        RequireKey(idempotencyKey);
        if (units is < 1 or > 10_000) throw BillingException.BadRequest("units must be between 1 and 10000.");
        var replay = await GetByKeyAsync(idempotencyKey, ct);
        if (replay is not null)
        {
            if (replay.OrgId != orgId || !string.Equals(replay.ProductKey, product, StringComparison.OrdinalIgnoreCase))
                throw BillingException.Conflict("Idempotency key already used by another organization or product.", "idempotency_conflict");
            return new ProviderReserveResult(replay.Id, replay.Provider, replay.Operation, replay.Unit, replay.UnitsReserved, replay.UnitCost, replay.CostReserved, true);
        }

        var now = _clock.GetUtcNow();
        var pricing = await GetEffectivePricingAsync(provider, operation, now, ct)
            ?? throw new BillingException(403, "provider_pricing_missing", $"No verified price is configured for {Normalize(provider)}/{Normalize(operation)}.");
        var (period, budget) = await BudgetAsync(orgId, product, requireFull: true, ct);
        var cost = units * pricing.UnitCost;

        var ttl = TimeSpan.FromSeconds(Math.Clamp(ttlSeconds ?? 900, 30, Math.Max(60, _options.MaxReservationTtlMinutes * 60)));
        var id = Guid.NewGuid();
        using var c = _db.CreateConnection();
        await ((SqlConnection)c).OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var counter = await LockCounterAsync(c, tx, orgId, product, period, ct);
        var available = budget is null ? decimal.MaxValue : budget.Value - counter.Used - counter.Reserved;
        if (cost > available)
        {
            tx.Rollback();
            BillingMetrics.Reservation(product, BudgetFeature, "provider_budget_exceeded");
            throw new BillingException(402, "provider_budget_exceeded", "The external data budget of this organization is exhausted for the current period.",
                new { periodEnd = period.End });
        }
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE provider_cost_counters SET cost_reserved = cost_reserved + @Cost, updated_at = SYSUTCDATETIME() WHERE id = @Id",
            new { counter.Id, Cost = cost }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO provider_usage_events (id, org_id, product_key, provider, operation, unit, pricing_id, status, units_reserved, unit_cost, cost_reserved,
                period_start, execution_id, idempotency_key, correlation_id, expires_at)
            VALUES (@Id, @Org, @Product, @Provider, @Op, @Unit, @PricingId, 'reserved', @Units, @UnitCost, @Cost, @Period, @Exec, @Key, @Corr, @Expires)",
            new
            {
                Id = id, Org = orgId, Product = product, Provider = pricing.Provider, Op = pricing.Operation, pricing.Unit, PricingId = pricing.Id,
                Units = units, pricing.UnitCost, Cost = cost, Period = period.Start, Exec = Trim(executionId), Key = idempotencyKey,
                Corr = Trim(correlationId), Expires = now.Add(ttl),
            }, tx, cancellationToken: ct));
        tx.Commit();
        BillingMetrics.Reservation(product, BudgetFeature, "reserved");
        return new ProviderReserveResult(id, pricing.Provider, pricing.Operation, pricing.Unit, units, pricing.UnitCost, cost, false);
    }

    /// <summary>Confirms a reservation with the units the provider actually billed (0 = nothing billed). Idempotent.</summary>
    public async Task<ProviderSettleResult> ConfirmAsync(Guid orgId, string product, Guid reservationId, long actualUnits, CancellationToken ct)
    {
        if (actualUnits is < 0 or > 10_000) throw BillingException.BadRequest("units must be between 0 and 10000.");
        using var c = _db.CreateConnection();
        await ((SqlConnection)c).OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var e = await c.QuerySingleOrDefaultAsync<ProviderUsageEventRow>(new CommandDefinition(
            $"SELECT {EventColumns} FROM provider_usage_events WITH (UPDLOCK, ROWLOCK) WHERE id = @Id AND org_id = @Org AND product_key = @P",
            new { Id = reservationId, Org = orgId, P = product }, tx, cancellationToken: ct)) ?? throw BillingException.NotFound("Provider reservation not found.");
        if (e.Status is "confirmed" or "recorded") { tx.Rollback(); return new ProviderSettleResult(e.Id, e.Status, e.Units, e.Cost, e.CostOverBudget, true); }

        // Even an expired / released reservation is settled when the provider did bill: the real cost must stay visible.
        var counter = await LockCounterByPeriodAsync(c, tx, orgId, product, e.PeriodStart, ct);
        var releaseReserved = e.Status == "reserved" ? e.CostReserved : 0m;
        var cost = actualUnits * e.UnitCost;
        var budget = await BudgetForPeriodAsync(orgId, product, ct);
        var usedAfter = counter.Used + cost;
        var over = budget is null ? 0m : Math.Max(0m, Math.Min(cost, usedAfter - budget.Value));
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE provider_cost_counters SET cost_reserved = CASE WHEN cost_reserved >= @Rel THEN cost_reserved - @Rel ELSE 0 END,
                cost_used = cost_used + @Cost, units_used = units_used + @Units, updated_at = SYSUTCDATETIME() WHERE id = @Id;
            UPDATE provider_usage_events SET status = @Status, units = @Units, cost = @Cost, cost_over_budget = @Over, updated_at = SYSUTCDATETIME() WHERE id = @EventId;",
            new { counter.Id, Rel = releaseReserved, Cost = cost, Units = actualUnits, Over = over, EventId = e.Id, Status = actualUnits == 0 ? "released" : "confirmed" },
            tx, cancellationToken: ct));
        tx.Commit();
        return new ProviderSettleResult(e.Id, actualUnits == 0 ? "released" : "confirmed", actualUnits, cost, over, false);
    }

    public async Task<ProviderSettleResult> ReleaseAsync(Guid orgId, string product, Guid reservationId, string finalStatus, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await ((SqlConnection)c).OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var e = await c.QuerySingleOrDefaultAsync<ProviderUsageEventRow>(new CommandDefinition(
            $"SELECT {EventColumns} FROM provider_usage_events WITH (UPDLOCK, ROWLOCK) WHERE id = @Id AND org_id = @Org AND product_key = @P",
            new { Id = reservationId, Org = orgId, P = product }, tx, cancellationToken: ct)) ?? throw BillingException.NotFound("Provider reservation not found.");
        if (e.Status != "reserved") { tx.Rollback(); return new ProviderSettleResult(e.Id, e.Status, e.Units, e.Cost, e.CostOverBudget, true); }
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE provider_cost_counters SET cost_reserved = CASE WHEN cost_reserved >= @Rel THEN cost_reserved - @Rel ELSE 0 END, updated_at = SYSUTCDATETIME()
            WHERE org_id = @Org AND product_key = @P AND period_start = @Start;
            UPDATE provider_usage_events SET status = @Status, updated_at = SYSUTCDATETIME() WHERE id = @Id;",
            new { Rel = e.CostReserved, Org = orgId, P = product, Start = e.PeriodStart, Id = e.Id, Status = finalStatus }, tx, cancellationToken: ct));
        tx.Commit();
        return new ProviderSettleResult(e.Id, finalStatus, 0, 0, 0, false);
    }

    /// <summary>Usage that already happened without a reservation (ObserveOnly, an extra provider retry): always recorded, never refused.</summary>
    public async Task<ProviderSettleResult> RecordAsync(Guid orgId, string product, string provider, string operation, long units, string idempotencyKey,
        string? executionId, string? correlationId, CancellationToken ct)
    {
        RequireKey(idempotencyKey);
        if (units is < 1 or > 10_000) throw BillingException.BadRequest("units must be between 1 and 10000.");
        var replay = await GetByKeyAsync(idempotencyKey, ct);
        if (replay is not null) return new ProviderSettleResult(replay.Id, replay.Status, replay.Units, replay.Cost, replay.CostOverBudget, true);

        var now = _clock.GetUtcNow();
        var pricing = await GetEffectivePricingAsync(provider, operation, now, ct);
        var (period, budget) = await BudgetAsync(orgId, product, requireFull: false, ct);
        var unitCost = pricing?.UnitCost ?? 0m;
        var cost = units * unitCost;
        var id = Guid.NewGuid();
        using var c = _db.CreateConnection();
        await ((SqlConnection)c).OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var counter = await LockCounterAsync(c, tx, orgId, product, period, ct);
        var over = budget is null ? 0m : Math.Max(0m, Math.Min(cost, counter.Used + cost - budget.Value));
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE provider_cost_counters SET cost_used = cost_used + @Cost, units_used = units_used + @Units, updated_at = SYSUTCDATETIME() WHERE id = @CounterId;
            INSERT INTO provider_usage_events (id, org_id, product_key, provider, operation, unit, pricing_id, status, units, unit_cost, cost, cost_over_budget,
                period_start, execution_id, idempotency_key, correlation_id, metadata_json)
            VALUES (@Id, @Org, @Product, @Provider, @Op, @Unit, @PricingId, 'recorded', @Units, @UnitCost, @Cost, @Over, @Period, @Exec, @Key, @Corr, @Meta)",
            new
            {
                CounterId = counter.Id, Id = id, Org = orgId, Product = product, Provider = Normalize(provider), Op = Normalize(operation),
                Unit = pricing?.Unit ?? "unit", PricingId = pricing?.Id, Units = units, UnitCost = unitCost, Cost = cost, Over = over, Period = period.Start,
                Exec = Trim(executionId), Key = idempotencyKey, Corr = Trim(correlationId),
                Meta = pricing is null ? "{\"pricing\":\"missing\"}" : null,
            }, tx, cancellationToken: ct));
        tx.Commit();
        return new ProviderSettleResult(id, "recorded", units, cost, over, false);
    }

    /// <summary>Releases reservations whose holder never confirmed (crash): durable reconciliation run by the maintenance worker.</summary>
    public async Task<int> ReleaseExpiredAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var due = (await c.QueryAsync<(Guid Id, Guid OrgId, string ProductKey)>(new CommandDefinition(@"
            SELECT TOP 200 id, org_id, product_key FROM provider_usage_events WHERE status = 'reserved' AND expires_at <= @Now",
            new { Now = _clock.GetUtcNow() }, cancellationToken: ct))).ToList();
        foreach (var (id, orgId, product) in due) await ReleaseAsync(orgId, product, id, "expired", ct);
        return due.Count;
    }

    // ------------------------------------------------------------------ reporting (admin only: costs are internal)
    public async Task<ProviderCostSummary> SummaryAsync(Guid orgId, string product, CancellationToken ct)
    {
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var feature = ctx.Entitlements.Get(BudgetFeature);
        decimal? budget = feature is null ? 0m : feature.Unlimited ? null : feature.Limit ?? 0m;
        if (ctx.Period is not { } period) return new ProviderCostSummary(null, null, budget, 0, 0, 0, new());
        using var c = _db.CreateConnection();
        var counter = await c.QuerySingleOrDefaultAsync<(decimal Used, decimal Reserved, long Units)>(new CommandDefinition(@"
            SELECT cost_used, cost_reserved, units_used FROM provider_cost_counters WHERE org_id = @O AND product_key = @P AND period_start = @S",
            new { O = orgId, P = ctx.ProductCode, S = period.Start }, cancellationToken: ct));
        var lines = (await c.QueryAsync<ProviderCostLine>(new CommandDefinition(@"
            SELECT provider AS Provider, operation AS Operation, SUM(units) AS Units, SUM(cost) AS Cost, SUM(cost_over_budget) AS CostOverBudget, COUNT(1) AS Events
            FROM provider_usage_events WHERE org_id = @O AND product_key = @P AND period_start = @S AND status IN ('confirmed', 'recorded')
            GROUP BY provider, operation ORDER BY provider, operation", new { O = orgId, P = ctx.ProductCode, S = period.Start }, cancellationToken: ct))).ToList();
        return new ProviderCostSummary(period.Start, period.End, budget, counter.Used, counter.Reserved, counter.Units, lines);
    }

    // ------------------------------------------------------------------ helpers
    private async Task<(UsagePeriod Period, decimal? Budget)> BudgetAsync(Guid orgId, string product, bool requireFull, CancellationToken ct)
    {
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        if (ctx.Period is not { } period || ctx.Access.Level == AccessLevel.None)
            throw new BillingException(402, "no_access", "The organization has no active subscription for this product.", new { reason = ctx.Access.Reason });
        if (requireFull && !ctx.Access.IsFull)
            throw new BillingException(402, "access_restricted", "Billing is restricted for this subscription; new paid operations are not allowed.",
                new { reason = ctx.Access.Reason, graceEndsAt = ctx.Access.GraceEndsAt });
        // Missing budget value is NEVER unlimited: no feature row or no value means a budget of 0 (fail closed).
        var feature = ctx.Entitlements.Get(BudgetFeature);
        decimal? budget = feature is null ? 0m : feature.Unlimited ? null : feature.Limit ?? 0m;
        return (period, budget);
    }

    private async Task<decimal?> BudgetForPeriodAsync(Guid orgId, string product, CancellationToken ct)
    {
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var feature = ctx.Entitlements.Get(BudgetFeature);
        return feature is null ? 0m : feature.Unlimited ? null : feature.Limit ?? 0m;
    }

    private static async Task<(Guid Id, decimal Used, decimal Reserved)> LockCounterAsync(System.Data.IDbConnection c, System.Data.IDbTransaction tx, Guid orgId,
        string product, UsagePeriod period, CancellationToken ct)
    {
        await c.ExecuteAsync(new CommandDefinition(@"
            IF NOT EXISTS (SELECT 1 FROM provider_cost_counters WITH (UPDLOCK, HOLDLOCK) WHERE org_id = @O AND product_key = @P AND period_start = @S)
                INSERT INTO provider_cost_counters (org_id, product_key, period_start, period_end) VALUES (@O, @P, @S, @E)",
            new { O = orgId, P = product, S = period.Start, E = period.End }, tx, cancellationToken: ct));
        return await LockCounterByPeriodAsync(c, tx, orgId, product, period.Start, ct);
    }

    private static async Task<(Guid Id, decimal Used, decimal Reserved)> LockCounterByPeriodAsync(System.Data.IDbConnection c, System.Data.IDbTransaction tx,
        Guid orgId, string product, DateTimeOffset periodStart, CancellationToken ct) =>
        await c.QuerySingleAsync<(Guid, decimal, decimal)>(new CommandDefinition(@"
            SELECT id, cost_used, cost_reserved FROM provider_cost_counters WITH (UPDLOCK, ROWLOCK)
            WHERE org_id = @O AND product_key = @P AND period_start = @S", new { O = orgId, P = product, S = periodStart }, tx, cancellationToken: ct));

    private async Task<ProviderUsageEventRow?> GetByKeyAsync(string key, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QuerySingleOrDefaultAsync<ProviderUsageEventRow>(new CommandDefinition(
            $"SELECT {EventColumns} FROM provider_usage_events WHERE idempotency_key = @K", new { K = key }, cancellationToken: ct));
    }

    private static string? Trim(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Length > 200 ? v[..200] : v.Trim();

    private static void RequireKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) throw BillingException.BadRequest("An Idempotency-Key (1-200 chars) is required.", "idempotency_key_required");
    }
}
