using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Stripe;

namespace NexaApi.Billing.Services;

public sealed record CustomSubscriptionRequest(
    string ProductCode,
    string Name,
    string? BasePlanKey,
    Dictionary<string, string>? Entitlements,   // short or full key -> {"enabled":..} / {"limit":..}
    long AmountMinor,
    string Interval,                            // month | year
    string Currency,
    string BillingMode,                         // manual | stripe
    DateTimeOffset? ContractStartsAt,
    DateTimeOffset? ContractEndsAt,
    int DaysUntilDue,
    string Reason);

/// <summary>
/// CreativeOne administration of billing: catalog, price versions, entitlements, manual / custom subscriptions,
/// overrides, suspension and AI model pricing. Every mutation is audited (audit_log + billing_events).
/// </summary>
public partial class BillingAdminService
{
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly IStripeGateway _stripe;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;

    public BillingAdminService(BillingCatalogRepository catalog, OrgBillingRepository orgs, IStripeGateway stripe, IOptions<BillingOptions> options, TimeProvider clock)
    {
        _catalog = catalog;
        _orgs = orgs;
        _stripe = stripe;
        _options = options.Value;
        _clock = clock;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    // ================================================================== catalog
    public async Task<Guid> CreatePlanAsync(string product, string key, string name, string? description, int tierRank, int trialDays, bool isPublic,
        Dictionary<string, string>? entitlements, string actor, CancellationToken ct)
    {
        if (!KeyPattern().IsMatch(key)) throw BillingException.BadRequest("Plan key must be lowercase letters, digits or underscores.");
        if (await _catalog.GetProductAsync(product, ct) is null) throw BillingException.NotFound($"Product '{product}' not found.");
        if (await _catalog.GetPlanByKeyAsync(key, ct) is not null) throw BillingException.Conflict($"Plan '{key}' already exists.");
        var values = await ValidateEntitlementsAsync(product, entitlements ?? new(), ct);
        var id = await _catalog.CreatePlanAsync(product, key, name, description, isPublic, false, null, tierRank, Math.Max(0, trialDays), 0, ct);
        if (values.Count > 0) await _catalog.ReplacePlanEntitlementsAsync(id, values, ct);
        await _orgs.AddAuditAsync(null, "billing.plan_created", "plan", id, actor, new { product, key, name, tierRank, isPublic, entitlements = values }, ct);
        return id;
    }

    public async Task UpdatePlanAsync(string planKey, string? name, string? description, bool? isActive, bool? isPublic, int? tierRank, int? trialDays, string actor,
        CancellationToken ct)
    {
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct) ?? throw BillingException.NotFound("Plan not found.");
        await _catalog.UpdatePlanAsync(plan.Id, name, description, isActive, isPublic, tierRank, trialDays, ct);
        await _orgs.AddAuditAsync(null, "billing.plan_updated", "plan", plan.Id, actor, new { planKey, name, description, isActive, isPublic, tierRank, trialDays }, ct);
    }

