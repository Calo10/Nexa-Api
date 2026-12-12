using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;

namespace NexaApi.Billing.Stripe;

public sealed record CatalogSyncAction(string Kind, string Key, string Action, string? StripeId, string? Detail);

/// <summary>
/// Pushes the local catalog (plans / add-ons and their price versions) to Stripe. Local data is the source of truth.
///   * Dry run by default: reports what would happen without calling any write endpoint.
///   * Existing Stripe prices are linked by lookup_key (no duplicates when re-run).
///   * Stripe prices are immutable: a new local price version creates a new Stripe price; old ones stay attached to existing subscriptions.
///   * Refuses to run against a live key unless Billing:Stripe:AllowLiveMode is true.
/// </summary>
public class CatalogSyncService
{
    private readonly BillingCatalogRepository _catalog;
    private readonly IStripeGateway _stripe;
    private readonly BillingOptions _options;

    public CatalogSyncService(BillingCatalogRepository catalog, IStripeGateway stripe, IOptions<BillingOptions> options)
    {
        _catalog = catalog;
        _stripe = stripe;
        _options = options.Value;
    }

    /// <param name="includeUnpublished">
    /// Also prepares Stripe products/prices of active, not yet published plans (e.g. a new catalog under validation). It changes nothing
    /// about visibility: checkout and the public catalog still require the plan to be published.
    /// </param>
    public async Task<List<CatalogSyncAction>> SyncAsync(string? productCode, bool dryRun, CancellationToken ct, bool includeUnpublished = false)
    {
        if (!_stripe.IsConfigured) throw new BillingException(503, "stripe_not_configured", "Stripe is not configured.");
        if (_stripe.IsLiveKey && !_options.Stripe.AllowLiveMode)
            throw new BillingException(409, "stripe_live_mode_blocked", "Catalog sync against a live Stripe account requires Billing:Stripe:AllowLiveMode=true.");

        var actions = new List<CatalogSyncAction>();
        var live = _stripe.IsLiveKey;
        var productNames = (await _catalog.ListProductsAsync(false, ct)).ToDictionary(x => x.Code, x => x.Name, StringComparer.OrdinalIgnoreCase);
        string ProductName(string code) => productNames.TryGetValue(code, out var n) && !string.IsNullOrWhiteSpace(n) ? n : code;
        var plans = (await _catalog.ListPlansAsync(productCode, ct)).Where(p => p.IsActive && p.ProductKey is not null && (p.IsPublic || p.IsCustom || includeUnpublished)).ToList();
        var prices = await _catalog.ListPlanPricesAsync(plans.Select(p => p.Id), ct);

        foreach (var plan in plans)
        {
            var planPrices = prices.Where(p => p.PlanId == plan.Id && p.IsActive && p.EffectiveTo is null).ToList();
            if (planPrices.Count == 0) continue;
            var stripeProductId = plan.StripeProductId;
            var planProductName = StripeNaming.PlanProduct(ProductName(plan.ProductKey!), plan.Name);
            var planMeta = StripeNaming.Metadata(live, plan.ProductKey!, planKey: plan.Key);
            if (stripeProductId is not null) await ReconcileProductAsync("plan", plan.Key, stripeProductId, planProductName, planMeta, dryRun, actions, ct);
            foreach (var price in planPrices)
            {
                if (!NexaApi.Billing.Domain.BillingCurrency.IsUsd(price.Currency))
                {
                    actions.Add(new("plan_price", price.LookupKey, "blocked_non_usd", null, $"currency {price.Currency}; billing is USD only"));
                    continue;
                }
                var planNickname = StripeNaming.PriceNickname(planProductName, price.BillingInterval);
                var planPriceMeta = StripeNaming.Metadata(live, plan.ProductKey!, planKey: plan.Key);
                if (!string.IsNullOrEmpty(price.StripePriceId))
                {
                    actions.Add(new("plan_price", price.LookupKey, "already_linked", price.StripePriceId, null));
                    await ReconcilePriceAsync("plan_price", price.LookupKey, price.StripePriceId, planNickname, planPriceMeta, dryRun, actions, ct);
                    continue;
                }
                var existing = await _stripe.FindPriceByLookupKeyAsync(price.LookupKey, ct);
                if (existing is not null)
                {
                    if (existing.UnitAmount != price.UnitAmountMinor || !string.Equals(existing.Currency, price.Currency, StringComparison.OrdinalIgnoreCase)
                        || existing.Recurring?.Interval != price.BillingInterval)
                    {
                        actions.Add(new("plan_price", price.LookupKey, "conflict", existing.Id,
                            $"Stripe price differs (amount {existing.UnitAmount} {existing.Currency} / {existing.Recurring?.Interval}); not linked."));
                        continue;
                    }
                    if (!dryRun)
                    {
                        await _catalog.SetPlanPriceStripeIdAsync(price.Id, existing.Id, ct);
                        if (stripeProductId is null) { stripeProductId = existing.ProductId; await _catalog.SetPlanStripeProductIdAsync(plan.Id, stripeProductId, ct); }
                    }
                    actions.Add(new("plan_price", price.LookupKey, dryRun ? "would_link" : "linked", existing.Id, null));
                    if (!dryRun) await ReconcilePriceAsync("plan_price", price.LookupKey, existing.Id, planNickname, planPriceMeta, dryRun, actions, ct);
                    continue;
                }

                if (dryRun)
                {
                    if (stripeProductId is null) actions.Add(new("plan", plan.Key, "would_create_product", null, plan.Name));
                    stripeProductId ??= "(new)";
                    actions.Add(new("plan_price", price.LookupKey, "would_create_price", null, $"{price.UnitAmountMinor} {price.Currency}/{price.BillingInterval}"));
                    continue;
                }
                if (stripeProductId is null)
                {
                    var product = await _stripe.CreateProductAsync(planProductName, plan.Description, planMeta, $"nexa-plan-product-{plan.Id}", ct);
                    stripeProductId = product.Id;
                    await _catalog.SetPlanStripeProductIdAsync(plan.Id, product.Id, ct);
                    actions.Add(new("plan", plan.Key, "created_product", product.Id, null));
                }
                var created = await _stripe.CreatePriceAsync(stripeProductId, price.UnitAmountMinor, price.Currency, price.BillingInterval, price.LookupKey,
                    new Dictionary<string, string>(planPriceMeta) { ["nexa_plan_price_id"] = price.Id.ToString(), ["nexa_version"] = price.Version.ToString() },
                    $"nexa-plan-price-{price.Id}", ct, planNickname);
                await _catalog.SetPlanPriceStripeIdAsync(price.Id, created.Id, ct);
                actions.Add(new("plan_price", price.LookupKey, "created_price", created.Id, null));
            }
        }

        var addons = (await _catalog.ListAddonsAsync(productCode, ct)).Where(a => a.IsActive).ToList();
        var addonPrices = await _catalog.ListAddonPricesAsync(addons.Select(a => a.Id), ct);
        foreach (var addon in addons)
        {
            var stripeProductId = addon.StripeProductId;
            var addonProductName = StripeNaming.AddonProduct(ProductName(addon.ProductKey), addon.Name);
            var addonMeta = StripeNaming.Metadata(live, addon.ProductKey, addonCode: addon.Code);
            if (stripeProductId is not null) await ReconcileProductAsync("addon", addon.Code, stripeProductId, addonProductName, addonMeta, dryRun, actions, ct);
            foreach (var price in addonPrices.Where(p => p.AddonId == addon.Id))
            {
                if (!NexaApi.Billing.Domain.BillingCurrency.IsUsd(price.Currency))
                {
                    actions.Add(new("addon_price", price.LookupKey, "blocked_non_usd", null, $"currency {price.Currency}; billing is USD only"));
                    continue;
                }
                var interval = price.BillingInterval == "one_time" ? null : price.BillingInterval;
                var addonNickname = StripeNaming.PriceNickname(addonProductName, price.BillingInterval);
                if (!string.IsNullOrEmpty(price.StripePriceId))
                {
                    actions.Add(new("addon_price", price.LookupKey, "already_linked", price.StripePriceId, null));
                    await ReconcilePriceAsync("addon_price", price.LookupKey, price.StripePriceId, addonNickname, addonMeta, dryRun, actions, ct);
                    continue;
                }
                var existing = await _stripe.FindPriceByLookupKeyAsync(price.LookupKey, ct);
                if (existing is not null)
                {
                    if (existing.UnitAmount != price.UnitAmountMinor || existing.Recurring?.Interval != interval)
                    {
                        actions.Add(new("addon_price", price.LookupKey, "conflict", existing.Id, "Stripe price differs; not linked."));
                        continue;
                    }
                    if (!dryRun)
                    {
                        await _catalog.SetAddonPriceStripeIdAsync(price.Id, existing.Id, ct);
                        if (stripeProductId is null) { stripeProductId = existing.ProductId; await _catalog.SetAddonStripeProductIdAsync(addon.Id, stripeProductId, ct); }
                    }
                    actions.Add(new("addon_price", price.LookupKey, dryRun ? "would_link" : "linked", existing.Id, null));
                    if (!dryRun) await ReconcilePriceAsync("addon_price", price.LookupKey, existing.Id, addonNickname, addonMeta, dryRun, actions, ct);
                    continue;
                }
                if (dryRun)
                {
                    if (stripeProductId is null) actions.Add(new("addon", addon.Code, "would_create_product", null, addon.Name));
                    stripeProductId ??= "(new)";
                    actions.Add(new("addon_price", price.LookupKey, "would_create_price", null, $"{price.UnitAmountMinor} {price.Currency} {price.BillingInterval}"));
                    continue;
                }
                if (stripeProductId is null)
                {
                    var product = await _stripe.CreateProductAsync(addonProductName, addon.Description, addonMeta, $"nexa-addon-product-{addon.Id}", ct);
                    stripeProductId = product.Id;
                    await _catalog.SetAddonStripeProductIdAsync(addon.Id, product.Id, ct);
                    actions.Add(new("addon", addon.Code, "created_product", product.Id, null));
                }
                var created = await _stripe.CreatePriceAsync(stripeProductId, price.UnitAmountMinor, price.Currency, interval, price.LookupKey,
                    new Dictionary<string, string>(addonMeta) { ["nexa_addon_price_id"] = price.Id.ToString() }, $"nexa-addon-price-{price.Id}", ct, addonNickname);
                await _catalog.SetAddonPriceStripeIdAsync(price.Id, created.Id, ct);
                actions.Add(new("addon_price", price.LookupKey, "created_price", created.Id, null));
            }
        }
        return actions;
    }

