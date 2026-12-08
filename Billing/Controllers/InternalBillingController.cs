using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Dtos;
using NexaApi.Billing.Services;

namespace NexaApi.Billing.Controllers;

/// <summary>
/// Service-to-service API for products (NextHire, LeadSphere, ...): entitlement checks, usage metering, capacity reports and AI metering.
/// Auth: X-Nexa-Service-Key with scope billing.internal, restricted to the client's products. Mutations require an Idempotency-Key header.
/// </summary>
[ApiController]
[Route("v1/internal/billing/orgs/{orgId:guid}/products/{product}")]
[Authorize(Policy = ServiceAuth.InternalPolicy)]
[EnableRateLimiting(BillingModule.InternalRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class InternalBillingController : ControllerBase
{
    private readonly EntitlementService _entitlements;
    private readonly UsageService _usage;
    private readonly AiUsageService _ai;
    private readonly CreditService _credits;

    public InternalBillingController(EntitlementService entitlements, UsageService usage, AiUsageService ai, CreditService credits)
    {
        _entitlements = entitlements;
        _usage = usage;
        _ai = ai;
        _credits = credits;
    }

    private string Product(string product)
    {
        product = product.ToLowerInvariant();
        if (!ServiceAuth.CanAccessProduct(User, product))
            throw BillingException.Forbidden($"This service client cannot access product '{product}'.", "product_not_allowed");
        return product;
    }

    private string? Correlation => HttpContext.CorrelationId();

    private static string RequireKey(string? key) =>
        string.IsNullOrWhiteSpace(key) || key.Length > 200
            ? throw BillingException.BadRequest("An Idempotency-Key header (1-200 chars) is required.", "idempotency_key_required")
            : key;

    [HttpGet("entitlements")]
    public async Task<IActionResult> Entitlements(Guid orgId, string product, [FromQuery] bool fresh = false, CancellationToken ct = default) =>
        Ok(BillingViews.Entitlements(await _entitlements.GetAsync(orgId, Product(product), fresh, ct), customerView: false));

    /// <summary>Advisory check. Capacity: pass the product's current quantity in <paramref name="current"/>.</summary>
    [HttpGet("entitlements/{featureKey}/check")]
    public async Task<IActionResult> Check(Guid orgId, string product, string featureKey, [FromQuery] long quantity = 1, [FromQuery] long? current = null,
        CancellationToken ct = default)
    {
        var p = Product(product);
        var decision = await _entitlements.CheckAsync(orgId, p, featureKey, quantity, current, ct);
        if (!decision.Allowed) BillingMetrics.Denied(p, featureKey, decision.Reason);
        return Ok(decision);
    }

    [HttpPost("usage/reservations")]
    public async Task<IActionResult> Reserve(Guid orgId, string product, [FromBody] ReserveUsageRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var outcome = await _usage.ReserveAsync(orgId, Product(product), body.FeatureKey, body.Quantity, RequireKey(idempotencyKey), body.TtlSeconds, Correlation, ct);
        return ReserveResult(outcome);
    }

    [HttpPost("usage/reservations/{reservationId:guid}/commit")]
    public async Task<IActionResult> Commit(Guid orgId, string product, Guid reservationId, [FromBody] CommitUsageRequest body, CancellationToken ct) =>
        Ok(await _usage.CommitAsync(orgId, Product(product), reservationId, body.ActualQuantity, ct));

    [HttpPost("usage/reservations/{reservationId:guid}/release")]
    public async Task<IActionResult> Release(Guid orgId, string product, Guid reservationId, CancellationToken ct) =>
        Ok(BillingViews.Reservation(await _usage.ReleaseAsync(orgId, Product(product), reservationId, ct)));

    [HttpPost("usage/events")]
    public async Task<IActionResult> Record(Guid orgId, string product, [FromBody] RecordUsageRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        Ok(await _usage.RecordAsync(orgId, Product(product), body.FeatureKey, body.Quantity, RequireKey(idempotencyKey), body.Source, body.OccurredAt, Correlation, ct));

    [HttpPut("capacity/{featureKey}")]
    public async Task<IActionResult> Capacity(Guid orgId, string product, string featureKey, [FromBody] CapacityReportRequest body, CancellationToken ct)
    {
        await _usage.ReportCapacityAsync(orgId, Product(product), featureKey, body.Quantity, body.ReportedAt, body.Source, ct);
        return NoContent();
    }

    [HttpPost("ai/reserve")]
    public async Task<IActionResult> AiReserve(Guid orgId, string product, [FromBody] AiReserveBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var result = await _ai.ReserveAsync(orgId, Product(product), new AiReserveRequest(body.Provider, body.Model, body.Deployment, body.EstimatedInputTokens,
            body.EstimatedOutputTokens, body.Operation, body.AgentId, body.TtlSeconds), RequireKey(idempotencyKey), Correlation, ct);
        if (!result.Outcome.Success)
            return BillingExceptionFilter.Error(402, result.Outcome.Reason, "The AI request exceeds the available allowance, credits or budget.",
                new { result.BillableTokens, availableIncluded = result.Outcome.AvailableIncluded, availableCredits = result.Outcome.AvailableCredits }, Correlation);
        return Ok(new { reservation = BillingViews.Reservation(result.Outcome.Reservation!), replayed = result.Outcome.Replayed, result.BillableTokens, result.EstimatedCost });
    }

    [HttpPost("ai/usage")]
    public async Task<IActionResult> AiUsage(Guid orgId, string product, [FromBody] AiUsageBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var result = await _ai.RecordUsageAsync(orgId, Product(product), new AiUsageRequest(body.ReservationId, body.Provider, body.Model, body.Deployment,
            body.InputTokens, body.OutputTokens, body.CachedInputTokens, body.ReasoningTokens, body.Operation, body.AgentId, body.RawUsage, body.OccurredAt),
            RequireKey(idempotencyKey), Correlation, ct);
        return Ok(result);
    }

    [HttpGet("credits")]
    public async Task<IActionResult> Credits(Guid orgId, string product, [FromQuery] string? type, CancellationToken ct)
    {
        var creditType = type is null ? CreditTypes.AiTokens
            : type is CreditTypes.AiTokens or CreditTypes.MarketSearches or CreditTypes.OutboundEmails ? type
            : throw BillingException.BadRequest("Unknown credit type.", "unknown_credit_type");
        var balance = await _credits.GetBalanceAsync(orgId, Product(product), creditType, ct);
        return Ok(new { balance.CreditType, balance.Remaining, balance.Reserved, balance.Available, balance.NextExpiry, grants = balance.Grants.Select(BillingViews.Grant) });
    }

    private IActionResult ReserveResult(ReserveOutcome outcome)
    {
        if (outcome.Success)
            return Ok(new { reservation = BillingViews.Reservation(outcome.Reservation!), replayed = outcome.Replayed });
        return BillingExceptionFilter.Error(402, outcome.Reason, "The request exceeds the available allowance.",
            new { availableIncluded = outcome.AvailableIncluded, availableCredits = outcome.AvailableCredits }, Correlation);
    }
}
