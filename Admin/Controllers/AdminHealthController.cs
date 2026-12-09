using NexaApi.Admin.Exceptions;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.Data;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/health")]
[AllowAnonymous]
public class AdminHealthController : ControllerBase
{
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly ILogger<AdminHealthController> _logger;

    public AdminHealthController(IDbConnectionFactory connectionFactory, ILogger<AdminHealthController> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: cancellationToken));
            return Ok(new { status = "ok", database = "ok" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database health check failed");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { status = "degraded", database = "unreachable" });
        }
    }
}
