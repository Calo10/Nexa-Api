using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Stripe;

namespace NexaApi.Billing.Services;

public sealed record CheckoutResult(Guid CheckoutId, string StripeSessionId, string Url);

public sealed record ChangePreview(string Kind, string EffectiveAt, DateTimeOffset? EffectiveDate, string FromPlan, string? FromInterval, string ToPlan,
    string ToInterval, long? AmountDueNowMinor, string? Currency, IReadOnlyList<object>? Lines);

/// <summary>Customer-facing billing operations for an organization (checkout, portal, plan changes, cancellation).</summary>
public class BillingAccountService
{
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly EntitlementService _entitlements;
    private readonly IStripeGateway _stripe;
    private readonly StripeSubscriptionSync _sync;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<BillingAccountService> _logger;

    public BillingAccountService(BillingCatalogRepository catalog, OrgBillingRepository orgs, EntitlementService entitlements, IStripeGateway stripe,
        StripeSubscriptionSync sync, IOptions<BillingOptions> options, TimeProvider clock, ILogger<BillingAccountService> logger)
    {
        _catalog = catalog;
        _orgs = orgs;
        _entitlements = entitlements;
        _stripe = stripe;
        _sync = sync;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    // ================================================================== checkout
    public async Task<CheckoutResult> StartSubscriptionCheckoutAsync(Guid orgId, Guid userId, string? userEmail, string product, string planKey, string interval,
        string? successUrl, string? cancelUrl, CancellationToken ct)
    {
        var org = await RequireOrgAsync(orgId, ct);
        var (plan, price) = await ResolvePublicPriceAsync(product, planKey, interval, orgId, ct);

        var existing = await _orgs.GetSubscriptionAsync(orgId, product, ct);
        // A card-less trial (active or expired) converts through a normal Checkout; paid access starts only with Stripe's confirmation.
        if (existing is not null && !existing.IsCardlessTrial && SubscriptionStatus.Live.Contains(existing.Status) && existing.Status != SubscriptionStatus.Incomplete)
            throw BillingException.Conflict("The organization already has a subscription for this product. Use the plan change endpoint instead.", "subscription_exists");

        var success = ValidateRedirect(successUrl ?? DefaultRedirect(product, r => r.CheckoutSuccessUrl, _options.Stripe.CheckoutSuccessUrl), "successUrl");
        var cancel = ValidateRedirect(cancelUrl ?? DefaultRedirect(product, r => r.CheckoutCancelUrl, _options.Stripe.CheckoutCancelUrl), "cancelUrl");
        var customer = await EnsureCustomerAsync(orgId, org.Name, userEmail, ct);

        var checkoutId = await _orgs.CreateCheckoutSessionAsync(orgId, product, "subscription", price.Id, null, 1, userId, ct);
        var metadata = Metadata(orgId, product, checkoutId, userId);
        metadata["nexa_plan_price_id"] = price.Id.ToString();
        var session = await _stripe.CreateSubscriptionCheckoutAsync(customer.StripeCustomerId, price.StripePriceId!, existing is null ? plan.TrialDays : 0, metadata,
            success, cancel, $"nexa-checkout-{checkoutId}", ct);
        await _orgs.SetCheckoutStripeIdAsync(checkoutId, session.Id, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "checkout.created", null, new { checkoutId, plan = plan.Key, interval, priceVersion = price.Version }, $"user:{userId}", null, null, ct);
        return new CheckoutResult(checkoutId, session.Id, session.Url);
    }

    /// <summary>
    /// Stripe Checkout link for a private (custom agreement) plan of one organization, created by a platform administrator.
    /// Paid access is NOT granted here: the subscription becomes active only when Stripe confirms the payment (checkout.session.completed /
    /// customer.subscription.* webhooks). The link is never e-mailed by Nexa; the administrator shares it.
    /// </summary>
    public async Task<CheckoutResult> StartCustomAgreementCheckoutAsync(Guid orgId, string product, string planKey, string actor, string? billingEmail,
        CancellationToken ct)
    {
        var org = await RequireOrgAsync(orgId, ct);
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct);
        if (plan is null || !plan.IsCustom || plan.CustomOrgId != orgId || !string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase))
            throw BillingException.NotFound("Custom agreement not found for this organization.");
        var prices = await _catalog.ListPlanPricesAsync(new[] { plan.Id }, ct);
        var price = prices.Where(p => p.IsActive).OrderByDescending(p => p.Version).FirstOrDefault()
                    ?? throw BillingException.Conflict("The custom agreement has no active price.", "price_not_available");
        if (string.IsNullOrEmpty(price.StripePriceId)) throw BillingException.Conflict("The agreement price is not synchronized with Stripe yet.", "price_not_synced");

