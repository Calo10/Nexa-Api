using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Agreements;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Services;

namespace NexaApi.Billing.Controllers;

public sealed record AgreementItemBody([Required] string Key, [Required] string Kind, [Required] string Description, long UnitAmountMinor, int Quantity,
    string? AddonCode);

public sealed record AgreementDiscountBody([Required] string Key, [Required] string Type, long? AmountOffMinor, decimal? PercentOff, [Required] string Duration,
    int? Cycles, string? Start, DateTimeOffset? StartsAt, string? Description);

public sealed record AgreementPriceChangeBody([Required] string Key, DateTimeOffset EffectiveAt, [Required] List<AgreementItemBody> Items, string? Reason);

public sealed record AgreementBody(
    [Required] string ProductCode, [Required, MaxLength(200)] string Name, string? BasePlanKey, Dictionary<string, JsonElement>? Entitlements, string? Interval,
    string? Currency, string? BillingMode, DateTimeOffset? ContractStartsAt, DateTimeOffset? ContractEndsAt, int DaysUntilDue, string? BillingEmail,
    [Required] List<AgreementItemBody> Items, List<AgreementDiscountBody>? Discounts, List<AgreementPriceChangeBody>? PriceChanges, string? Reason,
    DateTimeOffset? PreviewStartsAt, List<string>? AcknowledgedEntitlements = null);

public sealed record EntitlementPreviewBody([Required] string ProductCode, string? BasePlanKey, Dictionary<string, JsonElement>? Entitlements);

public sealed record AgreementLinkRequestBody(string? BillingEmail, string? Reason);

/// <summary>
/// Negotiated Enterprise agreements (multi-item, discounts, scheduled price changes) of the billing console.
/// Mutations require billing.custom_agreements.manage, a reason and an Idempotency-Key; every mutation is audited.
/// </summary>
[ApiController]
[Route("v1/admin/billing")]
[Authorize(Policy = BillingPermissions.ConsolePolicy)]
[EnableRateLimiting(BillingModule.AdminRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class AgreementsController : ControllerBase
{
    private readonly AgreementService _agreements;

    public AgreementsController(AgreementService agreements) => _agreements = agreements;

    private string Actor => BillingActor.Of(HttpContext);

    internal static AgreementItemInput Item(AgreementItemBody i) => new(i.Key?.Trim() ?? "", i.Kind?.Trim() ?? "", i.Description, i.UnitAmountMinor, i.Quantity, i.AddonCode);

    internal static AgreementRequest ToRequest(AgreementBody b) => new(
        b.ProductCode, b.Name, string.IsNullOrWhiteSpace(b.BasePlanKey) ? null : b.BasePlanKey.Trim(),
        (b.Entitlements ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value.GetRawText()),
        string.IsNullOrWhiteSpace(b.Interval) ? "month" : b.Interval.Trim().ToLowerInvariant(),
        string.IsNullOrWhiteSpace(b.Currency) ? "USD" : b.Currency.Trim().ToUpperInvariant(),
        string.IsNullOrWhiteSpace(b.BillingMode) ? "checkout" : b.BillingMode.Trim().ToLowerInvariant(),
        b.ContractStartsAt, b.ContractEndsAt, b.DaysUntilDue, string.IsNullOrWhiteSpace(b.BillingEmail) ? null : b.BillingEmail.Trim(),
        (b.Items ?? new()).Select(Item).ToList(),
        (b.Discounts ?? new()).Select(d => new AgreementDiscountInput(d.Key?.Trim() ?? "", d.Type?.Trim() ?? "", d.AmountOffMinor, d.PercentOff, d.Duration?.Trim() ?? "",
            d.Cycles, d.Start, d.StartsAt, d.Description)).ToList(),
        (b.PriceChanges ?? new()).Select(c => new AgreementPriceChangeInput(c.Key?.Trim() ?? "", c.EffectiveAt, (c.Items ?? new()).Select(Item).ToList())).ToList(),
        b.Reason ?? "", b.AcknowledgedEntitlements);

    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("agreements")]
    public async Task<IActionResult> List([FromQuery] Guid? orgId, [FromQuery] string? product, CancellationToken ct) =>
        Ok(await _agreements.ListAsync(orgId, string.IsNullOrWhiteSpace(product) ? null : product.Trim().ToLowerInvariant(), ct));

    /// <summary>Billing schedule preview before activation (validation + 12-month projection). Stores nothing.</summary>
    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpPost("agreements/preview")]
    public IActionResult Preview([FromBody] AgreementBody body) => Ok(_agreements.Preview(ToRequest(body), body.PreviewStartsAt));

    /// <summary>
    /// Effective entitlements of a prospective agreement as the real resolver computes them: granted / unlimited / explicitly disabled / explicitly 0 /
    /// unspecified, with the capabilities that need acknowledgement before activation. Stores nothing.
    /// </summary>
    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpPost("agreements/entitlement-preview")]
    public async Task<IActionResult> EntitlementPreview([FromBody] EntitlementPreviewBody body, CancellationToken ct) =>
        Ok(await _agreements.PreviewEntitlementsAsync(body.ProductCode, body.BasePlanKey,
            (body.Entitlements ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value.GetRawText()), ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("organizations/{orgId:guid}/agreements")]
    public async Task<IActionResult> Create(Guid orgId, [FromBody] AgreementBody body, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct) =>
        Ok(await _agreements.CreateAsync(orgId, ToRequest(body), idempotencyKey ?? "", Actor, ct));

    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("agreements/{id:guid}")]
    public async Task<IActionResult> Detail(Guid id, CancellationToken ct) => Ok(await _agreements.DetailAsync(id, ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("agreements/{id:guid}/checkout-link")]
    public async Task<IActionResult> CheckoutLink(Guid id, [FromBody] AgreementLinkRequestBody? body, CancellationToken ct) =>
        Ok(await _agreements.CheckoutLinkAsync(id, body?.BillingEmail, Actor, ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("agreements/{id:guid}/price-changes")]
    public async Task<IActionResult> AddPriceChange(Guid id, [FromBody] AgreementPriceChangeBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        Ok(await _agreements.AddPriceChangeAsync(id, new AgreementPriceChangeInput(body.Key?.Trim() ?? "", body.EffectiveAt, (body.Items ?? new()).Select(Item).ToList()),
            body.Reason ?? "", idempotencyKey ?? "", Actor, ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("agreements/{id:guid}/price-changes/{changeId:guid}/cancel")]
    public async Task<IActionResult> CancelPriceChange(Guid id, Guid changeId, [FromBody] ReasonBody body, CancellationToken ct) =>
        Ok(await _agreements.CancelPriceChangeAsync(id, changeId, body.Reason, Actor, ct));
}
