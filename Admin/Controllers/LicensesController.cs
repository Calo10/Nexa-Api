using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Licenses;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/licenses")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class LicensesController : ControllerBase
{
    private readonly ILicensesService _licensesService;

    public LicensesController(ILicensesService licensesService)
    {
        _licensesService = licensesService;
    }

    /// <summary>Organizations × products matrix with the effective license and where it comes from.</summary>
    [Authorize(Policy = ConsolePolicies.SubscriptionsRead)]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(LicenseMatrixDto))]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await _licensesService.GetMatrixAsync(cancellationToken));
}
