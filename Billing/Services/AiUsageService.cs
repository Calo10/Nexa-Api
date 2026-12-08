using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Data;
using System.Text.Json;

namespace NexaApi.Billing.Services;

public sealed record AiReserveRequest(string Provider, string Model, string? Deployment, long EstimatedInputTokens, long EstimatedOutputTokens,
    string Operation, string? AgentId, int? TtlSeconds);

public sealed record AiUsageRequest(Guid? ReservationId, string Provider, string Model, string? Deployment, long InputTokens, long OutputTokens,
    long CachedInputTokens, long? ReasoningTokens, string Operation, string? AgentId, JsonElement? RawUsage, DateTimeOffset? OccurredAt);

public sealed record AiReserveResult(ReserveOutcome Outcome, long BillableTokens, decimal EstimatedCost, Guid? PricingId);

public sealed record AiUsageResult(Guid? EventId, long BillableTokens, decimal EstimatedCost, ConsumeOutcome Consumption);

/// <summary>
/// AI metering: provider tokens → normalized billable tokens (customer allowance) + estimated provider cost (internal budget).
/// Flow for products: reserve an estimate before calling the model, then report actual usage with the reservation id.
/// Prices are never invented: they come from ai_model_pricing, maintained by admins.
/// </summary>
public class AiUsageService
{
    private readonly EntitlementService _entitlements;
    private readonly UsageService _usage;
    private readonly UsageLedger _ledger;
    private readonly BillingCatalogRepository _catalog;
    private readonly IDbConnectionFactory _db;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;

    public AiUsageService(EntitlementService entitlements, UsageService usage, UsageLedger ledger, BillingCatalogRepository catalog, IDbConnectionFactory db,
        IOptions<BillingOptions> options, TimeProvider clock)
    {
        _entitlements = entitlements;
        _usage = usage;
        _ledger = ledger;
        _catalog = catalog;
        _db = db;
        _options = options.Value;
        _clock = clock;
    }

    public async Task<AiReserveResult> ReserveAsync(Guid orgId, string product, AiReserveRequest req, string idempotencyKey, string? correlationId, CancellationToken ct)
    {
        using var activity = BillingMetrics.Start("billing.ai.reserve", product, FeatureKeys.AiTokensMonthly);
        activity?.SetTag("ai.model", req.Model);
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw BillingException.BadRequest("An Idempotency-Key is required.", "idempotency_key_required");
        if (req.EstimatedInputTokens < 0 || req.EstimatedOutputTokens < 0 || req.EstimatedInputTokens + req.EstimatedOutputTokens <= 0)
            throw BillingException.BadRequest("Estimated tokens must be positive.");

        var existing = await _ledger.GetReservationByKeyAsync(orgId, product, idempotencyKey, ct);
        if (existing is not null) return new AiReserveResult(new ReserveOutcome(true, "replayed", existing, true), existing.Quantity, existing.CostReservedUsd, null);

        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var scope = BuildAiScope(ctx);
        var pricing = ForProduct(product, await GetPricingAsync(req.Provider, req.Model, req.Deployment, _clock.GetUtcNow(), ct));
        var normalized = TokenNormalizer.Normalize(new AiTokenUsage(req.EstimatedInputTokens, req.EstimatedOutputTokens, 0, null), pricing, _options.Ai.InputTokensIncludeCached);
        var outcome = await _ledger.ReserveAsync(scope, Math.Max(1, normalized.BillableTokens), normalized.EstimatedCost, idempotencyKey, correlationId,
            _usage.ReservationExpiry(req.TtlSeconds), ct);
        if (outcome.Success) EntitlementService.Invalidate(orgId);
        BillingMetrics.Reservation(product, FeatureKeys.AiTokensMonthly, outcome.Success ? "reserved" : outcome.Reason);
        return new AiReserveResult(outcome, normalized.BillableTokens, normalized.EstimatedCost, pricing?.Id);
    }