    /// <summary>Replaces the plan's entitlements. Applies to every subscription on the plan (versioned plans are the way to grandfather).</summary>
    public async Task SetPlanEntitlementsAsync(string planKey, Dictionary<string, string> entitlements, string actor, CancellationToken ct)
    {
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct) ?? throw BillingException.NotFound("Plan not found.");
        var values = await ValidateEntitlementsAsync(plan.ProductKey!, entitlements, ct);
        var previous = await _catalog.GetPlanValuesAsync(plan.Id, ct);
        await _catalog.ReplacePlanEntitlementsAsync(plan.Id, values, ct);
        await _orgs.AddAuditAsync(null, "billing.plan_entitlements_replaced", "plan", plan.Id, actor, new { planKey, previous, values }, ct);
        InvalidateAll();
    }

    /// <summary>Adds an immutable price version; existing subscriptions keep their version (grandfathering) until changed.</summary>
    public async Task<PlanPriceRow> AddPlanPriceAsync(string planKey, string interval, string currency, long amountMinor, bool isPublic, string actor, CancellationToken ct)
    {
        if (interval is not (BillingInterval.Month or BillingInterval.Year)) throw BillingException.BadRequest("Interval must be month or year.");
        if (amountMinor < 0) throw BillingException.BadRequest("Amount cannot be negative.");
        if (currency.Length != 3) throw BillingException.BadRequest("Currency must be an ISO 4217 code.");
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct) ?? throw BillingException.NotFound("Plan not found.");
        var price = await _catalog.CreatePlanPriceVersionAsync(plan.Id, plan.Key, interval, currency.ToUpperInvariant(), amountMinor, isPublic, null, ct);
        await _orgs.AddAuditAsync(null, "billing.plan_price_added", "plan_price", price.Id, actor,
            new { planKey, interval, currency, amountMinor, price.Version, price.LookupKey }, ct);
        return price;
    }

    public async Task UpdateFeatureAsync(string fullKey, string? rolloutStatus, bool? isCustomerVisible, string? displayName, string actor, CancellationToken ct)
    {
        if (rolloutStatus is not null && rolloutStatus is not (RolloutStatus.Available or RolloutStatus.Beta or RolloutStatus.Planned or RolloutStatus.Disabled))
            throw BillingException.BadRequest("rolloutStatus must be available, beta, planned or disabled.");
        var feature = await _catalog.GetFeatureAsync(fullKey, ct) ?? throw BillingException.NotFound("Feature not found.");
        await _catalog.UpdateFeatureAsync(feature.Key, rolloutStatus, isCustomerVisible, displayName, ct);
        await _orgs.AddAuditAsync(null, "billing.feature_updated", "feature", null, actor,
            new { feature = feature.Key, previous = feature.RolloutStatus, rolloutStatus, isCustomerVisible, displayName }, ct);
        InvalidateAll();
    }

    // ================================================================== overrides
    public async Task SetOverrideAsync(Guid orgId, string product, string featureKey, string valueJson, DateTimeOffset? effectiveFrom, DateTimeOffset? expiresAt,
        string reason, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required for overrides.");
        if (expiresAt is not null && expiresAt <= (effectiveFrom ?? _clock.GetUtcNow())) throw BillingException.BadRequest("expiresAt must be after effectiveFrom / now.");
        await RequireOrgAsync(orgId, ct);
        var full = FeatureKeys.Full(product, featureKey);
        var values = await ValidateEntitlementsAsync(product, new Dictionary<string, string> { [full] = valueJson }, ct);
        await _orgs.UpsertOverrideAsync(new OverrideRow
        {
            OrgId = orgId, FeatureKey = full, ValueJson = values[full], EffectiveFrom = effectiveFrom, ExpiresAt = expiresAt, Reason = reason, CreatedBy = actor,
        }, ct);
        await _orgs.AddAuditAsync(orgId, "billing.override_set", "feature_override", null, actor, new { product, feature = full, value = values[full], effectiveFrom, expiresAt, reason }, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "entitlement.override_set", null, new { feature = full, expiresAt }, actor, null, null, ct);
        EntitlementService.Invalidate(orgId);
    }

    public async Task DeleteOverrideAsync(Guid orgId, string product, string featureKey, string actor, CancellationToken ct)
    {
        var full = FeatureKeys.Full(product, featureKey);
        if (!await _orgs.DeleteOverrideAsync(orgId, full, ct)) throw BillingException.NotFound("Override not found.");
        await _orgs.AddAuditAsync(orgId, "billing.override_removed", "feature_override", null, actor, new { product, feature = full }, ct);
        EntitlementService.Invalidate(orgId);
    }

    // ================================================================== subscriptions (administrative)
    public async Task SuspendAsync(Guid orgId, string product, bool suspend, string? reason, string actor, CancellationToken ct)
    {
        var sub = await _orgs.GetSubscriptionAsync(orgId, product, ct) ?? throw BillingException.NotFound("Subscription not found.");
        if (suspend && string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required to suspend.");
        await _orgs.SetSuspensionAsync(sub.Id, suspend, reason, ct);
        await _orgs.AddAuditAsync(orgId, suspend ? "billing.subscription_suspended" : "billing.subscription_unsuspended", "product_subscription", sub.Id, actor,
            new { product, reason }, ct);
        await _orgs.AddBillingEventAsync(orgId, product, suspend ? "subscription.suspended" : "subscription.unsuspended", sub.Id, new { reason }, actor, null, null, ct);
        EntitlementService.Invalidate(orgId);
    }

    /// <summary>
    /// Assigns a plan without Stripe (billing_mode = manual): invoiced outside Stripe, pilots, internal orgs.
    /// Upgrades apply now; downgrades of an active manual subscription wait for the end of the current period.
    /// </summary>
    /// <summary>An approved commercial plan is a published one: active, public and not custom (negotiated). Used to bound subscriptions.assign.</summary>
    public async Task EnsureApprovedPlanAsync(string product, string planKey, CancellationToken ct)
    {
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct);
        if (plan is null || !string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase)) throw BillingException.NotFound($"Plan '{planKey}' not found for {product}.");
        if (!plan.IsActive || !plan.IsPublic || plan.IsCustom)
            throw new BillingException(403, "plan_not_approved", "Only approved commercial plans (active, public, not custom) can be assigned with subscriptions.assign.");
    }

    public async Task<object> AssignManualPlanAsync(Guid orgId, string product, string planKey, string interval, string status, DateTimeOffset? periodEnd,
        DateTimeOffset? contractStartsAt, DateTimeOffset? contractEndsAt, string reason, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required.");
        if (status is not (SubscriptionStatus.Active or SubscriptionStatus.Trialing)) throw BillingException.BadRequest("status must be active or trialing.");
        await RequireOrgAsync(orgId, ct);
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct);
        if (plan is null || !string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase) || (plan.IsCustom && plan.CustomOrgId != orgId))
            throw BillingException.NotFound($"Plan '{planKey}' not found for {product}.");
        var price = await _catalog.GetCurrentPlanPriceAsync(plan.Id, interval, "USD", ct);

        var current = await _orgs.GetSubscriptionAsync(orgId, product, ct);
        if (current is not null && current.BillingMode == "stripe" && SubscriptionStatus.Live.Contains(current.Status))
            throw BillingException.Conflict("The organization has a live Stripe subscription for this product; change it through Stripe.", "stripe_subscription_live");

        var now = _clock.GetUtcNow();
        if (current is not null && SubscriptionStatus.Live.Contains(current.Status) && current.PlanPriceId is not null && price is not null)
        {
            var currentPrice = await _catalog.GetPlanPriceAsync(current.PlanPriceId.Value, ct);
            var kind = currentPrice is null ? PlanChangeKind.Upgrade : PlanChangePolicy.Classify(
                new PlanChangeTarget(current.PlanId, current.PlanTierRank, currentPrice.BillingInterval, currentPrice.UnitAmountMinor),
                new PlanChangeTarget(plan.Id, plan.TierRank, price.BillingInterval, price.UnitAmountMinor));
            if (kind == PlanChangeKind.Downgrade && current.CurrentPeriodEnd is { } end && end > now)
            {
                await _orgs.SetPendingChangeAsync(current.Id, price.Id, end, null, ct);
                await _orgs.AddAuditAsync(orgId, "billing.manual_downgrade_scheduled", "product_subscription", current.Id, actor, new { product, planKey, interval, effectiveAt = end, reason }, ct);
                EntitlementService.Invalidate(orgId);
                return new { kind = "downgrade", status = "scheduled", effectiveAt = end };
            }
        }

        var write = current is null ? new SubscriptionWrite { OrgId = orgId, ProductKey = product } : SubscriptionWrite.From(current);
        var newCycle = current is null || !SubscriptionStatus.Live.Contains(current.Status) || current.StripeSubscriptionId is not null;
        write.PlanId = plan.Id;
        write.PlanPriceId = price?.Id;
        write.BillingInterval = price?.BillingInterval ?? interval;
        write.Status = status;
        write.BillingMode = "manual";
        write.IsCustom = plan.IsCustom;
        write.StripeSubscriptionId = null;
        write.StripeSubscriptionItemId = null;
        write.StripeScheduleId = null;
        write.CancelAtPeriodEnd = false;
        write.CanceledAt = null;
        write.EndedAt = null;
        write.PastDueSince = null;
        write.PendingPlanPriceId = null;
        write.PendingChangeAt = null;
        write.ContractStartsAt = contractStartsAt;
        write.ContractEndsAt = contractEndsAt;
        if (newCycle)
        {
            write.CurrentPeriodStart = contractStartsAt ?? now;
            write.UsageAnchorAt = contractStartsAt ?? now;
            if (current is not null) await _orgs.ClearUsageAnchorAsync(current.Id, ct);
        }
        write.CurrentPeriodEnd = periodEnd ?? contractEndsAt
            ?? (write.CurrentPeriodStart ?? now).AddMonths(write.BillingInterval == BillingInterval.Year ? 12 : 1);
        var id = await _orgs.UpsertSubscriptionAsync(write, ct);
        await _orgs.AddAuditAsync(orgId, "billing.manual_plan_assigned", "product_subscription", id, actor,
            new { product, planKey, interval, status, contractStartsAt, contractEndsAt, reason, previous = current?.PlanKey }, ct);
        await _orgs.AddBillingEventAsync(orgId, product, "subscription.manual_assigned", id, new { planKey, interval, status }, actor, null, null, ct);
        if (status is SubscriptionStatus.Active or SubscriptionStatus.Trialing) BillingMetrics.SubscriptionActivated(product, planKey, "manual");
        EntitlementService.Invalidate(orgId);
        return new { kind = "assigned", subscriptionId = id };
    }

    /// <summary>
    /// Creates the private plan of a custom agreement (is_custom, custom_org_id): entitlements from the base plan plus the negotiated values,
    /// and its first price version (<paramref name="req"/>.AmountMinor). Audited as billing.custom_plan_created. Nothing is sent to Stripe.
    /// </summary>
    /// <summary>
    /// The one place that decides what a negotiated plan contains: base plan values, overlaid with the validated negotiated values.
    /// Used by plan creation and by the agreement entitlement preview, so what the console shows is what gets stored.
    /// </summary>
    public async Task<(Dictionary<string, string> Values, int TierRank, Dictionary<string, string> BaseValues, Dictionary<string, string> Negotiated)>
        BuildCustomEntitlementsAsync(string product, string? basePlanKey, Dictionary<string, string>? negotiated, CancellationToken ct)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var baseValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tierRank = 0;
        if (basePlanKey is not null)
        {
            var basePlan = await _catalog.GetPlanByKeyAsync(basePlanKey, ct);
            if (basePlan is null || basePlan.ProductKey != product) throw BillingException.NotFound("Base plan not found for this product.");
            foreach (var kv in await _catalog.GetPlanValuesAsync(basePlan.Id, ct)) { values[kv.Key] = kv.Value; baseValues[kv.Key] = kv.Value; }
            tierRank = basePlan.TierRank;
        }
        var validated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in await ValidateEntitlementsAsync(product, negotiated ?? new(), ct)) { values[kv.Key] = kv.Value; validated[kv.Key] = kv.Value; }
        return (values, tierRank, baseValues, validated);
    }

    public async Task<(OrganizationRow Org, string Product, string PlanKey, Guid PlanId, PlanPriceRow Price)> CreateCustomPlanAsync(Guid orgId,
        CustomSubscriptionRequest req, string actor, CancellationToken ct, string? planKey = null)
    {
        if (string.IsNullOrWhiteSpace(req.Reason)) throw BillingException.BadRequest("A reason is required.");
        if (req.BillingMode is not ("manual" or "stripe" or "checkout")) throw BillingException.BadRequest("billingMode must be manual, stripe or checkout.");
        if (req.Interval is not (BillingInterval.Month or BillingInterval.Year)) throw BillingException.BadRequest("Interval must be month or year.");
        if (req.AmountMinor < 0) throw BillingException.BadRequest("Amount cannot be negative.");
        if (req.ContractEndsAt is not null && req.ContractEndsAt <= (req.ContractStartsAt ?? _clock.GetUtcNow()))
            throw BillingException.BadRequest("contractEndsAt must be after contractStartsAt.");
        var org = await RequireOrgAsync(orgId, ct);
        var product = req.ProductCode.ToLowerInvariant();
        if (await _catalog.GetProductAsync(product, ct) is null) throw BillingException.NotFound($"Product '{product}' not found.");

        // Entitlements: start from the base plan (if any), then apply the negotiated values (the same rules the agreement preview shows).
        var (values, tierRank, _, _) = await BuildCustomEntitlementsAsync(product, req.BasePlanKey, req.Entitlements, ct);

        var key = planKey ?? $"custom_{product}_{orgId.ToString("N")[..8]}_{_clock.GetUtcNow():yyyyMMddHHmmss}";
        var planId = await _catalog.CreatePlanAsync(product, key, req.Name, $"Custom agreement for {org.Name}", false, true, orgId, tierRank, 0,
            req.Interval == BillingInterval.Year ? req.AmountMinor / 12 : req.AmountMinor, ct);
        await _catalog.ReplacePlanEntitlementsAsync(planId, values, ct);
        var price = await _catalog.CreatePlanPriceVersionAsync(planId, key, req.Interval, req.Currency.ToUpperInvariant(), req.AmountMinor, false, null, ct);
        await _orgs.AddAuditAsync(orgId, "billing.custom_plan_created", "plan", planId, actor,
            new { product, key, req.Name, req.BasePlanKey, entitlements = values, req.AmountMinor, req.Interval, req.Currency, req.BillingMode, req.Reason }, ct);

        return (org, product, key, planId, price);
    }

    /// <summary>
    /// Private commercial agreement for one organization: a private plan (is_custom, custom_org_id) with its own entitlements and price.
    /// billing_mode manual → active immediately, invoiced outside Stripe. billing_mode stripe → a Stripe subscription with
    /// collection_method=send_invoice is created (Stripe test/live guard applies) and becomes active through webhooks.
    /// </summary>
    public async Task<object> CreateCustomSubscriptionAsync(Guid orgId, CustomSubscriptionRequest req, string actor, CancellationToken ct)
    {
        var (org, product, key, planId, price) = await CreateCustomPlanAsync(orgId, req, actor, ct);

        if (req.BillingMode == "manual")
        {
            var result = await AssignManualPlanAsync(orgId, product, key, req.Interval, SubscriptionStatus.Active, null, req.ContractStartsAt, req.ContractEndsAt,
                req.Reason, actor, ct);
            return new { planKey = key, planId, priceId = price.Id, billingMode = "manual", result };
        }

        // Stripe-invoiced custom agreement.
        var current = await _orgs.GetSubscriptionAsync(orgId, product, ct);
        if (current is not null && current.BillingMode == "stripe" && SubscriptionStatus.Live.Contains(current.Status))
            throw BillingException.Conflict("Cancel the current Stripe subscription before creating a Stripe-invoiced custom agreement.", "stripe_subscription_live");
        var customer = await _orgs.GetOrCreateCustomerAsync(orgId, async () =>
        {
            var (id, live) = await _stripe.CreateCustomerAsync(orgId, org.Name, null, ct);
            return (id, live, null, org.Name);
        }, ct);
        var stripeProduct = await _stripe.CreateProductAsync(
            StripeNaming.AgreementProduct((await _catalog.GetProductAsync(product, ct))?.Name ?? product, org.Name), $"Custom agreement for {org.Name}",
            StripeNaming.Metadata(_stripe.IsLiveKey, product, planKey: key, orgId: orgId), $"nexa-plan-product-{planId}", ct);
        await _catalog.SetPlanStripeProductIdAsync(planId, stripeProduct.Id, ct);
        var stripePrice = await _stripe.CreatePriceAsync(stripeProduct.Id, req.AmountMinor, req.Currency, req.Interval, price.LookupKey,
            new Dictionary<string, string>(StripeNaming.Metadata(_stripe.IsLiveKey, product, planKey: key, orgId: orgId)) { ["nexa_plan_price_id"] = price.Id.ToString() },
            $"nexa-plan-price-{price.Id}", ct, StripeNaming.PriceNickname(stripeProduct.Name, req.Interval));
        await _catalog.SetPlanPriceStripeIdAsync(price.Id, stripePrice.Id, ct);
        if (req.BillingMode == "checkout")
        {
            // Payment link: access starts only when Stripe confirms the payment (webhooks). Nothing is e-mailed by Nexa.
            return new { planKey = key, planId, priceId = price.Id, billingMode = "checkout", checkoutRequired = true };
        }
        var stripeSub = await _stripe.CreateInvoicedSubscriptionAsync(customer.StripeCustomerId, stripePrice.Id, Math.Clamp(req.DaysUntilDue, 1, 90),
            new Dictionary<string, string> { ["nexa_org_id"] = orgId.ToString(), ["nexa_product"] = product, ["nexa_custom"] = "true" }, $"nexa-custom-sub-{planId}", ct);
        await _orgs.AddBillingEventAsync(orgId, product, "subscription.custom_created", null,
            new { planKey = key, stripeSubscriptionId = stripeSub.Id, req.AmountMinor, req.Interval }, actor, null, null, ct);
        return new { planKey = key, planId, priceId = price.Id, billingMode = "stripe", stripeSubscriptionId = stripeSub.Id };
    }

    /// <summary>Applies due downgrades of manual subscriptions and expires ended manual contracts. Called by the maintenance worker.</summary>
    public async Task<int> ApplyDueManualChangesAsync(CancellationToken ct)
    {
        var applied = 0;
        foreach (var sub in await _orgs.ListManualSubscriptionsDueAsync(_clock.GetUtcNow(), ct))
        {
            if (sub.ContractEndsAt is { } ends && ends <= _clock.GetUtcNow() && sub.Status != SubscriptionStatus.Expired)
            {
                var w = SubscriptionWrite.From(sub);
                w.Status = SubscriptionStatus.Expired;
                w.EndedAt = ends;
                await _orgs.UpsertSubscriptionAsync(w, ct);
                await _orgs.AddBillingEventAsync(sub.OrgId, sub.ProductKey, "subscription.contract_expired", sub.Id, new { ends }, "system", null, null, ct);
                EntitlementService.Invalidate(sub.OrgId);
                applied++;
                continue;
            }
            if (sub.PendingPlanPriceId is { } pendingId && sub.PendingChangeAt <= _clock.GetUtcNow())
            {
                var price = await _catalog.GetPlanPriceAsync(pendingId, ct);
                if (price is null) continue;
                var w = SubscriptionWrite.From(sub);
                w.PlanId = price.PlanId;
                w.PlanPriceId = price.Id;
                w.BillingInterval = price.BillingInterval;
                w.PendingPlanPriceId = null;
                w.PendingChangeAt = null;
                w.CurrentPeriodStart = sub.CurrentPeriodEnd;
                w.CurrentPeriodEnd = (sub.CurrentPeriodEnd ?? _clock.GetUtcNow()).AddMonths(price.BillingInterval == BillingInterval.Year ? 12 : 1);
                await _orgs.UpsertSubscriptionAsync(w, ct);
                await _orgs.AddBillingEventAsync(sub.OrgId, sub.ProductKey, "subscription.manual_downgrade_applied", sub.Id, new { priceId = price.Id }, "system", null, null, ct);
                EntitlementService.Invalidate(sub.OrgId);
                applied++;
            }
        }
        return applied;
    }

    // ================================================================== AI model pricing
    public async Task<Guid> AddModelPricingAsync(ModelPricingRow row, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(row.Provider) || string.IsNullOrWhiteSpace(row.Model)) throw BillingException.BadRequest("Provider and model are required.");
        if (row.InputPricePerMillion < 0 || row.OutputPricePerMillion < 0 || row.CachedInputPricePerMillion < 0) throw BillingException.BadRequest("Prices cannot be negative.");
        if (row.InputWeight <= 0 || row.OutputWeight <= 0 || row.CachedInputWeight < 0) throw BillingException.BadRequest("Weights must be positive.");
        row.Provider = row.Provider.Trim().ToLowerInvariant();
        row.Model = row.Model.Trim();
        row.Currency = string.IsNullOrWhiteSpace(row.Currency) ? "USD" : row.Currency.ToUpperInvariant();
        if (row.EffectiveFrom == default) row.EffectiveFrom = _clock.GetUtcNow();
        var id = await _catalog.AddModelPricingAsync(row, ct);
        await _orgs.AddAuditAsync(null, "billing.ai_model_pricing_added", "ai_model_pricing", id, actor, row, ct);
        return id;
    }

    // ================================================================== helpers
    public async Task<Dictionary<string, string>> ValidateEntitlementsAsync(string product, Dictionary<string, string> input, CancellationToken ct)
    {
        var features = (await _catalog.ListFeaturesAsync(product, ct)).ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        foreach (var (rawKey, json) in input)
        {
            var key = FeatureKeys.Full(product, rawKey);
            if (!features.TryGetValue(key, out var feature)) { errors.Add($"{rawKey}: unknown feature"); continue; }
            var value = EntitlementValue.Parse(json);
            var error = EntitlementValue.Validate(feature.ValueType ?? FeatureValueType.Boolean, value);
            if (error is not null) { errors.Add($"{rawKey}: {error}"); continue; }
            result[key] = value.ToJson();
        }
        if (errors.Count > 0) throw new BillingException(400, "invalid_entitlements", "Some entitlement values are invalid.", errors);
        return result;
    }

    private async Task<OrganizationRow> RequireOrgAsync(Guid orgId, CancellationToken ct)
    {
        var org = await _orgs.GetOrganizationAsync(orgId, ct);
        if (org is null || org.DeletedAt is not null) throw BillingException.NotFound("Organization not found.");
        return org;
    }

    private static void InvalidateAll() => EntitlementService.InvalidateAll();
}