        var existing = await _orgs.GetSubscriptionAsync(orgId, product, ct);
        if (existing is not null && existing.BillingMode == "stripe" && SubscriptionStatus.Live.Contains(existing.Status) && existing.Status != SubscriptionStatus.Incomplete)
            throw BillingException.Conflict("The organization already has a live Stripe subscription for this product. Cancel it before activating the agreement.",
                "subscription_exists");

        var success = ValidateRedirect(DefaultRedirect(product, r => r.CheckoutSuccessUrl, _options.Stripe.CheckoutSuccessUrl), "successUrl");
        var cancel = ValidateRedirect(DefaultRedirect(product, r => r.CheckoutCancelUrl, _options.Stripe.CheckoutCancelUrl), "cancelUrl");
        var customer = await EnsureCustomerAsync(orgId, org.Name, billingEmail, ct);
        var checkoutId = await _orgs.CreateCheckoutSessionAsync(orgId, product, "subscription", price.Id, null, 1, null, ct);
        var metadata = new Dictionary<string, string>
        {
            ["nexa_org_id"] = orgId.ToString(), ["nexa_product"] = product, ["nexa_checkout_id"] = checkoutId.ToString(),
            ["nexa_plan_price_id"] = price.Id.ToString(), ["nexa_custom"] = "true",
        };
        var session = await _stripe.CreateSubscriptionCheckoutAsync(customer.StripeCustomerId, price.StripePriceId!, 0, metadata, success, cancel,
            $"nexa-checkout-{checkoutId}", ct);
        await _orgs.SetCheckoutStripeIdAsync(checkoutId, session.Id, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "checkout.created", null, new { checkoutId, plan = plan.Key, custom = true, priceVersion = price.Version },
            actor, null, null, ct);
        return new CheckoutResult(checkoutId, session.Id, session.Url);
    }

    public async Task<CheckoutResult> StartAddonCheckoutAsync(Guid orgId, Guid userId, string? userEmail, string product, string addonCode, int quantity,
        string? successUrl, string? cancelUrl, CancellationToken ct)
    {
        if (quantity is < 1 or > 100) throw BillingException.BadRequest("Quantity must be between 1 and 100.");
        var org = await RequireOrgAsync(orgId, ct);
        var addon = await _catalog.GetAddonByCodeAsync(addonCode, ct);
        if (addon is null || !addon.IsActive || !addon.IsPublic || !string.Equals(addon.ProductKey, product, StringComparison.OrdinalIgnoreCase))
            throw BillingException.NotFound($"Add-on '{addonCode}' is not available for {product}.");
        if (addon.Kind != "one_time_credit") throw BillingException.BadRequest("Only one-time credit add-ons can be bought through this endpoint.");

        // Add-ons need an active subscription whose plan includes the required feature (e.g. AI for AI Boost).
        var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
        if (!ctx.Access.IsFull)
            throw new BillingException(402, "subscription_required", "An active subscription is required to buy add-ons.", new { reason = ctx.Access.Reason });
        // Purchased credits need an eligible paid subscription: a free trial cannot buy (or later consume) packages.
        if (ctx.Subscription?.IsCardlessTrial == true)
            throw new BillingException(402, "subscription_required", "Add-ons are available with a paid subscription, not during the free trial.", new { reason = "trialing" });
        if (addon.RequiresFeatureKey is { } required && ctx.Entitlements.Get(FeatureKeys.Short(product, required)) is { Enabled: false })
            throw new BillingException(403, "feature_not_included", $"The current plan does not include '{FeatureKeys.Short(product, required)}'.");

        var price = (await _catalog.ListAddonPricesAsync(new[] { addon.Id }, ct)).FirstOrDefault(p => p.BillingInterval == BillingInterval.OneTime)
                    ?? throw BillingException.Conflict("The add-on has no active price.", "price_not_available");
        if (string.IsNullOrEmpty(price.StripePriceId)) throw BillingException.Conflict("The add-on price is not synchronized with Stripe yet.", "price_not_synced");

        var success = ValidateRedirect(successUrl ?? DefaultRedirect(product, r => r.CheckoutSuccessUrl, _options.Stripe.CheckoutSuccessUrl), "successUrl");
        var cancel = ValidateRedirect(cancelUrl ?? DefaultRedirect(product, r => r.CheckoutCancelUrl, _options.Stripe.CheckoutCancelUrl), "cancelUrl");
        var customer = await EnsureCustomerAsync(orgId, org.Name, userEmail, ct);

        var checkoutId = await _orgs.CreateCheckoutSessionAsync(orgId, product, "addon", null, price.Id, quantity, userId, ct);
        var metadata = Metadata(orgId, product, checkoutId, userId);
        metadata["nexa_addon_price_id"] = price.Id.ToString();
        metadata["nexa_addon"] = addon.Code;
        metadata["nexa_quantity"] = quantity.ToString();
        var session = await _stripe.CreatePaymentCheckoutAsync(customer.StripeCustomerId, price.StripePriceId, quantity, metadata, success, cancel,
            $"nexa-checkout-{checkoutId}", ct);
        await _orgs.SetCheckoutStripeIdAsync(checkoutId, session.Id, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "checkout.created", null, new { checkoutId, addon = addon.Code, quantity }, $"user:{userId}", null, null, ct);
        return new CheckoutResult(checkoutId, session.Id, session.Url);
    }

    public async Task<string> CreatePortalSessionAsync(Guid orgId, string? returnUrl, CancellationToken ct, string? product = null)
    {
        if (string.IsNullOrWhiteSpace(_options.Stripe.PortalConfigurationId))
            throw BillingException.Conflict("The billing portal is not configured yet. Contact support.", "portal_not_configured");
        var customer = await _orgs.GetCustomerAsync(orgId, ct) ?? throw BillingException.NotFound("The organization has no billing account yet.");
        var url = ValidateRedirect(returnUrl ?? DefaultRedirect(product, r => r.PortalReturnUrl, _options.Stripe.PortalReturnUrl), "returnUrl");
        return await _stripe.CreatePortalSessionAsync(customer.StripeCustomerId, url, _options.Stripe.PortalConfigurationId, ct);
    }

    // ================================================================== plan changes
    public async Task<ChangePreview> PreviewChangeAsync(Guid orgId, string product, string planKey, string interval, CancellationToken ct)
    {
        var (sub, current, targetPlan, targetPrice, kind) = await PrepareChangeAsync(orgId, product, planKey, interval, ct);
        if (kind == PlanChangeKind.Upgrade)
        {
            var preview = await _stripe.PreviewChangeAsync(sub.StripeCustomerId!, sub.StripeSubscriptionId!, sub.StripeSubscriptionItemId!, targetPrice.StripePriceId!,
                _options.Stripe.UpgradeProrationBehavior, ct);
            return new ChangePreview("upgrade", "immediately_after_payment", _clock.GetUtcNow(), sub.PlanKey, sub.BillingInterval, targetPlan.Key, targetPrice.BillingInterval,
                preview.AmountDueMinor, preview.Currency, preview.Lines.Select(l => (object)new { description = l.Description, amountMinor = l.AmountMinor }).ToList());
        }
        return new ChangePreview("downgrade", "period_end", sub.CurrentPeriodEnd, sub.PlanKey, sub.BillingInterval, targetPlan.Key, targetPrice.BillingInterval,
            0, current.Currency, null);
    }

    public async Task<object> ChangePlanAsync(Guid orgId, string actor, string product, string planKey, string interval, string idempotencyKey, CancellationToken ct)
    {
        var (sub, current, targetPlan, targetPrice, kind) = await PrepareChangeAsync(orgId, product, planKey, interval, ct);

        if (kind == PlanChangeKind.Upgrade)
        {
            // A pending downgrade is superseded by an upgrade: release the schedule first.
            if (sub.StripeScheduleId is not null) await _stripe.ReleaseScheduleAsync(sub.StripeScheduleId, ct);
            var updated = await _stripe.ChangeSubscriptionPriceAsync(sub.StripeSubscriptionId!, sub.StripeSubscriptionItemId!, targetPrice.StripePriceId!,
                _options.Stripe.UpgradeProrationBehavior, $"nexa-upgrade-{sub.Id}-{idempotencyKey}", ct);
            await _sync.ApplyAsync(updated, _clock.GetUtcNow(), null, ct);
            var pendingPayment = updated.PendingUpdate is not null;
            await _orgs.AddBillingEventAsync(orgId, product, pendingPayment ? "subscription.upgrade_pending_payment" : "subscription.upgraded", sub.Id,
                new { from = sub.PlanKey, fromInterval = sub.BillingInterval, to = targetPlan.Key, toInterval = targetPrice.BillingInterval }, actor, null, null, ct);
            return new
            {
                kind = "upgrade",
                status = pendingPayment ? "pending_payment" : "applied",
                latestInvoiceId = updated.LatestInvoiceId,
                message = pendingPayment
                    ? "The upgrade is applied once the proration invoice is paid. The current plan stays active meanwhile."
                    : "The upgrade is active.",
            };
        }

        var stripeSub = await _stripe.GetSubscriptionAsync(sub.StripeSubscriptionId!, ct);
        var scheduleId = await _stripe.ScheduleChangeAtPeriodEndAsync(stripeSub, sub.StripeSubscriptionItemId!, targetPrice.StripePriceId!, targetPrice.BillingInterval, ct);
        await _orgs.SetPendingChangeAsync(sub.Id, targetPrice.Id, sub.CurrentPeriodEnd, scheduleId, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "subscription.downgrade_scheduled", sub.Id,
            new { from = sub.PlanKey, to = targetPlan.Key, toInterval = targetPrice.BillingInterval, effectiveAt = sub.CurrentPeriodEnd, scheduleId }, actor, null, null, ct);
        EntitlementService.Invalidate(orgId);
        return new { kind = "downgrade", status = "scheduled", effectiveAt = sub.CurrentPeriodEnd };
    }

    public async Task<object> CancelPendingChangeAsync(Guid orgId, string actor, string product, CancellationToken ct)
    {
        var sub = await RequireStripeSubscriptionAsync(orgId, product, ct);
        if (sub.PendingPlanPriceId is null) throw BillingException.Conflict("There is no pending plan change.", "no_pending_change");
        if (sub.StripeScheduleId is not null) await _stripe.ReleaseScheduleAsync(sub.StripeScheduleId, ct);
        await _orgs.SetPendingChangeAsync(sub.Id, null, null, null, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "subscription.pending_change_canceled", sub.Id, new { }, actor, null, null, ct);
        EntitlementService.Invalidate(orgId);
        return new { status = "canceled" };
    }

    public async Task<object> CancelAsync(Guid orgId, string actor, string product, CancellationToken ct)
    {
        var sub = await RequireStripeSubscriptionAsync(orgId, product, ct);
        var updated = await _stripe.SetCancelAtPeriodEndAsync(sub.StripeSubscriptionId!, true, ct);
        await _sync.ApplyAsync(updated, _clock.GetUtcNow(), null, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "subscription.cancel_requested", sub.Id, new { effectiveAt = sub.CurrentPeriodEnd }, actor, null, null, ct);
        return new { status = "cancel_at_period_end", effectiveAt = sub.CurrentPeriodEnd };
    }

    public async Task<object> ReactivateAsync(Guid orgId, string actor, string product, CancellationToken ct)
    {
        var sub = await RequireStripeSubscriptionAsync(orgId, product, ct);
        if (!sub.CancelAtPeriodEnd) throw BillingException.Conflict("The subscription is not scheduled for cancellation.", "not_canceling");
        var updated = await _stripe.SetCancelAtPeriodEndAsync(sub.StripeSubscriptionId!, false, ct);
        await _sync.ApplyAsync(updated, _clock.GetUtcNow(), null, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "subscription.reactivated", sub.Id, new { }, actor, null, null, ct);
        return new { status = "active" };
    }

    // ================================================================== recurring add-ons
    /// <summary>
    /// Sets the quantity of a recurring add-on (0 removes it). Stripe subscriptions get an extra subscription item
    /// (increase: prorated and applied once paid; decrease/removal: immediate, prorated credit). Manual subscriptions are
    /// administered without Stripe. Removing capacity never deletes business data: products only stop creating new resources
    /// above the limit.
    /// </summary>
    public async Task<object> SetRecurringAddonAsync(Guid orgId, string actor, string product, string addonCode, int quantity, bool asAdmin,
        string idempotencyKey, CancellationToken ct)
    {
        if (quantity is < 0 or > 100) throw BillingException.BadRequest("Quantity must be between 0 and 100.");
        await RequireOrgAsync(orgId, ct);
        var addon = await _catalog.GetAddonByCodeAsync(addonCode, ct);
        if (addon is null || !addon.IsActive || !string.Equals(addon.ProductKey, product, StringComparison.OrdinalIgnoreCase) || (!addon.IsPublic && !asAdmin))
            throw BillingException.NotFound($"Add-on '{addonCode}' is not available for {product}.");
        if (addon.Kind != "recurring") throw BillingException.BadRequest("Only recurring add-ons can be added to a subscription; buy credit packs through checkout.");

        var sub = await _orgs.GetSubscriptionAsync(orgId, product, ct) ?? throw BillingException.NotFound("The organization has no subscription for this product.");
        if (quantity > 0 && sub.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Trialing))
            throw BillingException.Conflict($"Add-ons cannot be added while the subscription is {sub.Status}.", "subscription_not_active");
        if (addon.RequiresFeatureKey is { } required && quantity > 0)
        {
            var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
            if (ctx.Entitlements.Get(FeatureKeys.Short(product, required)) is { Enabled: false })
                throw new BillingException(403, "feature_not_included", $"The current plan does not include '{FeatureKeys.Short(product, required)}'.");
        }
        var current = await _orgs.GetActiveAddonAsync(orgId, product, addon.Id, ct);
        var previous = current?.Quantity ?? 0;
        if (previous == quantity) return new { addon = addon.Code, quantity, status = "unchanged" };

        if (sub.BillingMode == "manual" || sub.StripeSubscriptionId is null)
        {
            if (!asAdmin) throw BillingException.Conflict("This subscription is managed by CreativeOne. Contact your account manager.", "managed_subscription");
            var manualPrice = (await _catalog.ListAddonPricesAsync(new[] { addon.Id }, ct)).FirstOrDefault(p => p.BillingInterval == sub.BillingInterval)
                              ?? (await _catalog.ListAddonPricesAsync(new[] { addon.Id }, ct)).FirstOrDefault();
            await _orgs.SetManualAddonAsync(orgId, product, addon.Id, manualPrice?.Id, quantity, _clock.GetUtcNow(), ct);
            await AddonEventAsync(orgId, product, sub.Id, addon.Code, previous, quantity, "manual", actor, ct);
            EntitlementService.Invalidate(orgId);
            return new { addon = addon.Code, quantity, status = "applied", billing = "manual" };
        }

        if (!asAdmin) await RequireStripeSubscriptionAsync(orgId, product, ct);
        if (sub.PendingPlanPriceId is not null)
            throw BillingException.Conflict("Cancel the pending plan change before changing add-ons.", "pending_plan_change");
        // A schedule left over from an already applied downgrade (last phase, end_behavior=release) would not keep item changes: release it first.
        if (sub.StripeScheduleId is not null) await _stripe.ReleaseScheduleAsync(sub.StripeScheduleId, ct);
        var price = (await _catalog.ListAddonPricesAsync(new[] { addon.Id }, ct)).FirstOrDefault(p => p.BillingInterval == sub.BillingInterval && p.Currency == "USD");
        if (price is null)
            throw BillingException.Conflict($"The add-on has no {sub.BillingInterval}ly price; it can only be combined with matching plans.", "addon_interval_not_supported");
        if (string.IsNullOrEmpty(price.StripePriceId)) throw BillingException.Conflict("The add-on price is not synchronized with Stripe yet.", "price_not_synced");

        var increase = quantity > previous;
        var updated = await _stripe.SetSubscriptionItemQuantityAsync(sub.StripeSubscriptionId, current?.StripeSubscriptionItemId, price.StripePriceId, quantity,
            increase ? _options.Stripe.UpgradeProrationBehavior : "create_prorations", increase, $"nexa-addon-{sub.Id}-{addon.Code}-{idempotencyKey}", ct);
        await _sync.ApplyAsync(updated, _clock.GetUtcNow(), null, ct);
        var pendingPayment = updated.PendingUpdate is not null;
        await AddonEventAsync(orgId, product, sub.Id, addon.Code, previous, quantity, pendingPayment ? "pending_payment" : "stripe", actor, ct);
        return new { addon = addon.Code, quantity, status = pendingPayment ? "pending_payment" : "applied", billing = "stripe" };
    }

    /// <summary>
    /// Server-side preview of a recurring add-on quantity change (same validation as the change itself, nothing is modified): unit price,
    /// interval, amount due now (proration) and the invoice lines. Increases are charged immediately; decreases credit the next invoice.
    /// </summary>
    public async Task<object> PreviewRecurringAddonAsync(Guid orgId, string product, string addonCode, int quantity, CancellationToken ct)
    {
        if (quantity is < 0 or > 100) throw BillingException.BadRequest("Quantity must be between 0 and 100.");
        var addon = await _catalog.GetAddonByCodeAsync(addonCode, ct);
        if (addon is null || !addon.IsActive || !addon.IsPublic || !string.Equals(addon.ProductKey, product, StringComparison.OrdinalIgnoreCase))
            throw BillingException.NotFound($"Add-on '{addonCode}' is not available for {product}.");
        if (addon.Kind != "recurring") throw BillingException.BadRequest("Only recurring add-ons can be added to a subscription; buy credit packs through checkout.");
        var sub = await RequireStripeSubscriptionAsync(orgId, product, ct);
        if (quantity > 0 && sub.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Trialing))
            throw BillingException.Conflict($"Add-ons cannot be added while the subscription is {sub.Status}.", "subscription_not_active");
        if (sub.PendingPlanPriceId is not null)
            throw BillingException.Conflict("Cancel the pending plan change before changing add-ons.", "pending_plan_change");
        if (addon.RequiresFeatureKey is { } required && quantity > 0)
        {
            var ctx = await _entitlements.LoadContextAsync(orgId, product, ct);
            if (ctx.Entitlements.Get(FeatureKeys.Short(product, required)) is { Enabled: false })
                throw new BillingException(403, "feature_not_included", $"The current plan does not include '{FeatureKeys.Short(product, required)}'.");
        }
        var price = (await _catalog.ListAddonPricesAsync(new[] { addon.Id }, ct)).FirstOrDefault(p => p.BillingInterval == sub.BillingInterval && p.Currency == "USD")
                    ?? throw BillingException.Conflict($"The add-on has no {sub.BillingInterval}ly price; it can only be combined with matching plans.",
                        "addon_interval_not_supported");
        if (string.IsNullOrEmpty(price.StripePriceId)) throw BillingException.Conflict("The add-on price is not synchronized with Stripe yet.", "price_not_synced");
        var current = await _orgs.GetActiveAddonAsync(orgId, product, addon.Id, ct);
        var previous = current?.Quantity ?? 0;
        if (previous == quantity)
            return new { addon = addon.Code, currentQuantity = previous, quantity, interval = price.BillingInterval, currency = price.Currency,
                unitAmountMinor = price.UnitAmountMinor, amountDueNowMinor = 0L, effective = "unchanged", lines = Array.Empty<object>() };
        var increase = quantity > previous;
        var preview = await _stripe.PreviewItemQuantityAsync(sub.StripeCustomerId!, sub.StripeSubscriptionId!, current?.StripeSubscriptionItemId, price.StripePriceId,
            quantity, increase ? _options.Stripe.UpgradeProrationBehavior : "create_prorations", ct);
        return new
        {
            addon = addon.Code, currentQuantity = previous, quantity, interval = price.BillingInterval, currency = price.Currency,
            unitAmountMinor = price.UnitAmountMinor,
            // Increases are invoiced right away (payment required); decreases only credit the next invoice.
            amountDueNowMinor = increase ? preview.AmountDueMinor : 0L,
            effective = increase ? "immediately_after_payment" : "immediately",
            nextRenewalAt = sub.CurrentPeriodEnd,
            lines = preview.Lines.Select(l => (object)new { description = l.Description, amountMinor = l.AmountMinor }).ToList(),
        };
    }

    /// <summary>Active recurring add-ons of the organization's subscription (customer view: code, name, quantity, since).</summary>
    public async Task<object> ListOrgAddonsAsync(Guid orgId, string product, CancellationToken ct)
    {
        var rows = await _orgs.ListActiveAddonsAsync(orgId, product, _clock.GetUtcNow(), ct);
        var catalog = (await _catalog.ListAddonsAsync(product, ct)).ToDictionary(a => a.Id);
        return rows.Where(r => r.Quantity > 0).Select(r => new
        {
            code = r.AddonCode, name = catalog.TryGetValue(r.AddonId, out var a) ? a.Name : r.AddonCode, kind = a?.Kind, quantity = r.Quantity,
            startsAt = r.StartsAt, endsAt = r.EndsAt,
        }).ToList();
    }

    private Task AddonEventAsync(Guid orgId, string product, Guid subscriptionId, string code, int from, int to, string mode, string actor, CancellationToken ct) =>
        _orgs.AddBillingEventAsync(orgId, product, to == 0 ? "addon.removed" : from == 0 ? "addon.added" : "addon.quantity_changed", subscriptionId,
            new { addon = code, from, to, mode }, actor, null, null, ct);

    // ================================================================== helpers
    private async Task<(SubscriptionRow Sub, PlanPriceRow Current, PlanRow TargetPlan, PlanPriceRow TargetPrice, PlanChangeKind Kind)> PrepareChangeAsync(
        Guid orgId, string product, string planKey, string interval, CancellationToken ct)
    {
        var sub = await RequireStripeSubscriptionAsync(orgId, product, ct);
        if (sub.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Trialing))
            throw BillingException.Conflict($"Plan changes are not allowed while the subscription is {sub.Status}. Settle the balance first.", "subscription_not_active");
        var current = sub.PlanPriceId is { } cp ? await _catalog.GetPlanPriceAsync(cp, ct) : null;
        if (current is null) throw BillingException.Conflict("The current subscription has no known price.", "unknown_current_price");
        var (targetPlan, targetPrice) = await ResolvePublicPriceAsync(product, planKey, interval, orgId, ct);
        if (targetPrice.Currency != current.Currency) throw BillingException.BadRequest("Changing currency is not supported.");
        var kind = PlanChangePolicy.Classify(
            new PlanChangeTarget(sub.PlanId, sub.PlanTierRank, current.BillingInterval, current.UnitAmountMinor),
            new PlanChangeTarget(targetPlan.Id, targetPlan.TierRank, targetPrice.BillingInterval, targetPrice.UnitAmountMinor));
        if (kind == PlanChangeKind.None) throw BillingException.Conflict("The organization is already on this plan.", "same_plan");
        return (sub, current, targetPlan, targetPrice, kind);
    }

    private async Task<SubscriptionRow> RequireStripeSubscriptionAsync(Guid orgId, string product, CancellationToken ct)
    {
        var sub = await _orgs.GetSubscriptionAsync(orgId, product, ct) ?? throw BillingException.NotFound("The organization has no subscription for this product.");
        if (sub.BillingMode != "stripe" || sub.StripeSubscriptionId is null || sub.IsCustom)
            throw BillingException.Conflict("This subscription is managed by CreativeOne (custom / manual billing). Contact your account manager.", "managed_subscription");
        if (sub.StripeSubscriptionItemId is null) throw BillingException.Conflict("The subscription is still being synchronized with Stripe.", "subscription_syncing");
        return sub;
    }

    private async Task<(PlanRow Plan, PlanPriceRow Price)> ResolvePublicPriceAsync(string product, string planKey, string interval, Guid orgId, CancellationToken ct)
    {
        if (interval is not (BillingInterval.Month or BillingInterval.Year)) throw BillingException.BadRequest("Interval must be 'month' or 'year'.");
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct);
        var visible = plan is not null && plan.IsActive && string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase)
                      && (plan.IsPublic || (plan.IsCustom && plan.CustomOrgId == orgId));
        if (!visible) throw BillingException.NotFound($"Plan '{planKey}' is not available for {product}.");
        var price = await _catalog.GetCurrentPlanPriceAsync(plan!.Id, interval, "USD", ct);
        if (price is null || (!price.IsPublic && !plan.IsCustom)) throw BillingException.NotFound($"Plan '{planKey}' has no {interval}ly price.");
        if (string.IsNullOrEmpty(price.StripePriceId)) throw BillingException.Conflict("This price is not synchronized with Stripe yet (run the catalog sync).", "price_not_synced");
        return (plan, price);
    }

    private async Task<OrganizationRow> RequireOrgAsync(Guid orgId, CancellationToken ct)
    {
        var org = await _orgs.GetOrganizationAsync(orgId, ct);
        if (org is null || org.DeletedAt is not null) throw BillingException.NotFound("Organization not found.");
        if (!string.Equals(org.Status, "active", StringComparison.OrdinalIgnoreCase)) throw BillingException.Forbidden("The organization is suspended.", "organization_suspended");
        return org;
    }

    public async Task<BillingCustomerRow> EnsureCustomerAsync(Guid orgId, string orgName, string? email, CancellationToken ct) =>
        await _orgs.GetOrCreateCustomerAsync(orgId, async () =>
        {
            var (id, live) = await _stripe.CreateCustomerAsync(orgId, orgName, email, ct);
            _logger.LogInformation("Created Stripe customer for org {OrgId}", orgId);
            return (id, live, email, orgName);
        }, ct);

    private static Dictionary<string, string> Metadata(Guid orgId, string product, Guid checkoutId, Guid userId) => new()
    {
        ["nexa_org_id"] = orgId.ToString(),
        ["nexa_product"] = product,
        ["nexa_checkout_id"] = checkoutId.ToString(),
        ["nexa_user_id"] = userId.ToString(),
    };

    /// <summary>Redirect URLs must be absolute and belong to an allowed origin (prevents open redirects through Stripe).</summary>
    /// <summary>Redirect configured for the product (Billing:Stripe:Products:{product}:...), falling back to the global value.</summary>
    public string? DefaultRedirect(string? product, Func<ProductRedirectOptions, string?> pick, string? global)
    {
        if (!string.IsNullOrWhiteSpace(product) && _options.Stripe.Products.TryGetValue(product.Trim(), out var r) && pick(r) is { Length: > 0 } specific)
            return specific;
        return global;
    }

    public string ValidateRedirect(string? url, string field)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
            throw BillingException.BadRequest($"{field} must be an absolute http(s) URL.", "invalid_redirect_url");
        var origin = uri.GetLeftPart(UriPartial.Authority);
        var allowed = _options.AllowedRedirectOrigins.Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase));
        if (!allowed) throw BillingException.BadRequest($"{field} origin '{origin}' is not allowed (Billing:AllowedRedirectOrigins).", "redirect_origin_not_allowed");
        return url;
    }
}
