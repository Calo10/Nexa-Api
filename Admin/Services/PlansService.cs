using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Catalog;
using NexaApi.Admin.Exceptions;

namespace NexaApi.Admin.Services;

public class PlansService : IPlansService
{
    private readonly ICatalogRepository _catalog;
    private readonly IAuditService _audit;
    public PlansService(ICatalogRepository catalog, IAuditService audit)
    {
        _catalog = catalog;
        _audit = audit;
    }

    public async Task<List<PlanDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var plans = await _catalog.ListPlansAsync(cancellationToken);
        var features = await _catalog.ListPlanFeaturesAsync(null, cancellationToken);
        return plans.Select(p => ToDto(p, features)).ToList();
    }

    public async Task<PlanDto> GetAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        var plan = await _catalog.GetPlanAsync(planId, cancellationToken) ?? throw AdminApiException.NotFound("Plan not found.");
        return ToDto(plan, await _catalog.ListPlanFeaturesAsync(planId, cancellationToken));
    }

    public async Task<PlanDto> CreateAsync(UpsertPlanRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim().ToLowerInvariant();
        if (!Validation.IsPlanKey(key))
            throw AdminApiException.BadRequest("Plan key must be 1-50 lowercase letters, digits, '-' or '_'.");
        if (await _catalog.GetPlanByKeyAsync(key!, cancellationToken) is not null)
            throw AdminApiException.Conflict($"Plan '{key}' already exists.");
        var productKey = request.ProductKey?.Trim().ToLowerInvariant();
        if (!Validation.IsProductKey(productKey))
            throw AdminApiException.BadRequest("Every plan belongs to a product: productKey is required.");

        var plan = BuildRecord(request);
        plan.Key = key!;
        plan.ProductKey = productKey;
        var id = await _catalog.CreatePlanAsync(plan, cancellationToken);
        await _audit.LogAsync("plan.created", null, "plan", id, new { plan.Key, plan.ProductKey, plan.Name, plan.PriceCents, plan.Interval }, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<PlanDto> UpdateAsync(Guid planId, UpsertPlanRequest request, CancellationToken cancellationToken = default)
    {
        var existing = await _catalog.GetPlanAsync(planId, cancellationToken) ?? throw AdminApiException.NotFound("Plan not found.");
        var updated = BuildRecord(request);
        updated.Id = planId;
        updated.Key = existing.Key; // keys are referenced by Stripe price mapping in Nexa-Api: immutable here.
        await _catalog.UpdatePlanAsync(updated, cancellationToken);
        await _audit.LogAsync("plan.updated", null, "plan", planId, new
        {
            existing.Key,
            before = new { existing.Name, existing.Interval, existing.Currency, existing.PriceCents, existing.TrialDays, existing.IsActive },
            after = new { updated.Name, updated.Interval, updated.Currency, updated.PriceCents, updated.TrialDays, updated.IsActive }
        }, cancellationToken);
        return await GetAsync(planId, cancellationToken);
    }

    public async Task DeleteAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        var existing = await _catalog.GetPlanAsync(planId, cancellationToken) ?? throw AdminApiException.NotFound("Plan not found.");
        if (existing.SubscriptionCount > 0)
            throw AdminApiException.Conflict("This plan has subscriptions. Deactivate it instead of deleting it.");

        var features = await _catalog.ListPlanFeaturesAsync(planId, cancellationToken);
        if (!await _catalog.DeletePlanAsync(planId, cancellationToken))
            throw AdminApiException.Conflict("The plan could not be deleted.");
        await _audit.LogAsync("plan.deleted", null, "plan", planId, new
        {
            existing.Key, existing.Name, features = features.Select(f => new { f.FeatureKey, f.ValueJson })
        }, cancellationToken);
    }

    public async Task<PlanDto> ReplaceFeaturesAsync(Guid planId, ReplacePlanFeaturesRequest request, CancellationToken cancellationToken = default)
    {
        var plan = await _catalog.GetPlanAsync(planId, cancellationToken) ?? throw AdminApiException.NotFound("Plan not found.");
        var known = (await _catalog.ListFeaturesAsync(cancellationToken)).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);

        var rows = new List<PlanFeatureRecord>();
        foreach (var item in request.Features ?? [])
        {
            if (!known.Contains(item.FeatureKey))
                throw AdminApiException.BadRequest($"Unknown feature '{item.FeatureKey}'.");
            if (plan.ProductKey is not null &&
                !string.Equals(FeatureValue.ProductOf(item.FeatureKey), plan.ProductKey, StringComparison.OrdinalIgnoreCase))
                throw AdminApiException.BadRequest($"'{item.FeatureKey}' does not belong to {plan.ProductKey}: this plan only defines {plan.ProductKey} features.");
            if (FeatureValue.IsLicenseKey(item.FeatureKey))
                throw AdminApiException.BadRequest($"'{item.FeatureKey}' is not set in plans: the license comes from the product subscription.");
            if (!FeatureValue.TryNormalize(item.ValueJson, out var json))
                throw AdminApiException.BadRequest($"Value for '{item.FeatureKey}' is not valid JSON.");
            if (rows.Any(r => r.FeatureKey == item.FeatureKey))
                throw AdminApiException.BadRequest($"Feature '{item.FeatureKey}' is listed twice.");
            rows.Add(new PlanFeatureRecord { PlanId = planId, FeatureKey = item.FeatureKey, ValueJson = json });
        }

        var before = await _catalog.ListPlanFeaturesAsync(planId, cancellationToken);
        await _catalog.ReplacePlanFeaturesAsync(planId, rows, cancellationToken);
        await _audit.LogAsync("plan.features_updated", null, "plan", planId, new
        {
            plan.Key,
            before = before.ToDictionary(f => f.FeatureKey, f => f.ValueJson),
            after = rows.ToDictionary(f => f.FeatureKey, f => f.ValueJson)
        }, cancellationToken);
        return await GetAsync(planId, cancellationToken);
    }

    private static PlanDto ToDto(PlanRecord p, IEnumerable<PlanFeatureRecord> features) => new(
        p.Id, p.Key, p.ProductKey, p.Name, p.Interval, p.Currency, p.PriceCents, p.TrialDays, p.IsActive,
        p.CreatedAt, p.SubscriptionCount,
        features.Where(f => f.PlanId == p.Id && !FeatureValue.IsLicenseKey(f.FeatureKey)).OrderBy(f => f.FeatureKey)
            .Select(f => new PlanFeatureDto(f.FeatureKey, f.ValueJson, FeatureValue.KindOf(f.ValueJson))).ToList());

    private static PlanRecord BuildRecord(UpsertPlanRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 100)
            throw AdminApiException.BadRequest("Plan name is required (max 100 characters).");
        if (!Validation.OneOf(r.Interval, Validation.PlanIntervals))
            throw AdminApiException.BadRequest("Interval must be 'month' or 'year'.");
        var currency = string.IsNullOrWhiteSpace(r.Currency) ? "USD" : r.Currency.Trim().ToUpperInvariant();
        if (currency.Length != 3) throw AdminApiException.BadRequest("Currency must be a 3-letter ISO code.");
        if (r.PriceCents < 0) throw AdminApiException.BadRequest("Price cannot be negative.");
        if (r.TrialDays is < 0 or > 365) throw AdminApiException.BadRequest("Trial days must be between 0 and 365.");

        return new PlanRecord
        {
            Name = r.Name.Trim(), Interval = r.Interval, Currency = currency,
            PriceCents = r.PriceCents, TrialDays = r.TrialDays, IsActive = r.IsActive
        };
    }
}
