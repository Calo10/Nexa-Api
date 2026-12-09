using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Catalog;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/plans")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class PlansController : ControllerBase
{
    private readonly IPlansService _plansService;

    public PlansController(IPlansService plansService)
    {
        _plansService = plansService;
    }

    [Authorize(Policy = ConsolePolicies.PlansRead)]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<PlanDto>))]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await _plansService.ListAsync(cancellationToken));

    [Authorize(Policy = ConsolePolicies.PlansRead)]
    [HttpGet("{planId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PlanDto))]
    public async Task<IActionResult> Get(Guid planId, CancellationToken cancellationToken) =>
        Ok(await _plansService.GetAsync(planId, cancellationToken));

    [Authorize(Policy = ConsolePolicies.PlansManage)]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(PlanDto))]
    public async Task<IActionResult> Create([FromBody] UpsertPlanRequest request, CancellationToken cancellationToken)
    {
        var plan = await _plansService.CreateAsync(request, cancellationToken);
        return Created($"/api/plans/{plan.Id}", plan);
    }

    [Authorize(Policy = ConsolePolicies.PlansManage)]
    [HttpPut("{planId:guid}")]
    public async Task<IActionResult> Update(Guid planId, [FromBody] UpsertPlanRequest request, CancellationToken cancellationToken) =>
        Ok(await _plansService.UpdateAsync(planId, request, cancellationToken));

    [Authorize(Policy = ConsolePolicies.PlansManage)]
    [HttpDelete("{planId:guid}")]
    public async Task<IActionResult> Delete(Guid planId, CancellationToken cancellationToken)
    {
        await _plansService.DeleteAsync(planId, cancellationToken);
        return NoContent();
    }

    [Authorize(Policy = ConsolePolicies.FeaturesManage)]
    [HttpPut("{planId:guid}/features")]
    public async Task<IActionResult> ReplaceFeatures(Guid planId, [FromBody] ReplacePlanFeaturesRequest request, CancellationToken cancellationToken) =>
        Ok(await _plansService.ReplaceFeaturesAsync(planId, request, cancellationToken));
}
