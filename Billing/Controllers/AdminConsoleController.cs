using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Admin;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Data;
using NexaApi.Billing.Services;

namespace NexaApi.Billing.Controllers;

public sealed record ProductCreateBody([Required, MaxLength(63)] string Code, [Required, MaxLength(200)] string Name, string? Description, [Required] string Reason);
public sealed record ProductUpdateBody(string? Name, string? Description, bool? IsActive, [Required] string Reason);
public sealed record PricePreviewBody([Required] string Interval, [Range(0, long.MaxValue)] long AmountMinor, string? Currency);
public sealed record MatrixBody([Required] string Product, [Required] List<MatrixChange> Changes, string? Reason);
public sealed record AddonPriceBody([Required] string Interval, [Range(0, long.MaxValue)] long AmountMinor, string? Currency, [Required] string Reason);
public sealed record AddonEntitlementsBody([Required] Dictionary<string, JsonElement> Entitlements, [Required] string Reason);
public sealed record ReasonBody([Required] string Reason);
public sealed record AdminPlanChangeBody([Required] string PlanKey, [Required] string Interval, string? Reason);
public sealed record CustomAgreementBody(
    [Required] string ProductCode, [Required, MaxLength(200)] string Name, string? BasePlanKey, Dictionary<string, JsonElement>? Entitlements,
    [Range(0, long.MaxValue)] long AmountMinor, string? Interval, string? Currency, string? BillingMode, DateTimeOffset? ContractStartsAt,
    DateTimeOffset? ContractEndsAt, int DaysUntilDue, [Required] string Reason, Dictionary<string, int>? Addons, string? BillingEmail);
public sealed record AgreementLinkBody([Required] string Product, [Required] string PlanKey, string? BillingEmail);

