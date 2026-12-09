using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;

namespace NexaApi.Admin.Exceptions;

public class AdminApiExceptionFilter : IExceptionFilter
{
    private readonly ILogger<AdminApiExceptionFilter> _logger;

    public AdminApiExceptionFilter(ILogger<AdminApiExceptionFilter> logger)
    {
        _logger = logger;
    }

    public void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case AdminApiException ex:
                context.Result = new ObjectResult(new { error = ex.Message, code = ex.Code }) { StatusCode = ex.StatusCode };
                context.ExceptionHandled = true;
                break;

            // 2601/2627 = unique index / constraint violation
            case SqlException sql when sql.Number is 2601 or 2627:
                _logger.LogWarning(sql, "Unique constraint violation");
                context.Result = new ObjectResult(new { error = "A record with the same key already exists.", code = "conflict" })
                    { StatusCode = StatusCodes.Status409Conflict };
                context.ExceptionHandled = true;
                break;

            // 547 = CHECK / FK constraint violation
            case SqlException sql when sql.Number == 547:
                _logger.LogWarning(sql, "Constraint violation");
                context.Result = new ObjectResult(new { error = "The change violates a database constraint.", code = "constraint" })
                    { StatusCode = StatusCodes.Status400BadRequest };
                context.ExceptionHandled = true;
                break;
        }
    }
}
