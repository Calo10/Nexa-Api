using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;

namespace NexaApi.Billing.Controllers;

/// <summary>Public catalog: products, public plans with current prices, advertised entitlements and add-ons. No authentication.</summary>
[ApiController]
[Route("v1/billing/products")]
[AllowAnonymous]
[EnableRateLimiting(BillingModule.PublicRateLimit)]
[TypeFilter(typeof(BillingExceptionFilter))]
public class BillingCatalogController : ControllerBase
{
    private readonly BillingCatalogRepository _catalog;

    public BillingCatalogController(BillingCatalogRepository catalog) => _catalog = catalog;

    [HttpGet]
    public async Task<IActionResult> ListProducts(CancellationToken ct)
    {
        var products = await _catalog.ListProductsAsync(activeOnly: true, ct);
        return Ok(products.Select(p => new { code = p.Code, name = p.Name, description = p.Description }));
    }

    [HttpGet("{product}")]
    public async Task<IActionResult> GetProduct(string product, CancellationToken ct)
    {
        var p = await _catalog.GetProductAsync(product, ct);
        if (p is null || !p.IsActive) throw BillingException.NotFound("Product not found.");

        var features = (await _catalog.ListFeaturesAsync(p.Code, ct))
            .Where(f => f.IsCustomerVisible && RolloutStatus.IsAdvertised(f.RolloutStatus)).ToList();
        var plans = (await _catalog.ListPlansAsync(p.Code, ct)).Where(x => x.IsActive && x.IsPublic && !x.IsCustom).OrderBy(x => x.TierRank).ToList();
        var prices = await _catalog.ListPlanPricesAsync(plans.Select(x => x.Id), ct);
        var values = await _catalog.GetPlanValuesForPlansAsync(plans.Select(x => x.Id), ct);
        var now = DateTimeOffset.UtcNow;

        var addons = (await _catalog.ListAddonsAsync(p.Code, ct)).Where(a => a.IsActive && a.IsPublic).ToList();
        var addonPrices = await _catalog.ListAddonPricesAsync(addons.Select(a => a.Id), ct);

        return Ok(new
        {
            code = p.Code,
            name = p.Name,
            description = p.Description,
            plans = plans.Select(plan => new
            {
                key = plan.Key,
                name = plan.Name,
                description = plan.Description,
                tierRank = plan.TierRank,
                trialDays = plan.TrialDays,
                prices = prices
                    .Where(x => x.PlanId == plan.Id && x.IsActive && x.IsPublic && x.EffectiveFrom <= now && (x.EffectiveTo is null || x.EffectiveTo > now))
                    .GroupBy(x => (x.BillingInterval, x.Currency)).Select(g => g.OrderByDescending(x => x.Version).First())
                    .Select(x => new { interval = x.BillingInterval, currency = x.Currency, amountMinor = x.UnitAmountMinor, version = x.Version, purchasable = x.StripePriceId is not null }),
                entitlements = features.ToDictionary(
                    f => FeatureKeys.Short(p.Code, f.Key),
                    f =>
                    {
                        var raw = values.FirstOrDefault(v => v.PlanId == plan.Id && string.Equals(v.FeatureKey, f.Key, StringComparison.OrdinalIgnoreCase)).ValueJson;
                        var v = EntitlementValue.Parse(raw);
                        return (object)new
                        {
                            type = f.ValueType,
                            enabled = f.ValueType == FeatureValueType.Boolean ? v.Enabled == true : v.IsUnlimited || v.Limit > 0,
                            limit = f.ValueType == FeatureValueType.Boolean || v.IsUnlimited ? null : v.Limit,
                            unlimited = v.IsUnlimited,
                            unit = f.Unit,
                            rollout = f.RolloutStatus,
                        };
                    }),
            }),
            addons = addons.Select(a => new
            {
                code = a.Code,
                name = a.Name,
                description = a.Description,
                kind = a.Kind,
                creditType = a.CreditType,
                creditAmount = a.CreditAmount,
                validityMonths = a.ValidityMonths,
                provisional = a.IsProvisional,
                prices = addonPrices.Where(x => x.AddonId == a.Id).Select(x => new { interval = x.BillingInterval, currency = x.Currency, amountMinor = x.UnitAmountMinor }),
            }),
        });
    }
}