/// <summary>
/// Read models and audited operations of the Nexa billing administration console (v1/admin/billing).
/// Every route requires a billing permission; aggregates and pagination are computed server-side.
/// </summary>
[ApiController]
[Route("v1/admin/billing")]
[Authorize(Policy = BillingPermissions.ConsolePolicy)]
[EnableRateLimiting(BillingModule.AdminRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class AdminConsoleController : ControllerBase
{
    private readonly BillingConsoleService _console;
    private readonly BillingConsoleQueries _queries;
    private readonly BillingAccountService _account;
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;

    private readonly NexaApi.Billing.Agreements.AgreementService _agreements;

    public AdminConsoleController(BillingConsoleService console, BillingConsoleQueries queries, BillingAccountService account, BillingCatalogRepository catalog,
        OrgBillingRepository orgs, NexaApi.Billing.Agreements.AgreementService agreements)
    {
        _agreements = agreements;
        _console = console;
        _queries = queries;
        _account = account;
        _catalog = catalog;
        _orgs = orgs;
    }

    private string Actor => BillingActor.Of(HttpContext);
    private static string? Lower(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToLowerInvariant();
    private static string? Trim(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    // ------------------------------------------------------------------ identity
    /// <summary>Current administrator and effective billing permissions (drives the console navigation).</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me() => Ok(await _console.MeAsync(User));

    // ------------------------------------------------------------------ overview
    [Authorize(Policy = BillingPolicies.DashboardRead)]
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard([FromQuery] string? product, [FromQuery] string? status, [FromQuery] string? interval, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        Ok(await _console.DashboardAsync(Lower(product), Lower(status), Lower(interval), DateRange.Of(from, to, _console.Now), ct));

    // ------------------------------------------------------------------ products
    [Authorize(Policy = BillingPolicies.ProductsRead)]
    [HttpGet("products")]
    public async Task<IActionResult> Products(CancellationToken ct)
    {
        var products = await _queries.ProductSummariesAsync(ct);
        var mrr = RevenueMath.Summarize(await _queries.RecurringLinesAsync(null, null, null, ct));
        return Ok(products.Select(p => new { product = p, mrrMinor = mrr.ByProduct.FirstOrDefault(b => b.Key == (string)p.code)?.MrrMinor ?? 0 }));
    }

    [Authorize(Policy = BillingPolicies.ProductsManage)]
    [HttpPost("products")]
    public async Task<IActionResult> CreateProduct([FromBody] ProductCreateBody body, CancellationToken ct) =>
        Ok(await _console.CreateProductAsync(body.Code, body.Name, body.Description, body.Reason, Actor, ct));

    [Authorize(Policy = BillingPolicies.ProductsManage)]
    [HttpPatch("products/{code}")]
    public async Task<IActionResult> UpdateProduct(string code, [FromBody] ProductUpdateBody body, CancellationToken ct) =>
        Ok(await _console.UpdateProductAsync(code, body.Name, body.Description, body.IsActive, body.Reason, Actor, ct));

    // ------------------------------------------------------------------ plans
    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpGet("plans")]
    public async Task<IActionResult> Plans([FromQuery] string? product, CancellationToken ct) => Ok(await _queries.PlanSummariesAsync(Lower(product), false, ct));

    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpGet("plans/{planKey}")]
    public async Task<IActionResult> Plan(string planKey, CancellationToken ct) => Ok(await _console.PlanDetailAsync(planKey, ct));

    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpPost("plans/{planKey}/prices/preview")]
    public async Task<IActionResult> PricePreview(string planKey, [FromBody] PricePreviewBody body, CancellationToken ct) =>
        Ok(await _console.PricePreviewAsync(planKey, body.Interval, body.AmountMinor, string.IsNullOrWhiteSpace(body.Currency) ? "USD" : body.Currency, ct));

    // ------------------------------------------------------------------ feature matrix
    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpGet("products/{product}/matrix")]
    public async Task<IActionResult> Matrix(string product, CancellationToken ct) => Ok(await _console.MatrixAsync(product, ct));

    [Authorize(Policy = BillingPolicies.FeaturesManage)]
    [HttpPost("matrix/preview")]
    public async Task<IActionResult> MatrixPreview([FromBody] MatrixBody body, CancellationToken ct) => Ok(await _console.MatrixPreviewAsync(body.Product, body.Changes, ct));

    [Authorize(Policy = BillingPolicies.FeaturesManage)]
    [HttpPut("matrix")]
    public async Task<IActionResult> MatrixApply([FromBody] MatrixBody body, CancellationToken ct) =>
        Ok(await _console.MatrixApplyAsync(body.Product, body.Changes, body.Reason ?? "", Actor, ct));

    [Authorize(Policy = BillingPolicies.FeaturesManage)]
    [HttpPatch("features/{featureKey}/metadata")]
    public async Task<IActionResult> UpdateFeatureMetadata(string featureKey, [FromBody] FeatureMetadataUpdate body, CancellationToken ct) =>
        Ok(await _console.UpdateFeatureAsync(featureKey, body, Actor, ct));

    // ------------------------------------------------------------------ organizations
    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("organizations")]
    public async Task<IActionResult> Organizations([FromQuery] string? search, [FromQuery] string? product, [FromQuery] string? status, [FromQuery] string? plan,
        [FromQuery] string? sort, [FromQuery] string? dir, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _queries.OrganizationsAsync(Trim(search), Lower(product), Lower(status), Trim(plan), sort, dir, PageRequest.Of(page, pageSize), ct));

    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("organizations/{orgId:guid}")]
    public async Task<IActionResult> Organization(Guid orgId, CancellationToken ct) => Ok(await _console.OrganizationAsync(orgId, ct));

    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("organizations/{orgId:guid}/products/{product}/usage")]
    public async Task<IActionResult> OrganizationUsage(Guid orgId, string product, CancellationToken ct) => Ok(await _console.OrganizationUsageAsync(orgId, product, ct));

    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("organizations/{orgId:guid}/addons")]
    public async Task<IActionResult> OrganizationAddons(Guid orgId, [FromQuery] string? product, CancellationToken ct) =>
        Ok(await _queries.OrganizationAddonsAsync(orgId, Lower(product), ct));

    // ------------------------------------------------------------------ subscriptions
    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("subscriptions")]
    public async Task<IActionResult> Subscriptions([FromQuery] string? search, [FromQuery] string? product, [FromQuery] string? plan, [FromQuery] string? status,
        [FromQuery] string? interval, [FromQuery] string? sort, [FromQuery] string? dir, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _queries.SubscriptionsAsync(Trim(search), Lower(product), Trim(plan), Lower(status), Lower(interval), sort, dir, PageRequest.Of(page, pageSize), ct));

    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("subscriptions/{id:guid}")]
    public async Task<IActionResult> Subscription(Guid id, CancellationToken ct)
    {
        var sub = await _queries.SubscriptionAsync(id, ct) ?? throw BillingException.NotFound("Subscription not found.");
        Guid orgId = sub.orgId;
        string product = sub.productKey;
        Guid? planId = sub.planId;
        return Ok(new
        {
            subscription = sub,
            agreement = planId is null ? null : await _agreements.ForPlanAsync(planId.Value, ct),
            addons = await _queries.OrganizationAddonsAsync(orgId, product, ct),
            usage = await _console.OrganizationUsageAsync(orgId, product, ct),
            invoices = await _queries.InvoicesAsync(null, product, orgId, null, null, null, "date", "desc", PageRequest.Of(1, 20), ct),
            events = await _orgs.ListBillingEventsAsync(orgId, product, 100, ct),
        });
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpPost("organizations/{orgId:guid}/products/{product}/subscription/change/preview")]
    public async Task<IActionResult> PreviewChange(Guid orgId, string product, [FromBody] AdminPlanChangeBody body, CancellationToken ct) =>
        Ok(await _account.PreviewChangeAsync(orgId, product.ToLowerInvariant(), body.PlanKey, body.Interval, ct));

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("organizations/{orgId:guid}/products/{product}/subscription/change")]
    public async Task<IActionResult> ChangePlan(Guid orgId, string product, [FromBody] AdminPlanChangeBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw BillingException.BadRequest("An Idempotency-Key header is required.", "idempotency_key_required");
        var result = await _account.ChangePlanAsync(orgId, Actor, product.ToLowerInvariant(), body.PlanKey, body.Interval, idempotencyKey, ct);
        await _orgs.AddAuditAsync(orgId, "billing.subscription_plan_changed", "subscription", null, Actor,
            new { product, body.PlanKey, body.Interval, body.Reason, result, correlationId = HttpContext.CorrelationId() }, ct);
        return Ok(result);
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpDelete("organizations/{orgId:guid}/products/{product}/subscription/pending-change")]
    public async Task<IActionResult> CancelPendingChange(Guid orgId, string product, CancellationToken ct)
    {
        var result = await _account.CancelPendingChangeAsync(orgId, Actor, product.ToLowerInvariant(), ct);
        await _orgs.AddAuditAsync(orgId, "billing.subscription_pending_change_canceled", "subscription", null, Actor,
            new { product, correlationId = HttpContext.CorrelationId() }, ct);
        return Ok(result);
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("organizations/{orgId:guid}/products/{product}/subscription/cancel")]
    public async Task<IActionResult> Cancel(Guid orgId, string product, [FromBody] ReasonBody body, CancellationToken ct)
    {
        var result = await _account.CancelAsync(orgId, Actor, product.ToLowerInvariant(), ct);
        await _orgs.AddAuditAsync(orgId, "billing.subscription_cancel_requested", "subscription", null, Actor,
            new { product, body.Reason, correlationId = HttpContext.CorrelationId() }, ct);
        return Ok(result);
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("organizations/{orgId:guid}/products/{product}/subscription/reactivate")]
    public async Task<IActionResult> Reactivate(Guid orgId, string product, [FromBody] ReasonBody body, CancellationToken ct)
    {
        var result = await _account.ReactivateAsync(orgId, Actor, product.ToLowerInvariant(), ct);
        await _orgs.AddAuditAsync(orgId, "billing.subscription_reactivated", "subscription", null, Actor,
            new { product, body.Reason, correlationId = HttpContext.CorrelationId() }, ct);
        return Ok(result);
    }

    // ------------------------------------------------------------------ add-ons
    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpGet("addons")]
    public async Task<IActionResult> Addons([FromQuery] string? product, CancellationToken ct) => Ok(await _queries.AddonSummariesAsync(Lower(product), ct));

    [Authorize(Policy = BillingPolicies.AddonsManage)]
    [HttpPost("addons")]
    public async Task<IActionResult> CreateAddon([FromBody] AddonCreate body, CancellationToken ct) => Ok(await _console.CreateAddonAsync(body, Actor, ct));

    [Authorize(Policy = BillingPolicies.AddonsManage)]
    [HttpPatch("addons/{code}")]
    public async Task<IActionResult> UpdateAddon(string code, [FromBody] AddonUpdate body, CancellationToken ct) => Ok(await _console.UpdateAddonAsync(code, body, Actor, ct));

    [Authorize(Policy = BillingPolicies.AddonsManage)]
    [HttpPost("addons/{code}/prices")]
    public async Task<IActionResult> AddAddonPrice(string code, [FromBody] AddonPriceBody body, CancellationToken ct) =>
        Ok(await _console.AddAddonPriceAsync(code, body.Interval, body.AmountMinor, string.IsNullOrWhiteSpace(body.Currency) ? "USD" : body.Currency, body.Reason, Actor, ct));

    [Authorize(Policy = BillingPolicies.AddonsManage)]
    [HttpPut("addons/{code}/entitlements")]
    public async Task<IActionResult> SetAddonEntitlements(string code, [FromBody] AddonEntitlementsBody body, CancellationToken ct) =>
        Ok(await _console.SetAddonEntitlementsAsync(code, body.Entitlements, body.Reason, Actor, ct));

    // ------------------------------------------------------------------ custom agreements
    [Authorize(Policy = BillingPolicies.SubscriptionsRead)]
    [HttpGet("custom-agreements")]
    public async Task<IActionResult> CustomAgreements([FromQuery] string? product, CancellationToken ct) => Ok(await _queries.CustomAgreementsAsync(Lower(product), ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("organizations/{orgId:guid}/custom-agreements")]
    public async Task<IActionResult> CreateCustomAgreement(Guid orgId, [FromBody] CustomAgreementBody body, CancellationToken ct) =>
        Ok(await _console.CreateCustomAgreementAsync(orgId, new CustomSubscriptionRequest(body.ProductCode, body.Name, Trim(body.BasePlanKey),
                (body.Entitlements ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value.GetRawText()), body.AmountMinor,
                string.IsNullOrWhiteSpace(body.Interval) ? "month" : body.Interval, string.IsNullOrWhiteSpace(body.Currency) ? "USD" : body.Currency,
                string.IsNullOrWhiteSpace(body.BillingMode) ? "manual" : body.BillingMode, body.ContractStartsAt, body.ContractEndsAt,
                body.DaysUntilDue <= 0 ? 30 : body.DaysUntilDue, body.Reason),
            body.Addons, Trim(body.BillingEmail), Actor, ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("organizations/{orgId:guid}/custom-agreements/checkout-link")]
    public async Task<IActionResult> CustomAgreementLink(Guid orgId, [FromBody] AgreementLinkBody body, CancellationToken ct) =>
        Ok(await _console.CustomAgreementLinkAsync(orgId, body.Product, body.PlanKey, Trim(body.BillingEmail), Actor, ct));

    // ------------------------------------------------------------------ invoices
    [Authorize(Policy = BillingPolicies.InvoicesRead)]
    [HttpGet("invoices")]
    public async Task<IActionResult> Invoices([FromQuery] string? search, [FromQuery] string? product, [FromQuery] Guid? orgId, [FromQuery] string? status,
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? sort, [FromQuery] string? dir, [FromQuery] int? page,
        [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _queries.InvoicesAsync(Trim(search), Lower(product), orgId, Lower(status), from, to, sort, dir, PageRequest.Of(page, pageSize), ct));

    [Authorize(Policy = BillingPolicies.InvoicesRead)]
    [HttpGet("invoices/{id:guid}")]
    public async Task<IActionResult> Invoice(Guid id, CancellationToken ct) => Ok(await _console.InvoiceAsync(id, ct));

    // ------------------------------------------------------------------ AI usage
    private BillingConsoleQueries.AiFilter AiFilter(string? product, Guid? orgId, string? plan, string? provider, string? model, string? deployment, string? agent,
        string? operation, DateTimeOffset? from, DateTimeOffset? to) =>
        new(Lower(product), orgId, Trim(plan), Lower(provider), Trim(model), Trim(deployment), Trim(agent), Trim(operation), DateRange.Of(from, to, _console.Now));

    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("ai/usage")]
    public async Task<IActionResult> AiUsage([FromQuery] string? product, [FromQuery] Guid? orgId, [FromQuery] string? plan, [FromQuery] string? provider,
        [FromQuery] string? model, [FromQuery] string? deployment, [FromQuery] string? agent, [FromQuery] string? operation, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, CancellationToken ct)
    {
        var filter = AiFilter(product, orgId, plan, provider, model, deployment, agent, operation, from, to);
        return Ok(new
        {
            range = new { filter.Range.From, filter.Range.To },
            usage = await _queries.AiUsageAsync(filter, ct),
            approaching = (await _console.ApproachingLimitsAsync(filter.Product, ct))
                .Where(x => ((dynamic)x).feature is "ai.tokens.monthly" or "ai.budget.monthly").ToList(),
        });
    }

    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("ai/usage/events")]
    public async Task<IActionResult> AiUsageEvents([FromQuery] string? product, [FromQuery] Guid? orgId, [FromQuery] string? plan, [FromQuery] string? provider,
        [FromQuery] string? model, [FromQuery] string? deployment, [FromQuery] string? agent, [FromQuery] string? operation, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _queries.AiUsageEventsAsync(AiFilter(product, orgId, plan, provider, model, deployment, agent, operation, from, to), PageRequest.Of(page, pageSize), ct));

    // ------------------------------------------------------------------ AI pricing
    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("ai/pricing")]
    public async Task<IActionResult> AiPricing(CancellationToken ct) => Ok(await _console.ModelPricingAsync(ct));

    [Authorize(Policy = BillingPolicies.AiPricingManage)]
    [HttpPost("ai/model-pricing/{id:guid}/deactivate")]
    public async Task<IActionResult> DeactivatePricing(Guid id, [FromBody] ReasonBody body, CancellationToken ct) =>
        Ok(await _console.DeactivateModelPricingAsync(id, body.Reason, Actor, ct));

    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpPost("ai/cost-estimate")]
    public async Task<IActionResult> CostEstimate([FromBody] CostEstimateRequest body, CancellationToken ct) => Ok(await _console.EstimateCostAsync(body, ct));

    // ------------------------------------------------------------------ Stripe events
    [Authorize(Policy = BillingPolicies.StripeEventsRead)]
    [HttpGet("stripe/summary")]
    public async Task<IActionResult> StripeSummary([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct)
    {
        var settings = await _console.SettingsAsync(ct);
        return Ok(new { summary = await _queries.WebhookSummaryAsync(DateRange.Of(from, to, _console.Now), ct), settings });
    }

    [Authorize(Policy = BillingPolicies.StripeEventsRead)]
    [HttpGet("stripe/events")]
    public async Task<IActionResult> StripeEvents([FromQuery] string? search, [FromQuery] string? type, [FromQuery] string? status, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var result = await _queries.WebhookEventsAsync(Trim(search), Trim(type), Lower(status), from, to, PageRequest.Of(page, pageSize), ct);
        foreach (IDictionary<string, object?> row in result.Items) row["lastError"] = BillingConsoleService.SanitizeError(row["lastError"] as string);
        return Ok(result);
    }

    [Authorize(Policy = BillingPolicies.StripeEventsRead)]
    [HttpGet("stripe/events/{stripeEventId}")]
    public async Task<IActionResult> StripeEvent(string stripeEventId, CancellationToken ct) => Ok(await _console.WebhookEventAsync(stripeEventId, ct));

    // ------------------------------------------------------------------ audit & settings
    [Authorize(Policy = BillingPolicies.AuditRead)]
    [HttpGet("audit")]
    public async Task<IActionResult> Audit([FromQuery] string? search, [FromQuery] string? actor, [FromQuery] string? action, [FromQuery] Guid? orgId,
        [FromQuery] string? product, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] bool billingOnly = true, [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null, CancellationToken ct = default)
    {
        var result = await _queries.AuditAsync(Trim(search), Trim(actor), Trim(action), orgId, Lower(product), from, to, billingOnly, PageRequest.Of(page, pageSize), ct);
        return Ok(new { result.Items, result.Total, result.Page, result.PageSize, actions = await _queries.AuditActionsAsync(ct) });
    }

    [Authorize(Policy = BillingPolicies.SettingsManage)]
    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken ct) => Ok(await _console.SettingsAsync(ct));
}
