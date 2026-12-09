using NexaApi.Admin.DTOs.Catalog;
using NexaApi.Admin.Options;

namespace NexaApi.Admin.Services;

public interface IProductCatalogService
{
    /// <summary>Configured products plus any product prefix discovered in the features table.</summary>
    List<ProductDefinition> GetProductDefinitions(IEnumerable<string> featureKeys);

    Task<List<ProductDto>> ListProductsAsync(CancellationToken cancellationToken = default);
    Task<ProductDto> CreateProductAsync(CreateProductRequest request, CancellationToken cancellationToken = default);

    Task<List<FeatureDto>> ListFeaturesAsync(CancellationToken cancellationToken = default);
    Task<FeatureDto> CreateFeatureAsync(CreateFeatureRequest request, CancellationToken cancellationToken = default);
    Task<FeatureDto> UpdateFeatureAsync(string key, UpdateFeatureRequest request, CancellationToken cancellationToken = default);
    Task DeleteFeatureAsync(string key, CancellationToken cancellationToken = default);
}
