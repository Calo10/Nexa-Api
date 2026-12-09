using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Catalog;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/features")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class AdminFeaturesController : ControllerBase
{
    private readonly IProductCatalogService _catalogService;

    public AdminFeaturesController(IProductCatalogService catalogService)
    {
        _catalogService = catalogService;
    }

    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<FeatureDto>))]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await _catalogService.ListFeaturesAsync(cancellationToken));

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(FeatureDto))]
    public async Task<IActionResult> Create([FromBody] CreateFeatureRequest request, CancellationToken cancellationToken)
    {
        var feature = await _catalogService.CreateFeatureAsync(request, cancellationToken);
        return Created($"/api/features/{feature.Key}", feature);
    }

    [HttpPatch("{key}")]
    public async Task<IActionResult> Update(string key, [FromBody] UpdateFeatureRequest request, CancellationToken cancellationToken) =>
        Ok(await _catalogService.UpdateFeatureAsync(key, request, cancellationToken));

    [HttpDelete("{key}")]
    public async Task<IActionResult> Delete(string key, CancellationToken cancellationToken)
    {
        await _catalogService.DeleteFeatureAsync(key, cancellationToken);
        return NoContent();
    }
}
