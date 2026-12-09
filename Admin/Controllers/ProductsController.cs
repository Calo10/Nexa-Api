using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Catalog;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/products")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class ProductsController : ControllerBase
{
    private readonly IProductCatalogService _catalogService;

    public ProductsController(IProductCatalogService catalogService)
    {
        _catalogService = catalogService;
    }

    [Authorize(Policy = ConsolePolicies.ProductsRead)]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<ProductDto>))]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await _catalogService.ListProductsAsync(cancellationToken));

    /// <summary>Configures a product by creating its "{key}.enabled" license feature.</summary>
    [Authorize(Policy = ConsolePolicies.ProductsManage)]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(ProductDto))]
    public async Task<IActionResult> Create([FromBody] CreateProductRequest request, CancellationToken cancellationToken)
    {
        var product = await _catalogService.CreateProductAsync(request, cancellationToken);
        return Created($"/api/products/{product.Key}", product);
    }
}
