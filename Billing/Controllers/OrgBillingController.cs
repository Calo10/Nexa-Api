using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Dtos;
using NexaApi.Billing.Services;

namespace NexaApi.Billing.Controllers;

/// <summary>
/// Billing of the caller's organization (org from the Nexa JWT). Reads are open to every member;
/// purchases, changes, cancellation, invoices and the portal require an org role in Billing:BillingAdminRoles.
/// </summary>
[ApiController]
[Route("v1/billing/org")]
[Authorize]
[EnableRateLimiting(BillingModule.OrgRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class OrgBillingController : ControllerBase
{
    private readonly OrgBillingRepository _orgs;
    private readonly BillingCatalogRepository _catalog;
    private readonly EntitlementService _entitlements;
    private readonly UsageLedger _ledger;
    private readonly AiUsageService _ai;
    private readonly CreditService _credits;
    private readonly BillingAccountService _account;
    private readonly BillingOptions _options;
    private readonly NexaApi.Billing.Agreements.AgreementService? _agreements;

    public OrgBillingController(OrgBillingRepository orgs, BillingCatalogRepository catalog, EntitlementService entitlements, UsageLedger ledger,
        AiUsageService ai, CreditService credits, BillingAccountService account, IOptions<BillingOptions> options,
        NexaApi.Billing.Agreements.AgreementService? agreements = null)
    {
        _agreements = agreements;
        _orgs = orgs;
        _catalog = catalog;
        _entitlements = entitlements;
        _ledger = ledger;
        _ai = ai;
        _credits = credits;
        _account = account;
        _options = options.Value;
    }

    private OrgCaller Caller => OrgCaller.From(User) ?? throw BillingException.Forbidden("The token has no organization context.", "no_org_context");

    private OrgCaller BillingManager
    {
        get
        {
            var caller = Caller;
            if (!_options.BillingAdminRoles.Contains(caller.Role, StringComparer.OrdinalIgnoreCase))
                throw BillingException.Forbidden("Only organization owners or admins can manage billing.", "billing_role_required");
            return caller;
        }
    }

    [HttpGet("subscriptions")]
    public async Task<IActionResult> Subscriptions(CancellationToken ct)
    {
        var subs = await _orgs.ListSubscriptionsAsync(Caller.OrgId, ct);
        var result = new List<object>();
        foreach (var s in subs)
            result.Add(await SubscriptionView(s, ct));
        return Ok(result);
    }

    [HttpGet("products/{product}/subscription")]
    public async Task<IActionResult> Subscription(string product, CancellationToken ct)
    {
        var s = await _orgs.GetSubscriptionAsync(Caller.OrgId, product.ToLowerInvariant(), ct) ?? throw BillingException.NotFound("No subscription for this product.");
        return Ok(await SubscriptionView(s, ct));
    }

    /// <summary>Subscription view with the pending (scheduled) change resolved to its destination plan key and name.</summary>
    private async Task<object> SubscriptionView(SubscriptionRow s, CancellationToken ct)
    {
        var price = s.PendingPlanPriceId is { } pp ? await _catalog.GetPlanPriceAsync(pp, ct) : null;
        var plan = price is null ? null : await _catalog.GetPlanAsync(price.PlanId, ct);
        return BillingViews.Subscription(s, price, pendingPlan: plan);
    }

    [HttpGet("products/{product}/entitlements")]
    public async Task<IActionResult> Entitlements(string product, CancellationToken ct) =>
        Ok(BillingViews.Entitlements(await _entitlements.GetAsync(Caller.OrgId, product, fresh: false, ct), customerView: true));

    [HttpGet("products/{product}/usage")]
    public async Task<IActionResult> Usage(string product, CancellationToken ct)
    {
        product = product.ToLowerInvariant();
        var ent = await _entitlements.GetAsync(Caller.OrgId, product, fresh: false, ct);
        var consumption = ent.Features.Values.Where(f => f.IsCustomerVisible && f.ValueType is FeatureValueType.Consumption or FeatureValueType.Capacity)
            .ToDictionary(f => f.Key, f => (object)new { type = f.ValueType, limit = f.Unlimited ? null : f.Limit, unlimited = f.Unlimited, used = f.Used, reserved = f.Reserved, remaining = f.Remaining, unit = f.Unit });
        var credits = await _credits.GetBalanceAsync(Caller.OrgId, product, CreditTypes.AiTokens, ct);
        var history = await _ledger.GetCounterHistoryAsync(Caller.OrgId, product, 6, ct);
        return Ok(new
        {
            period = ent.CurrentPeriod is { } p ? new { start = p.Start, end = p.End } : null,
            features = consumption,
            credits = new { aiTokens = new { available = credits.Available, reserved = credits.Reserved, nextExpiry = credits.NextExpiry } },
            history = history.GroupBy(h => h.PeriodStart).Select(g => new
            {
                periodStart = g.Key,
                features = g.Where(x => ent.Features.TryGetValue(FeatureKeys.Short(product, x.FeatureKey), out var f) && f.IsCustomerVisible)
                    .ToDictionary(x => FeatureKeys.Short(product, x.FeatureKey), x => x.Used),
            }),
        });
    }

    [HttpGet("products/{product}/ai/usage")]
    public async Task<IActionResult> AiUsage(string product, CancellationToken ct)
    {
        product = product.ToLowerInvariant();
        var credits = await _credits.GetBalanceAsync(Caller.OrgId, product, CreditTypes.AiTokens, ct);
        var summary = await _ai.GetCustomerSummaryAsync(Caller.OrgId, product, credits.Available, ct);
        return Ok(summary);
    }

    [HttpGet("products/{product}/credits")]
    public async Task<IActionResult> Credits(string product, CancellationToken ct)
    {
        var caller = Caller;
        var grants = await _credits.ListGrantsAsync(caller.OrgId, product.ToLowerInvariant(), ct);
        return Ok(grants.Select(BillingViews.Grant));
    }

    /// <summary>
    /// Customer view of the negotiated agreement behind the current subscription (billing role): contracted line items, discounts with their
    /// status, promotional and standard totals, scheduled price changes and negotiated entitlements. 404 when there is no agreement.
    /// Internal notes, authorship, audit and payment-provider identifiers are never returned.
    /// </summary>
    [HttpGet("products/{product}/agreement")]
    public async Task<IActionResult> Agreement(string product, CancellationToken ct)
    {
        var caller = BillingManager;
        var view = _agreements is null ? null : await _agreements.CustomerViewAsync(caller.OrgId, product.ToLowerInvariant(), ct);
        return view is null ? throw new BillingException(404, "no_agreement", "No negotiated agreement for this product.") : Ok(view);
    }

    /// <summary>
    /// Starts the private Stripe Checkout of the organization's pending Enterprise agreement. The session is created on demand (links are never stored),
    /// only for an owner / billing administrator, only for the caller's organization, and any earlier open session is expired first.
    /// </summary>
    [HttpPost("products/{product}/agreement/checkout")]
    public async Task<IActionResult> AgreementCheckout(string product, [FromBody] AgreementCheckoutRequest? body, CancellationToken ct)
    {
        var caller = BillingManager;
        if (_agreements is null) throw BillingException.NotFound("Agreements are not available.");
        return Ok(await _agreements.CustomerCheckoutAsync(caller.OrgId, product.ToLowerInvariant(), $"user:{caller.UserId}", body?.SuccessUrl, body?.CancelUrl, ct));
    }

    [HttpGet("invoices")]
    public async Task<IActionResult> Invoices([FromQuery] int take = 50, CancellationToken ct = default)
    {
        var caller = BillingManager;
        var invoices = await _orgs.ListInvoicesAsync(caller.OrgId, Math.Clamp(take, 1, 100), ct);
        return Ok(invoices.Select(i => new
        {
            id = i.Id, product = i.ProductKey, number = i.Number, status = i.Status, currency = i.Currency, amountDueMinor = i.AmountDueMinor,
            amountPaidMinor = i.AmountPaidMinor, hostedInvoiceUrl = i.HostedInvoiceUrl, invoicePdfUrl = i.InvoicePdfUrl,
            periodStart = i.PeriodStart, periodEnd = i.PeriodEnd, createdAt = i.StripeCreatedAt,
        }));
    }

    [HttpPost("products/{product}/checkout/subscription")]
    public async Task<IActionResult> SubscriptionCheckout(string product, [FromBody] SubscriptionCheckoutRequest body, CancellationToken ct)
    {
        var caller = BillingManager;
        var result = await _account.StartSubscriptionCheckoutAsync(caller.OrgId, caller.UserId, caller.Email, product.ToLowerInvariant(), body.PlanKey, body.Interval,
            body.SuccessUrl, body.CancelUrl, ct);
        return Ok(new { checkoutId = result.CheckoutId, url = result.Url });
    }

    [HttpPost("products/{product}/checkout/addon")]
    public async Task<IActionResult> AddonCheckout(string product, [FromBody] AddonCheckoutRequest body, CancellationToken ct)
    {
        var caller = BillingManager;
        var result = await _account.StartAddonCheckoutAsync(caller.OrgId, caller.UserId, caller.Email, product.ToLowerInvariant(), body.AddonCode, body.Quantity,
            body.SuccessUrl, body.CancelUrl, ct);
        return Ok(new { checkoutId = result.CheckoutId, url = result.Url });
    }

    [HttpPost("portal-session")]
    public async Task<IActionResult> Portal([FromBody] PortalSessionRequest? body, CancellationToken ct)
    {
        var caller = BillingManager;
        return Ok(new { url = await _account.CreatePortalSessionAsync(caller.OrgId, body?.ReturnUrl, ct, body?.Product?.Trim().ToLowerInvariant()) });
    }

    [HttpPost("products/{product}/subscription/change/preview")]
    public async Task<IActionResult> PreviewChange(string product, [FromBody] PlanChangeRequest body, CancellationToken ct)
    {
        var caller = BillingManager;
        return Ok(await _account.PreviewChangeAsync(caller.OrgId, product.ToLowerInvariant(), body.PlanKey, body.Interval, ct));
    }

    [HttpPost("products/{product}/subscription/change")]
    public async Task<IActionResult> Change(string product, [FromBody] PlanChangeRequest body, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var caller = BillingManager;
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            throw BillingException.BadRequest("An Idempotency-Key header (max 100 chars) is required.", "idempotency_key_required");
        return Ok(await _account.ChangePlanAsync(caller.OrgId, $"user:{caller.UserId}", product.ToLowerInvariant(), body.PlanKey, body.Interval, idempotencyKey, ct));
    }

    [HttpDelete("products/{product}/subscription/pending-change")]
    public async Task<IActionResult> CancelPendingChange(string product, CancellationToken ct)
    {
        var caller = BillingManager;
        return Ok(await _account.CancelPendingChangeAsync(caller.OrgId, $"user:{caller.UserId}", product.ToLowerInvariant(), ct));
    }

    /// <summary>Sets the quantity of a published recurring add-on (0 removes it). Requires an Idempotency-Key.</summary>
    [HttpPut("products/{product}/subscription/addons/{addonCode}")]
    public async Task<IActionResult> SetAddon(string product, string addonCode, [FromBody] RecurringAddonRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var caller = BillingManager;
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            throw BillingException.BadRequest("An Idempotency-Key header (max 100 chars) is required.", "idempotency_key_required");
        return Ok(await _account.SetRecurringAddonAsync(caller.OrgId, $"user:{caller.UserId}", product.ToLowerInvariant(), addonCode, body.Quantity, false,
            idempotencyKey, ct));
    }

    /// <summary>Preview of a recurring add-on quantity change (billing role): unit price, interval, proration due now. Changes nothing.</summary>
    [HttpPost("products/{product}/subscription/addons/{addonCode}/preview")]
    public async Task<IActionResult> PreviewAddon(string product, string addonCode, [FromBody] RecurringAddonRequest body, CancellationToken ct)
    {
        var caller = BillingManager;
        return Ok(await _account.PreviewRecurringAddonAsync(caller.OrgId, product.ToLowerInvariant(), addonCode, body.Quantity, ct));
    }

    /// <summary>Active recurring add-ons of the organization's subscription.</summary>
    [HttpGet("products/{product}/addons")]
    public async Task<IActionResult> Addons(string product, CancellationToken ct) =>
        Ok(await _account.ListOrgAddonsAsync(Caller.OrgId, product.ToLowerInvariant(), ct));

    [HttpPost("products/{product}/subscription/cancel")]
    public async Task<IActionResult> Cancel(string product, CancellationToken ct)
    {
        var caller = BillingManager;
        return Ok(await _account.CancelAsync(caller.OrgId, $"user:{caller.UserId}", product.ToLowerInvariant(), ct));
    }

    [HttpPost("products/{product}/subscription/reactivate")]
    public async Task<IActionResult> Reactivate(string product, CancellationToken ct)
    {
        var caller = BillingManager;
        return Ok(await _account.ReactivateAsync(caller.OrgId, $"user:{caller.UserId}", product.ToLowerInvariant(), ct));
    }
}
