using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Services;
using Stripe;

namespace NexaApi.Billing.Stripe;

public sealed record SyncResult(bool Applied, string Outcome, Guid? OrgId, string? ProductKey, Guid? SubscriptionId);

/// <summary>
/// Writes the normalized state of a Stripe subscription into product_subscriptions.
/// Stripe is the source of truth for Stripe-billed subscriptions: webhook handlers re-fetch the subscription
/// and apply its CURRENT state, so delivery order does not matter. The event timestamp is only kept for diagnostics,
/// and a canceled subscription never overwrites a different live subscription of the same org and product.
/// </summary>
public class StripeSubscriptionSync
{
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly TimeProvider _clock;
    private readonly ILogger<StripeSubscriptionSync> _logger;

    public StripeSubscriptionSync(BillingCatalogRepository catalog, OrgBillingRepository orgs, TimeProvider clock, ILogger<StripeSubscriptionSync> logger)
    {
        _catalog = catalog;
        _orgs = orgs;
        _clock = clock;
        _logger = logger;
    }

    public async Task<SyncResult> ApplyAsync(Subscription sub, DateTimeOffset? eventCreated, string? stripeEventId, CancellationToken ct)
    {
        // 1) Identify the base plan item (its price is one of our plan_prices); other items may be recurring add-ons.
        PlanPriceRow? planPrice = null;
        SubscriptionItem? planItem = null;
        var addonItems = new List<(SubscriptionItem Item, AddonPriceRow Price)>();
        foreach (var item in sub.Items?.Data ?? new List<SubscriptionItem>())
        {
            var priceId = item.Price?.Id;
            if (priceId is null) continue;
            var pp = await _catalog.GetPlanPriceByStripeIdAsync(priceId, ct);
            if (pp is not null && planPrice is null)
            {
                planPrice = pp;
                planItem = item;
                continue;
            }
            var ap = await _catalog.GetAddonPriceByStripeIdAsync(priceId, ct);
            if (ap is not null) addonItems.Add((item, ap));
        }

        if (planPrice is null || planItem is null)
        {
            _logger.LogWarning("Stripe subscription {SubscriptionId} has no item mapped to a Nexa plan price", sub.Id);
            return new SyncResult(false, "unmapped_price", null, null, null);
        }
        var plan = await _catalog.GetPlanAsync(planPrice.PlanId, ct);
        if (plan?.ProductKey is null) return new SyncResult(false, "plan_without_product", null, null, null);

        // 2) Organization: metadata first, then the Stripe customer link, then the existing row.
        Guid? orgId = sub.Metadata is not null && sub.Metadata.TryGetValue("nexa_org_id", out var raw) && Guid.TryParse(raw, out var parsed) ? parsed : null;
        if (orgId is null && sub.CustomerId is not null) orgId = (await _orgs.GetCustomerByStripeIdAsync(sub.CustomerId, ct))?.OrgId;
        var existingByStripe = await _orgs.GetSubscriptionByStripeIdAsync(sub.Id, ct);
        orgId ??= existingByStripe?.OrgId;
        if (orgId is null)
        {
            _logger.LogWarning("Stripe subscription {SubscriptionId} could not be linked to an organization", sub.Id);
            return new SyncResult(false, "unknown_organization", null, plan.ProductKey, null);
        }
        if (await _orgs.GetOrganizationAsync(orgId.Value, ct) is null)
            return new SyncResult(false, "organization_deleted", orgId, plan.ProductKey, null);

        var current = await _orgs.GetSubscriptionAsync(orgId.Value, plan.ProductKey, ct);
        var status = SubscriptionStatus.FromStripe(sub.Status);

        // 3) Never let a stale/ended subscription replace another live one for the same product.
        if (current is not null && current.StripeSubscriptionId is not null && current.StripeSubscriptionId != sub.Id
            && SubscriptionStatus.Live.Contains(current.Status) && !SubscriptionStatus.Live.Contains(status))
            return new SyncResult(false, "superseded", orgId, plan.ProductKey, current.Id);
        // A manual / custom subscription is managed by an administrator; Stripe events for another subscription do not replace it.
        if (current is not null && current.BillingMode == "manual" && current.StripeSubscriptionId is null && SubscriptionStatus.Live.Contains(current.Status)
            && current.SuspendedAt is null && !SubscriptionStatus.Live.Contains(status))
            return new SyncResult(false, "manual_subscription_kept", orgId, plan.ProductKey, current.Id);

        var now = _clock.GetUtcNow();
        var periodStart = planItem.CurrentPeriodStart == default ? (DateTimeOffset?)null : new DateTimeOffset(DateTime.SpecifyKind(planItem.CurrentPeriodStart, DateTimeKind.Utc));
        var periodEnd = planItem.CurrentPeriodEnd == default ? (DateTimeOffset?)null : new DateTimeOffset(DateTime.SpecifyKind(planItem.CurrentPeriodEnd, DateTimeKind.Utc));
        var sameSubscription = current?.StripeSubscriptionId == sub.Id;

        DateTimeOffset? pastDueSince = status == SubscriptionStatus.PastDue
            ? (sameSubscription && current!.PastDueSince is not null ? current.PastDueSince : eventCreated ?? now)
            : null;

        // Pending downgrade survives while the Stripe schedule exists; it is cleared once applied or released.
        var pendingPrice = sameSubscription && sub.ScheduleId is not null ? current!.PendingPlanPriceId : null;
        var pendingAt = sameSubscription && sub.ScheduleId is not null ? current!.PendingChangeAt : null;
        if (pendingPrice == planPrice.Id) { pendingPrice = null; pendingAt = null; }

        var write = new SubscriptionWrite
        {
            OrgId = orgId.Value,
            ProductKey = plan.ProductKey,
            PlanId = plan.Id,
            PlanPriceId = planPrice.Id,
            BillingInterval = planPrice.BillingInterval,
            Status = status,
            BillingMode = "stripe",
            IsCustom = plan.IsCustom,
            StripeCustomerId = sub.CustomerId,
            StripeSubscriptionId = sub.Id,
            StripeSubscriptionItemId = planItem.Id,
            StripeScheduleId = sub.ScheduleId,
            CurrentPeriodStart = periodStart,
            CurrentPeriodEnd = periodEnd,
            CancelAtPeriodEnd = sub.CancelAtPeriodEnd || sub.CancelAt is not null,
            CanceledAt = sub.CanceledAt is { } ca ? new DateTimeOffset(DateTime.SpecifyKind(ca, DateTimeKind.Utc)) : null,
            EndedAt = sub.EndedAt is { } ea ? new DateTimeOffset(DateTime.SpecifyKind(ea, DateTimeKind.Utc)) : null,
            TrialEnd = sub.TrialEnd is { } te ? new DateTimeOffset(DateTime.SpecifyKind(te, DateTimeKind.Utc)) : null,
            // Monthly allowances are anchored on the subscription start and renew monthly, also for annual plans.
            // A new Stripe subscription for the product re-anchors the cycle.
            UsageAnchorAt = sameSubscription ? current!.UsageAnchorAt : (periodStart ?? new DateTimeOffset(DateTime.SpecifyKind(sub.StartDate, DateTimeKind.Utc))),
            PastDueSince = pastDueSince,
            PendingPlanPriceId = pendingPrice,
            PendingChangeAt = pendingAt,
            ContractStartsAt = null,
            ContractEndsAt = null,
            LastStripeEventAt = eventCreated,
        };
        if (!sameSubscription && current is not null)
        {
            // Re-anchoring is needed when the previous subscription row is reused for a new Stripe subscription.
            await ResetAnchorAsync(current.Id, write.UsageAnchorAt, ct);
        }
        var id = await _orgs.UpsertSubscriptionAsync(write, ct);
        // A paid Stripe subscription that replaces a card-less trial ends the trial (its allowances do not carry over).
        if (current?.IsCardlessTrial == true && SubscriptionStatus.Live.Contains(status))
            await MarkTrialConvertedAsync(orgId.Value, plan.ProductKey, ct);

        foreach (var (item, price) in addonItems)
        {
            var addon = await _catalog.GetAddonAsync(price.AddonId, ct);
            if (addon is null) continue;
            await _orgs.UpsertSubscriptionAddonFromStripeAsync(orgId.Value, plan.ProductKey, addon.Id, price.Id, (int)Math.Max(1, item.Quantity),
                SubscriptionStatus.Live.Contains(status) ? "active" : "canceled", sub.Id, item.Id, periodStart ?? now,
                SubscriptionStatus.Live.Contains(status) ? null : write.EndedAt ?? now, ct);
        }

        // Add-on items removed from the subscription end their entitlement extension (history kept, business data untouched).
        var ended = await _orgs.EndStripeAddonsNotInAsync(sub.Id, addonItems.Select(a => a.Price.AddonId).Distinct().ToList(), now, ct);
        if (ended > 0)
            await _orgs.AddBillingEventAsync(orgId, plan.ProductKey, "addon.removed", id, new { stripeSubscriptionId = sub.Id, ended }, "stripe", stripeEventId, null, ct);

        var activated = status is SubscriptionStatus.Active or SubscriptionStatus.Trialing
                        && (current is null || !sameSubscription || current.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue));
        if (activated)
        {
            BillingMetrics.SubscriptionActivated(plan.ProductKey, plan.Key, "stripe");
            _logger.LogInformation("Subscription {SubscriptionId} activated for org {OrgId}: {Product}/{Plan} ({Status})", sub.Id, orgId, plan.ProductKey, plan.Key, status);
        }

