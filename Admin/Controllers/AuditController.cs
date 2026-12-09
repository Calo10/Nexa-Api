using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Audit;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/audit")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class AuditController : ControllerBase
{
    private readonly IAuditService _auditService;

    public AuditController(IAuditService auditService)
    {
        _auditService = auditService;
    }

    [Authorize(Policy = ConsolePolicies.AuditRead)]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<AuditEntryDto>))]
    public async Task<IActionResult> List([FromQuery] Guid? orgId, [FromQuery] string? action, [FromQuery] int take = 100, CancellationToken cancellationToken = default) =>
        Ok(await _auditService.ListAsync(orgId, action, take, cancellationToken));
}