    public async Task<AiUsageResult> RecordUsageAsync(Guid orgId, string product, AiUsageRequest req, string idempotencyKey, string? correlationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw BillingException.BadRequest("An Idempotency-Key is required.", "idempotency_key_required");
        if (req.InputTokens < 0 || req.OutputTokens < 0 || req.CachedInputTokens < 0) throw BillingException.BadRequest("Token counts cannot be negative.");

        var occurredAt = req.OccurredAt ?? _clock.GetUtcNow();
        var pricing = ForProduct(product, await GetPricingAsync(req.Provider, req.Model, req.Deployment, occurredAt, ct));
        var normalized = TokenNormalizer.Normalize(new AiTokenUsage(req.InputTokens, req.OutputTokens, req.CachedInputTokens, req.ReasoningTokens), pricing,
            _options.Ai.InputTokensIncludeCached);

        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        // Usage that already happened is always recorded, even if access changed meanwhile.
        var scope = BuildAiScope(ctx, requireFullAccess: false);

        ConsumeOutcome consumption;
        if (req.ReservationId is { } reservationId)
            consumption = await _ledger.CommitAsync(scope, reservationId, normalized.BillableTokens, normalized.EstimatedCost, ct);
        else
            consumption = await _ledger.RecordAsync(scope, normalized.BillableTokens, normalized.EstimatedCost, $"ai:{idempotencyKey}", "ai_direct", correlationId,
                occurredAt, new { req.Provider, req.Model }, ct);

        Guid? eventId = Guid.NewGuid();
        try
        {
            using var c = _db.CreateConnection();
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO ai_usage_events (id, org_id, product_key, agent_id, operation, provider, model, deployment, input_tokens, output_tokens,
                    cached_input_tokens, reasoning_tokens, raw_usage_json, billable_tokens, estimated_cost, currency, pricing_id, reservation_id,
                    correlation_id, idempotency_key, occurred_at, created_at)
                VALUES (@Id, @OrgId, @Product, @AgentId, @Operation, @Provider, @Model, @Deployment, @In, @Out, @Cached, @Reasoning, @Raw, @Billable,
                    @Cost, @Currency, @PricingId, @ReservationId, @Corr, @Key, @At, SYSUTCDATETIME())",
                new
                {
                    Id = eventId, OrgId = orgId, Product = ctx.ProductCode, req.AgentId, req.Operation, req.Provider, req.Model, req.Deployment,
                    In = req.InputTokens, Out = req.OutputTokens, Cached = req.CachedInputTokens, Reasoning = req.ReasoningTokens,
                    Raw = req.RawUsage?.GetRawText(), Billable = normalized.BillableTokens, Cost = pricing is null ? (decimal?)null : normalized.EstimatedCost,
                    Currency = pricing?.Currency, PricingId = pricing?.Id, ReservationId = req.ReservationId, Corr = correlationId, Key = idempotencyKey, At = occurredAt
                }, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            eventId = null; // same idempotency key already recorded
        }

        if (eventId is not null && !consumption.Replayed) BillingMetrics.AiUsage(ctx.ProductCode, req.Model, normalized.BillableTokens, normalized.EstimatedCost);
        EntitlementService.Invalidate(orgId);
        return new AiUsageResult(eventId, normalized.BillableTokens, normalized.EstimatedCost, consumption);
    }

    public async Task<object> GetSummaryAsync(Guid orgId, string product, CancellationToken ct)
    {
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var tokens = ctx.Entitlements.Get(FeatureKeys.AiTokensMonthly);
        var budget = ctx.Entitlements.Get(FeatureKeys.AiBudgetMonthly);
        (decimal Used, decimal Reserved) cost = ctx.Period is { } p ? await _ledger.GetCostCounterAsync(orgId, ctx.ProductCode, p.Start, ct) : (0m, 0m);
        using var c = _db.CreateConnection();
        var byModel = ctx.Period is { } period
            ? (await c.QueryAsync(new CommandDefinition(@"
                SELECT provider, model, COUNT(1) AS calls, SUM(input_tokens) AS inputTokens, SUM(output_tokens) AS outputTokens,
                       SUM(cached_input_tokens) AS cachedInputTokens, SUM(billable_tokens) AS billableTokens, SUM(estimated_cost) AS estimatedCost
                FROM ai_usage_events WHERE org_id = @OrgId AND product_key = @Product AND occurred_at >= @Start AND occurred_at < @End
                GROUP BY provider, model ORDER BY SUM(billable_tokens) DESC",
                new { OrgId = orgId, Product = ctx.ProductCode, Start = period.Start, End = period.End }, cancellationToken: ct))).ToList()
            : new List<dynamic>();
        return new
        {
            period = ctx.Period is { } pp ? new { start = pp.Start, end = pp.End } : null,
            tokens = tokens is null ? null : new { limit = tokens.Unlimited ? null : tokens.Limit, unlimited = tokens.Unlimited, used = tokens.Used, reserved = tokens.Reserved, remaining = tokens.Remaining },
            cost = new { budgetUsd = budget is null || budget.Source == "none" ? null : budget.Unlimited ? null : budget.Limit, usedUsd = cost.Used, reservedUsd = cost.Reserved },
            byModel
        };
    }

