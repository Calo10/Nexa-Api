using Microsoft.Extensions.Options;
using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Catalog;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Options;

namespace NexaApi.Admin.Services;

/// <summary>
/// A product is a feature-key prefix ("nexthire.*", "leadsphere.*"). Its license switch is the
/// "{product}.enabled" feature; the remaining features of the prefix are capabilities and limits.
/// </summary>
public class ProductCatalogService : IProductCatalogService
{
    private readonly ICatalogRepository _catalog;
    private readonly ILicenseResolver _resolver;
    private readonly IOrganizationsRepository _organizations;
    private readonly IAuditService _audit;
    private readonly IOptionsMonitor<AdminOptions> _options;

    public ProductCatalogService(ICatalogRepository catalog, ILicenseResolver resolver, IOrganizationsRepository organizations,
        IAuditService audit, IOptionsMonitor<AdminOptions> options)
    {
        _catalog = catalog;
        _resolver = resolver;
        _organizations = organizations;
        _audit = audit;
        _options = options;
    }

    public List<ProductDefinition> GetProductDefinitions(IEnumerable<string> featureKeys)
    {
        var known = _options.CurrentValue.Products.Where(p => !string.IsNullOrWhiteSpace(p.Key)).ToList();
        var result = new List<ProductDefinition>(known);
        foreach (var prefix in featureKeys.Select(FeatureValue.ProductOf).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p))
        {
            if (result.Any(p => string.Equals(p.Key, prefix, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new ProductDefinition { Key = prefix, Name = char.ToUpperInvariant(prefix[0]) + prefix[1..] });
        }
        return result;
    }

    public async Task<List<ProductDto>> ListProductsAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await _resolver.LoadSnapshotAsync(cancellationToken);
        var orgs = await _organizations.ListAsync(null, null, cancellationToken);
        var resolved = orgs.Select(o => _resolver.Resolve(o.Id, snapshot)).ToList();
        var featureDtos = BuildFeatureDtos(snapshot);
        var knownKeys = _options.CurrentValue.Products.Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return GetProductDefinitions(snapshot.Features.Select(f => f.Key)).Select(def =>
        {
            var licenseKey = FeatureValue.LicenseKey(def.Key);
            var features = featureDtos.Where(f => string.Equals(f.ProductKey, def.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            var configured = features.Any(f => string.Equals(f.Key, licenseKey, StringComparison.OrdinalIgnoreCase));

            var plans = snapshot.Plans
                .Where(p => string.Equals(p.ProductKey, def.Key, StringComparison.OrdinalIgnoreCase))
                .Select(p => new ProductPlanDto(p.Id, p.Key, p.Name, p.IsActive, p.PriceCents, p.Interval, p.Currency,
                    snapshot.Subscriptions.Count(s => s.PlanId == p.Id)))
                .ToList();

            var licensed = resolved.Count(r => r.Products.TryGetValue(def.Key, out var rp) && rp.Licensed);

            return new ProductDto(def.Key, def.Name, def.Description, def.Color, knownKeys.Contains(def.Key), configured,
                licenseKey, licensed, features, plans);
        }).ToList();
    }

    public async Task<ProductDto> CreateProductAsync(CreateProductRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim().ToLowerInvariant();
        if (!Validation.IsProductKey(key))
            throw AdminApiException.BadRequest("Product key must be 2-50 lowercase letters, digits or underscores, starting with a letter.");

        var licenseKey = FeatureValue.LicenseKey(key!);
        if (await _catalog.GetFeatureAsync(licenseKey, cancellationToken) is not null)
            throw AdminApiException.Conflict($"Product '{key}' is already configured.");

        var name = GetProductDefinitions([licenseKey]).First(p => p.Key == key).Name;
        await _catalog.CreateFeatureAsync(licenseKey,
            string.IsNullOrWhiteSpace(request.Description) ? $"Enable {name} product" : request.Description.Trim(), cancellationToken);
        await _audit.LogAsync("product.created", null, "product", null, new { productKey = key, licenseKey }, cancellationToken);

        return (await ListProductsAsync(cancellationToken)).First(p => p.Key == key);
    }

    public async Task<List<FeatureDto>> ListFeaturesAsync(CancellationToken cancellationToken = default) =>
        BuildFeatureDtos(await _resolver.LoadSnapshotAsync(cancellationToken));

    public async Task<FeatureDto> CreateFeatureAsync(CreateFeatureRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim().ToLowerInvariant();
        if (!Validation.IsFeatureKey(key))
            throw AdminApiException.BadRequest("Feature key must look like 'product.feature' (lowercase letters, digits, underscores).");
        if (await _catalog.GetFeatureAsync(key!, cancellationToken) is not null)
            throw AdminApiException.Conflict($"Feature '{key}' already exists.");

        await _catalog.CreateFeatureAsync(key!, TrimOrNull(request.Description, 400), cancellationToken);
        await _audit.LogAsync("feature.created", null, "feature", null, new { featureKey = key, request.Description }, cancellationToken);
        return (await ListFeaturesAsync(cancellationToken)).First(f => f.Key == key);
    }

    public async Task<FeatureDto> UpdateFeatureAsync(string key, UpdateFeatureRequest request, CancellationToken cancellationToken = default)
    {
        var existing = await _catalog.GetFeatureAsync(key, cancellationToken) ?? throw AdminApiException.NotFound("Feature not found.");
        await _catalog.UpdateFeatureAsync(existing.Key, TrimOrNull(request.Description, 400), cancellationToken);
        await _audit.LogAsync("feature.updated", null, "feature", null,
            new { featureKey = existing.Key, before = existing.Description, after = request.Description }, cancellationToken);
        return (await ListFeaturesAsync(cancellationToken)).First(f => f.Key == existing.Key);
    }

    public async Task DeleteFeatureAsync(string key, CancellationToken cancellationToken = default)
    {
        var existing = await _catalog.GetFeatureAsync(key, cancellationToken) ?? throw AdminApiException.NotFound("Feature not found.");
        var snapshot = await _resolver.LoadSnapshotAsync(cancellationToken);
        var planValues = snapshot.PlanFeatures.Where(pf => pf.FeatureKey == existing.Key).Select(pf => new { pf.PlanId, pf.ValueJson }).ToList();
        var overrides = snapshot.Overrides.Where(o => o.FeatureKey == existing.Key).Select(o => new { o.OrgId, o.ValueJson }).ToList();

        await _catalog.DeleteFeatureAsync(existing.Key, cancellationToken);
        await _audit.LogAsync("feature.deleted", null, "feature", null,
            new { featureKey = existing.Key, existing.Description, planValues, overrides }, cancellationToken);
    }

    private static List<FeatureDto> BuildFeatureDtos(LicensingSnapshot snapshot) =>
        snapshot.Features.Select(f =>
        {
            var planValues = snapshot.PlanFeatures.Where(pf => pf.FeatureKey == f.Key).ToList();
            var overrides = snapshot.Overrides.Where(o => o.FeatureKey == f.Key).ToList();
            var kind = FeatureValue.InferKind(f.Key, planValues.Select(v => v.ValueJson).Concat(overrides.Select(o => o.ValueJson)));
            return new FeatureDto(f.Key, f.Description, FeatureValue.ProductOf(f.Key), kind, f.CreatedAt, planValues.Count, overrides.Count);
        }).ToList();

    private static string? TrimOrNull(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length > max ? trimmed[..max] : trimmed;
    }
}
