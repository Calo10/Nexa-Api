using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Services;

namespace NexaApi.Billing.Controllers;

public sealed record TrialOverrideBody(Guid UserId, string Reason);
public sealed record TrialRevokeBody(string Reason);

/// <summary>
/// Console administration of product trials (policy, redemptions, audited overrides) and of external provider pricing and costs.
/// Generic for every Nexa product; permissions reuse the subscription and AI pricing grants.
/// </summary>
[ApiController]
[Route("v1/admin/billing")]
[Authorize(Policy = BillingPermissions.ConsolePolicy)]
[EnableRateLimiting(BillingModule.AdminRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class AdminTrialProviderController : ControllerBase
{
    private readonly TrialService _trials;
    private readonly ProviderUsageService _providers;

    public AdminTrialProviderController(TrialService trials, ProviderUsageService providers)
    {
        _trials = trials;
        _providers = providers;
    }

    private string Actor => BillingActor.Of(HttpContext);

    // ------------------------------------------------------------------ trials
    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("trials/policies")]
    public async Task<IActionResult> Policies(CancellationToken ct) => Ok(await _trials.ListPoliciesAsync(ct));

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPut("trials/policies/{product}")]
    public async Task<IActionResult> UpsertPolicy(string product, [FromBody] TrialPolicyUpdate body, CancellationToken ct) =>
        Ok(await _trials.UpsertPolicyAsync(product.ToLowerInvariant(), body, Actor, ct));

    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("trials")]
    public async Task<IActionResult> Trials([FromQuery] string? product, [FromQuery] string? status, [FromQuery] int take = 100, CancellationToken ct = default) =>
        Ok(await _trials.ListTrialsAsync(product?.ToLowerInvariant(), status, take, ct));

    /// <summary>Audited exception to the one-trial-per-identity rule (for example, a legitimate second company of the same person).</summary>
    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/trial/override")]
    public async Task<IActionResult> Override(Guid orgId, string product, [FromBody] TrialOverrideBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Reason)) throw BillingException.BadRequest("A reason is required for a trial override.", "reason_required");
        var r = await _trials.StartAsync(orgId, product.ToLowerInvariant(), body.UserId, Actor, body.Reason.Trim(), ct);
        return Ok(new { started = r.Started, trial = r.Trial });
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/trial/revoke")]
    public async Task<IActionResult> Revoke(Guid orgId, string product, [FromBody] TrialRevokeBody body, CancellationToken ct) =>
        Ok(await _trials.RevokeAsync(orgId, product.ToLowerInvariant(), body.Reason, Actor, ct));

    // ------------------------------------------------------------------ external providers (internal costs)
    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("providers/pricing")]
    public async Task<IActionResult> Pricing(CancellationToken ct) => Ok(await _providers.ListPricingAsync(ct));

    [Authorize(Policy = BillingPolicies.AiPricingManage)]
    [HttpPost("providers/pricing")]
    public async Task<IActionResult> AddPricing([FromBody] ProviderPricingInput body, CancellationToken ct) => Ok(await _providers.AddPricingAsync(body, Actor, ct));

    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("orgs/{orgId:guid}/products/{product}/providers/costs")]
    public async Task<IActionResult> Costs(Guid orgId, string product, CancellationToken ct) =>
        Ok(await _providers.SummaryAsync(orgId, product.ToLowerInvariant(), ct));
}