        var changed = current is null || current.Status != status || current.PlanPriceId != planPrice.Id || current.CancelAtPeriodEnd != write.CancelAtPeriodEnd;
        if (changed)
            await _orgs.AddBillingEventAsync(orgId, plan.ProductKey, "subscription.synced", id, new
            {
                stripeSubscriptionId = sub.Id,
                previous = current is null ? null : new { current.Status, current.PlanKey, current.BillingInterval },
                status,
                plan = plan.Key,
                interval = planPrice.BillingInterval,
                cancelAtPeriodEnd = write.CancelAtPeriodEnd,
            }, "stripe", stripeEventId, null, ct);
        EntitlementService.Invalidate(orgId.Value);
        return new SyncResult(true, changed ? "updated" : "unchanged", orgId, plan.ProductKey, id);
    }

    private async Task MarkTrialConvertedAsync(Guid orgId, string product, CancellationToken ct)
    {
        var n = await _orgs.ExecuteAsync(@"UPDATE product_trials SET status = 'converted', ended_at = SYSUTCDATETIME(), updated_at = SYSUTCDATETIME()
            WHERE org_id = @O AND product_key = @P AND status IN ('active', 'expired')", new { O = orgId, P = product }, ct);
        if (n > 0) await _orgs.AddBillingEventAsync(orgId, product, "trial.converted", null, new { }, "stripe", null, null, ct);
    }

    private async Task ResetAnchorAsync(Guid subscriptionId, DateTimeOffset? anchor, CancellationToken ct)
    {
        // UpsertSubscriptionAsync keeps an existing anchor (COALESCE), so clear it explicitly first.
        if (anchor is not null) await _orgs.ClearUsageAnchorAsync(subscriptionId, ct);
    }
}
