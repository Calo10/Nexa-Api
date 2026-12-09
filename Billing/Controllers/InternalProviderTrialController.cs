using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Services;

namespace NexaApi.Billing.Controllers;

public sealed record ProviderReserveBody(string Provider, string Operation, long Units, string? ExecutionId, int? TtlSeconds);
public sealed record ProviderConfirmBody(long Units);
public sealed record ProviderRecordBody(string Provider, string Operation, long Units, string? ExecutionId);
public sealed record TrialStartBody(Guid UserId);

/// <summary>
/// Service-to-service metering of external data providers (internal cost, never shown to customers) and product trial activation.
/// Same auth as <see cref="InternalBillingController"/>: the service key can only reach its own products.
/// </summary>
[ApiController]
[Route("v1/internal/billing/orgs/{orgId:guid}/products/{product}")]
[Authorize(Policy = ServiceAuth.InternalPolicy)]
[EnableRateLimiting(BillingModule.InternalRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class InternalProviderTrialController : ControllerBase
{
    private readonly ProviderUsageService _providers;
    private readonly TrialService _trials;

    public InternalProviderTrialController(ProviderUsageService providers, TrialService trials)
    {
        _providers = providers;
        _trials = trials;
    }

    private string Product(string product)
    {
        product = product.ToLowerInvariant();
        if (!ServiceAuth.CanAccessProduct(User, product))
            throw BillingException.Forbidden($"This service client cannot access product '{product}'.", "product_not_allowed");
        return product;
    }

    private string Actor => $"service:{User.Identity?.Name ?? "unknown"}";

    private static string RequireKey(string? key) =>
        string.IsNullOrWhiteSpace(key) || key.Length > 200
            ? throw BillingException.BadRequest("An Idempotency-Key header (1-200 chars) is required.", "idempotency_key_required")
            : key;

    [HttpPost("providers/reserve")]
    public async Task<IActionResult> Reserve(Guid orgId, string product, [FromBody] ProviderReserveBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        Ok(await _providers.ReserveAsync(orgId, Product(product), body.Provider, body.Operation, body.Units, RequireKey(idempotencyKey), body.ExecutionId,
            body.TtlSeconds, HttpContext.CorrelationId(), ct));

    [HttpPost("providers/reservations/{reservationId:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid orgId, string product, Guid reservationId, [FromBody] ProviderConfirmBody body, CancellationToken ct) =>
        Ok(await _providers.ConfirmAsync(orgId, Product(product), reservationId, body.Units, ct));

    [HttpPost("providers/reservations/{reservationId:guid}/release")]
    public async Task<IActionResult> Release(Guid orgId, string product, Guid reservationId, CancellationToken ct) =>
        Ok(await _providers.ReleaseAsync(orgId, Product(product), reservationId, "released", ct));

    [HttpPost("providers/usage")]
    public async Task<IActionResult> Record(Guid orgId, string product, [FromBody] ProviderRecordBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        Ok(await _providers.RecordAsync(orgId, Product(product), body.Provider, body.Operation, body.Units, RequireKey(idempotencyKey), body.ExecutionId,
            HttpContext.CorrelationId(), ct));

    [HttpGet("trial")]
    public async Task<IActionResult> GetTrial(Guid orgId, string product, CancellationToken ct)
    {
        var p = Product(product);
        var policy = await _trials.GetPolicyAsync(p, ct);
        var trial = await _trials.GetTrialAsync(orgId, p, ct);
        return Ok(new
        {
            available = policy?.IsEnabled == true && trial is null,
            durationDays = policy?.DurationDays,
            trial = trial is null ? null : TrialView(trial),
        });
    }

    /// <summary>Starts the trial for the organization (idempotent). Nexa verifies the user's e-mail and organization role itself.</summary>
    [HttpPost("trial")]
    public async Task<IActionResult> StartTrial(Guid orgId, string product, [FromBody] TrialStartBody body, CancellationToken ct)
    {
        var result = await _trials.StartAsync(orgId, Product(product), body.UserId, Actor, null, ct);
        return Ok(new { started = result.Started, trial = TrialView(result.Trial) });
    }

    internal static object TrialView(TrialRow t) => new { t.Id, t.ProductKey, t.PlanKey, t.Status, t.StartedAt, t.EndsAt, t.EndedAt };
}
