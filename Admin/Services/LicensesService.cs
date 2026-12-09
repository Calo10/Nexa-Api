using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Licenses;

namespace NexaApi.Admin.Services;

public class LicensesService : ILicensesService
{
    private readonly IOrganizationsRepository _organizations;
    private readonly ILicenseResolver _resolver;
    private readonly IProductCatalogService _products;

    public LicensesService(IOrganizationsRepository organizations, ILicenseResolver resolver, IProductCatalogService products)
    {
        _organizations = organizations;
        _resolver = resolver;
        _products = products;
    }

    public async Task<LicenseMatrixDto> GetMatrixAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await _resolver.LoadSnapshotAsync(cancellationToken);
        var products = _products.GetProductDefinitions(snapshot.Features.Select(f => f.Key));
        var featureKeys = snapshot.Features.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orgs = await _organizations.ListAsync(null, null, cancellationToken);

        var rows = orgs.OrderBy(o => o.Name).Select(o =>
        {
            var resolved = _resolver.Resolve(o.Id, snapshot);
            return new LicenseRowDto(o.Id, o.Name, o.Status, LicenseMapping.ToProductLicenses(resolved, products));
        }).ToList();

        return new LicenseMatrixDto(
            products.Select(p => new ProductRefDto(p.Key, p.Name, p.Color, featureKeys.Contains(FeatureValue.LicenseKey(p.Key)))).ToList(),
            rows);
    }
}