    /// <summary>
    /// Customer view of the period's AI usage: shared token pool only. Provider costs, models, multipliers and the internal AI budget are never
    /// returned; when the internal budget is what blocks AI while tokens or credits remain, only <c>budgetBlocked = true</c> is exposed so the
    /// product can show a "contact support" state instead of a misleading "buy credits" prompt.
    /// </summary>
    public async Task<object> GetCustomerSummaryAsync(Guid orgId, string product, decimal purchasedAvailable, CancellationToken ct)
    {
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        var tokens = ctx.Entitlements.Get(FeatureKeys.AiTokensMonthly);
        var budget = ctx.Entitlements.Get(FeatureKeys.AiBudgetMonthly);
        (decimal Used, decimal Reserved) cost = ctx.Period is { } p ? await _ledger.GetCostCounterAsync(orgId, ctx.ProductCode, p.Start, ct) : (0m, 0m);
        var budgetLimited = budget is not null && budget.Source != "none" && !budget.Unlimited;
        var budgetExhausted = budgetLimited && cost.Used + cost.Reserved >= (budget!.Limit ?? 0m);
        var tokensLeft = tokens is not null && (tokens.Unlimited || (tokens.Remaining ?? 0) > 0);
        return new
        {
            period = ctx.Period is { } pp ? new { start = pp.Start, end = pp.End } : null,
            tokens = tokens is null ? null : new { limit = tokens.Unlimited ? null : tokens.Limit, unlimited = tokens.Unlimited, used = tokens.Used, reserved = tokens.Reserved, remaining = tokens.Remaining },
            budgetBlocked = budgetExhausted && (tokensLeft || purchasedAvailable > 0),
        };
    }

    internal static LedgerScope BuildAiScope(BillingContext ctx, bool requireFullAccess = true)
    {
        var ai = ctx.Entitlements.Get("ai.enabled");
        if (requireFullAccess && ai is not null && !ai.Enabled && ctx.Access.Level != AccessLevel.None)
            throw new BillingException(403, "feature_not_included", "AI is not included in the current plan.");
        var scope = UsageService.BuildScope(ctx, FeatureKeys.AiTokensMonthly, requireFullAccess);
        var budget = ctx.Entitlements.Get(FeatureKeys.AiBudgetMonthly);
        // Fail safe: a plan without an explicit AI budget gets 0 (only budget carried by purchased credits can be used).
        // Unlimited cost requires an explicit {"limit":-1}.
        decimal? costBudget = budget is not null && budget.Source != "none" && budget.Unlimited ? null : budget?.Limit ?? 0m;
        return scope with { TrackCost = true, CostBudget = costBudget };
    }

    /// <summary>Actual-token products ignore pricing weights for the allowance (see <see cref="AiBillingOptions.ActualTokenProducts"/>).</summary>
    private ModelPricing? ForProduct(string product, ModelPricing? pricing) =>
        _options.Ai.ActualTokenProducts.Contains(product, StringComparer.OrdinalIgnoreCase) ? TokenNormalizer.ActualTokens(pricing) : pricing;

    private async Task<ModelPricing?> GetPricingAsync(string provider, string model, string? deployment, DateTimeOffset at, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model)) throw BillingException.BadRequest("Provider and model are required.");
        var row = await _catalog.GetModelPricingAsync(provider.Trim().ToLowerInvariant(), model.Trim(), deployment, at, ct);
        if (row is null && _options.Ai.RequireModelPricing)
            throw new BillingException(422, "model_pricing_missing",
                $"No pricing is configured for {provider}/{model}. An administrator must add it (POST v1/admin/billing/ai/model-pricing).");
        return row is null ? null : new ModelPricing(row.Id, row.Provider, row.Model, row.Currency, row.InputPricePerMillion, row.OutputPricePerMillion,
            row.CachedInputPricePerMillion, row.InputWeight, row.OutputWeight, row.CachedInputWeight);
    }
}
