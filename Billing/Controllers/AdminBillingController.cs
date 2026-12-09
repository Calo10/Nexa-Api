using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Dtos;
using NexaApi.Billing.Services;
using NexaApi.Billing.Stripe;

namespace NexaApi.Billing.Controllers;

/// <summary>
/// CreativeOne administration (console → billing). Auth: a platform-admin token (permissions from dbo.platform_admins + grants)
/// or X-Nexa-Service-Key with scope billing.admin (all permissions; the operator may be relayed in X-Nexa-Actor).
/// Every route requires a specific billing permission (see BillingPermissions).
/// </summary>
[ApiController]
[Route("v1/admin/billing")]
[Authorize(Policy = BillingPermissions.ConsolePolicy)]
[EnableRateLimiting(BillingModule.AdminRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class AdminBillingController : ControllerBase
{
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly BillingAdminService _admin;
    private readonly EntitlementService _entitlements;
    private readonly UsageService _usage;
    private readonly CreditService _credits;
    private readonly CatalogSyncService _sync;
    private readonly WebhookEventStore _events;
    private readonly StripeWebhookProcessor _webhooks;
    private readonly BillingMaintenanceWorker? _maintenance;
    private readonly BillingAccountService _account;
    private readonly Microsoft.AspNetCore.Authorization.IAuthorizationService _authorization;

    public AdminBillingController(BillingCatalogRepository catalog, OrgBillingRepository orgs, BillingAdminService admin, EntitlementService entitlements,
        UsageService usage, CreditService credits, CatalogSyncService sync, WebhookEventStore events, StripeWebhookProcessor webhooks,
        IEnumerable<IHostedService> hosted, BillingAccountService account, Microsoft.AspNetCore.Authorization.IAuthorizationService authorization)
    {
        _account = account;
        _authorization = authorization;
        _catalog = catalog;
        _orgs = orgs;
        _admin = admin;
        _entitlements = entitlements;
        _usage = usage;
        _credits = credits;
        _sync = sync;
        _events = events;
        _webhooks = webhooks;
        _maintenance = hosted.OfType<BillingMaintenanceWorker>().FirstOrDefault();
    }

    private string Actor => BillingActor.Of(HttpContext);

    // ------------------------------------------------------------------ catalog
    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpGet("catalog")]
    public async Task<IActionResult> Catalog([FromQuery] string? product, CancellationToken ct)
    {
        var plans = await _catalog.ListPlansAsync(product, ct);
        var prices = await _catalog.ListPlanPricesAsync(plans.Select(p => p.Id), ct);
        var values = await _catalog.GetPlanValuesForPlansAsync(plans.Select(p => p.Id), ct);
        var addons = await _catalog.ListAddonsAsync(product, ct);
        var addonPrices = await _catalog.ListAddonPricesAsync(addons.Select(a => a.Id), ct);
        return Ok(new
        {
            products = await _catalog.ListProductsAsync(false, ct),
            plans = plans.Select(p => new
            {
                plan = p,
                prices = prices.Where(x => x.PlanId == p.Id),
                entitlements = values.Where(v => v.PlanId == p.Id).ToDictionary(v => v.FeatureKey, v => v.ValueJson),
            }),
            addons = addons.Select(a => new { addon = a, prices = addonPrices.Where(x => x.AddonId == a.Id) }),
        });
    }

    [Authorize(Policy = BillingPolicies.PlansRead)]
    [HttpGet("products/{product}/features")]
    public async Task<IActionResult> Features(string product, CancellationToken ct) => Ok(await _catalog.ListFeaturesAsync(product.ToLowerInvariant(), ct));

    [Authorize(Policy = BillingPolicies.FeaturesManage)]
    [HttpPatch("features/{featureKey}")]
    public async Task<IActionResult> UpdateFeature(string featureKey, [FromBody] UpdateFeatureRequest body, CancellationToken ct)
    {
        await _admin.UpdateFeatureAsync(featureKey, body.RolloutStatus, body.IsCustomerVisible, body.DisplayName, Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.PlansManage)]
    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan([FromBody] CreatePlanRequest body, CancellationToken ct)
    {
        var id = await _admin.CreatePlanAsync(body.ProductCode.ToLowerInvariant(), body.Key, body.Name, body.Description, body.TierRank, body.TrialDays, body.IsPublic,
            BillingViews.ToJsonStrings(body.Entitlements), Actor, ct);
        return Ok(new { id });
    }

    [Authorize(Policy = BillingPolicies.PlansManage)]
    [HttpPatch("plans/{planKey}")]
    public async Task<IActionResult> UpdatePlan(string planKey, [FromBody] UpdatePlanRequest body, CancellationToken ct)
    {
        await _admin.UpdatePlanAsync(planKey, body.Name, body.Description, body.IsActive, body.IsPublic, body.TierRank, body.TrialDays, Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.FeaturesManage)]
    [HttpPut("plans/{planKey}/entitlements")]
    public async Task<IActionResult> SetPlanEntitlements(string planKey, [FromBody] PlanEntitlementsRequest body, CancellationToken ct)
    {
        await _admin.SetPlanEntitlementsAsync(planKey, BillingViews.ToJsonStrings(body.Entitlements), Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.PlansManage)]
    [HttpPost("plans/{planKey}/prices")]
    public async Task<IActionResult> AddPrice(string planKey, [FromBody] AddPriceRequest body, CancellationToken ct) =>
        Ok(await _admin.AddPlanPriceAsync(planKey, body.Interval, string.IsNullOrWhiteSpace(body.Currency) ? "USD" : body.Currency, body.AmountMinor, body.IsPublic, Actor, ct));

    /// <summary>Pushes plans / add-on prices to Stripe. dryRun defaults to true: nothing is created unless dryRun=false.</summary>
    [Authorize(Policy = BillingPolicies.PlansManage)]
    [HttpPost("catalog/sync")]
    public async Task<IActionResult> SyncCatalog([FromQuery] string? product, [FromQuery] bool dryRun = true,
        [FromQuery] bool includeUnpublished = false, CancellationToken ct = default)
    {
        // Preparing unpublished plans is scoped to one product, so a whole-catalog sync never touches draft plans by accident.
        if (includeUnpublished && string.IsNullOrWhiteSpace(product))
            throw new BillingException(400, "product_required", "includeUnpublished requires a product.");
        var actions = await _sync.SyncAsync(product?.ToLowerInvariant(), dryRun, ct, includeUnpublished);
        if (!dryRun) await _orgs.AddAuditAsync(null, "billing.catalog_synced", "stripe_catalog", null, Actor, new { product, includeUnpublished, actions }, ct);
        return Ok(new { dryRun, includeUnpublished, actions });
    }

    // ------------------------------------------------------------------ organizations
    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("orgs/{orgId:guid}")]
    public async Task<IActionResult> Org(Guid orgId, CancellationToken ct)
    {
        var org = await _orgs.GetOrganizationAsync(orgId, ct) ?? throw BillingException.NotFound("Organization not found.");
        var subs = await _orgs.ListSubscriptionsAsync(orgId, ct);
        return Ok(new
        {
            organization = org,
            customer = await _orgs.GetCustomerAsync(orgId, ct),
            subscriptions = subs.Select(s => BillingViews.Subscription(s, includeInternal: true)),
            overrides = await _orgs.ListOverridesAsync(orgId, null, ct),
            invoices = await _orgs.ListInvoicesAsync(orgId, 20, ct),
            events = await _orgs.ListBillingEventsAsync(orgId, null, 50, ct),
        });
    }

    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("orgs/{orgId:guid}/products/{product}/entitlements")]
    public async Task<IActionResult> OrgEntitlements(Guid orgId, string product, CancellationToken ct) =>
        Ok(BillingViews.Entitlements(await _entitlements.GetAsync(orgId, product, fresh: true, ct), customerView: false));

    [Authorize(Policy = BillingPolicies.OverridesManage)]
    [HttpPut("orgs/{orgId:guid}/products/{product}/overrides/{featureKey}")]
    public async Task<IActionResult> SetOverride(Guid orgId, string product, string featureKey, [FromBody] OverrideRequest body, CancellationToken ct)
    {
        await _admin.SetOverrideAsync(orgId, product.ToLowerInvariant(), featureKey, OverrideInput.Raw(body.Value), body.EffectiveFrom, body.ExpiresAt, body.Reason, Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.OverridesManage)]
    [HttpDelete("orgs/{orgId:guid}/products/{product}/overrides/{featureKey}")]
    public async Task<IActionResult> DeleteOverride(Guid orgId, string product, string featureKey, CancellationToken ct)
    {
        await _admin.DeleteOverrideAsync(orgId, product.ToLowerInvariant(), featureKey, Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.OrganizationsSuspend)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/suspend")]
    public async Task<IActionResult> Suspend(Guid orgId, string product, [FromBody] SuspendRequest body, CancellationToken ct)
    {
        await _admin.SuspendAsync(orgId, product.ToLowerInvariant(), true, body.Reason, Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.OrganizationsSuspend)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/unsuspend")]
    public async Task<IActionResult> Unsuspend(Guid orgId, string product, CancellationToken ct)
    {
        await _admin.SuspendAsync(orgId, product.ToLowerInvariant(), false, null, Actor, ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsAssign)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/manual-plan")]
    public async Task<IActionResult> ManualPlan(Guid orgId, string product, [FromBody] ManualPlanRequest body, CancellationToken ct)
    {
        // subscriptions.assign alone may only assign approved commercial plans; subscriptions.manage may assign any plan.
        if (!(await _authorization.AuthorizeAsync(User, BillingPolicies.SubscriptionsManage)).Succeeded)
            await _admin.EnsureApprovedPlanAsync(product.ToLowerInvariant(), body.PlanKey, ct);
        return Ok(await _admin.AssignManualPlanAsync(orgId, product.ToLowerInvariant(), body.PlanKey, body.Interval, body.Status, body.PeriodEnd, body.ContractStartsAt,
            body.ContractEndsAt, body.Reason, Actor, ct));
    }

    /// <summary>Sets a recurring add-on for an org (published or not; manual subscriptions without Stripe). Quantity 0 removes it.</summary>
    [Authorize(Policy = BillingPolicies.AddonsManage)]
    [HttpPut("orgs/{orgId:guid}/products/{product}/addons/{addonCode}")]
    public async Task<IActionResult> SetAddon(Guid orgId, string product, string addonCode, [FromBody] RecurringAddonRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        Ok(await _account.SetRecurringAddonAsync(orgId, Actor, product.ToLowerInvariant(), addonCode, body.Quantity, true,
            string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey, ct));

    [Authorize(Policy = BillingPolicies.CustomAgreementsManage)]
    [HttpPost("orgs/{orgId:guid}/custom-subscriptions")]
    public async Task<IActionResult> CustomSubscription(Guid orgId, [FromBody] CustomSubscriptionBody body, CancellationToken ct) =>
        Ok(await _admin.CreateCustomSubscriptionAsync(orgId, new CustomSubscriptionRequest(body.ProductCode, body.Name, body.BasePlanKey,
            BillingViews.ToJsonStrings(body.Entitlements), body.AmountMinor, string.IsNullOrWhiteSpace(body.Interval) ? "month" : body.Interval,
            string.IsNullOrWhiteSpace(body.Currency) ? "USD" : body.Currency, string.IsNullOrWhiteSpace(body.BillingMode) ? "manual" : body.BillingMode,
            body.ContractStartsAt, body.ContractEndsAt, body.DaysUntilDue <= 0 ? 30 : body.DaysUntilDue, body.Reason), Actor, ct));

    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("orgs/{orgId:guid}/products/{product}/credits")]
    public async Task<IActionResult> Credits(Guid orgId, string product, CancellationToken ct) => Ok(new
    {
        grants = (await _credits.ListGrantsAsync(orgId, product.ToLowerInvariant(), ct)).Select(BillingViews.Grant),
        transactions = await _credits.ListTransactionsAsync(orgId, product.ToLowerInvariant(), 100, ct),
    });

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/credits")]
    public async Task<IActionResult> GrantCredits(Guid orgId, string product, [FromBody] CreditGrantRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw BillingException.BadRequest("An Idempotency-Key header is required.", "idempotency_key_required");
        var grant = await _credits.GrantAdjustmentAsync(orgId, product.ToLowerInvariant(), body.CreditType, body.Amount, body.CostBudgetUsd, body.ExpiresAt,
            body.Reason, Actor, $"admin:{idempotencyKey}", ct);
        return grant is null ? Ok(new { replayed = true }) : Ok(BillingViews.Grant(grant));
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/usage/adjust")]
    public async Task<IActionResult> AdjustUsage(Guid orgId, string product, [FromBody] UsageAdjustRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        await _usage.AdjustAsync(orgId, product.ToLowerInvariant(), body.FeatureKey, body.Delta, body.Reason, Actor, $"admin-adjust:{idempotencyKey}", ct);
        return NoContent();
    }

    [Authorize(Policy = BillingPolicies.SubscriptionsManage)]
    [HttpPost("orgs/{orgId:guid}/products/{product}/usage/reconcile")]
    public async Task<IActionResult> Reconcile(Guid orgId, string product, [FromQuery] bool fix = false, CancellationToken ct = default) =>
        Ok(new { fix, drift = await _usage.ReconcileAsync(orgId, product.ToLowerInvariant(), fix, Actor, ct) });

    [Authorize(Policy = BillingPolicies.OrganizationsRead)]
    [HttpGet("orgs/{orgId:guid}/events")]
    public async Task<IActionResult> Events(Guid orgId, [FromQuery] string? product, [FromQuery] int take = 100, CancellationToken ct = default) =>
        Ok(await _orgs.ListBillingEventsAsync(orgId, product, Math.Clamp(take, 1, 500), ct));

    // ------------------------------------------------------------------ AI pricing
    [Authorize(Policy = BillingPolicies.AiUsageRead)]
    [HttpGet("ai/model-pricing")]
    public async Task<IActionResult> ModelPricing(CancellationToken ct) => Ok(await _catalog.ListModelPricingAsync(ct));

    /// <summary>Adds a pricing version (closes the previous one at EffectiveFrom). Prices must come from the provider's official price list.</summary>
    [Authorize(Policy = BillingPolicies.AiPricingManage)]
    [HttpPost("ai/model-pricing")]
    public async Task<IActionResult> AddModelPricing([FromBody] ModelPricingRequest body, CancellationToken ct)
    {
        var id = await _admin.AddModelPricingAsync(new ModelPricingRow
        {
            Provider = body.Provider, Model = body.Model, Deployment = body.Deployment, Currency = body.Currency,
            InputPricePerMillion = body.InputPricePerMillion, OutputPricePerMillion = body.OutputPricePerMillion,
            CachedInputPricePerMillion = body.CachedInputPricePerMillion, InputWeight = body.InputWeight, OutputWeight = body.OutputWeight,
            CachedInputWeight = body.CachedInputWeight, EffectiveFrom = body.EffectiveFrom ?? default, Notes = body.Notes,
        }, Actor, ct);
        return Ok(new { id });
    }

    // ------------------------------------------------------------------ Stripe events & maintenance
    [Authorize(Policy = BillingPolicies.StripeEventsRead)]
    [HttpGet("webhooks/events")]
    public async Task<IActionResult> WebhookEvents([FromQuery] string? status, [FromQuery] string? type, [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var rows = await _events.ListAsync(status, type, Math.Clamp(take, 1, 500), ct);
        return Ok(rows.Select(r => new
        {
            r.StripeEventId, r.Type, r.Livemode, r.Status, r.Attempts, r.LastError, r.OrgId, r.StripeCreatedAt, r.ReceivedAt, r.ProcessedAt,
        }));
    }

    [Authorize(Policy = BillingPolicies.StripeEventsReplay)]
    [HttpPost("webhooks/events/{stripeEventId}/replay")]
    public async Task<IActionResult> Replay(string stripeEventId, [FromQuery] bool force = true, CancellationToken ct = default)
    {
        var outcome = await _webhooks.ReplayAsync(stripeEventId, force, ct);
        await _orgs.AddAuditAsync(outcome.OrgId, "billing.webhook_replayed", "stripe_event", null, Actor, new { stripeEventId, outcome.Status }, ct);
        return Ok(outcome);
    }

    [Authorize(Policy = BillingPolicies.SettingsManage)]
    [HttpPost("maintenance/run")]
    public async Task<IActionResult> RunMaintenance(CancellationToken ct)
    {
        if (_maintenance is null) throw new BillingException(409, "maintenance_disabled", "The billing maintenance worker is disabled.");
        return Ok(await _maintenance.RunOnceAsync(ct));
    }
}

/// <summary>Turns the optional JSON value of an override request into text, rejecting what cannot be a value (client error, never a 500).</summary>
public static class OverrideInput
{
    public static string Raw(System.Text.Json.JsonElement value) => value.ValueKind switch
    {
        System.Text.Json.JsonValueKind.Undefined => throw BillingException.BadRequest("value is required, e.g. {\"limit\": 10} or {\"enabled\": true}."),
        System.Text.Json.JsonValueKind.Null => throw BillingException.BadRequest("value cannot be null."),
        _ => value.GetRawText(),
    };
}