    /// <summary>Renames a linked Stripe product in place when its name or canonical metadata differ. The product id never changes.</summary>
    private async Task ReconcileProductAsync(string kind, string key, string productId, string name, Dictionary<string, string> meta, bool dryRun,
        List<CatalogSyncAction> actions, CancellationToken ct)
    {
        var current = await _stripe.GetProductAsync(productId, ct);
        if (current.Name == name && Covers(current.Metadata, meta)) return;
        if (!dryRun) await _stripe.UpdateProductAsync(productId, name, meta, ct);
        actions.Add(new(kind, key, dryRun ? "would_rename" : "renamed", productId, $"{current.Name} → {name}"));
    }

    /// <summary>Sets the nickname / canonical metadata of a linked Stripe price in place. Amount, currency and interval are never touched.</summary>
    private async Task ReconcilePriceAsync(string kind, string key, string priceId, string nickname, Dictionary<string, string> meta, bool dryRun,
        List<CatalogSyncAction> actions, CancellationToken ct)
    {
        var current = await _stripe.GetPriceAsync(priceId, ct);
        if (current.Nickname == nickname && Covers(current.Metadata, meta)) return;
        if (!dryRun) await _stripe.UpdatePriceAsync(priceId, nickname, meta, ct);
        actions.Add(new(kind, key, dryRun ? "would_rename" : "renamed", priceId, $"{current.Nickname ?? "(none)"} → {nickname}"));
    }

    private static bool Covers(IDictionary<string, string>? actual, Dictionary<string, string> expected) =>
        expected.All(kv => actual is not null && actual.TryGetValue(kv.Key, out var v) && v == kv.Value);
}
