using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Stripe;

namespace NexaApi.Billing.Auth;

/// <summary>Correlation id for every request: honours X-Correlation-Id (sanitized) or creates one; echoed in the response and log scope.</summary>
public class CorrelationIdMiddleware
{
    public const string Header = "X-Correlation-Id";
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[Header].ToString();
        var id = !string.IsNullOrWhiteSpace(incoming) && incoming.Length <= 100 && incoming.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.')
            ? incoming
            : Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        context.Items[Header] = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[Header] = id;
            return Task.CompletedTask;
        });
        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
            await _next(context);
    }
}

public static class BillingHttpContextExtensions
{
    public static string? CorrelationId(this HttpContext ctx) => ctx.Items.TryGetValue(CorrelationIdMiddleware.Header, out var v) ? v as string : null;
}

/// <summary>Maps billing / Stripe exceptions to a stable error body: { error: { code, message, details }, correlationId }.</summary>
public class BillingExceptionFilter : IExceptionFilter
{
    private readonly ILogger<BillingExceptionFilter> _logger;

    public BillingExceptionFilter(ILogger<BillingExceptionFilter> logger) => _logger = logger;

    public void OnException(ExceptionContext context)
    {
        var correlationId = context.HttpContext.CorrelationId();
        switch (context.Exception)
        {
            case BillingException be:
                context.Result = Error(be.StatusCode, be.Code, be.Message, be.Details, correlationId);
                context.ExceptionHandled = true;
                break;
            case StripeException se:
                _logger.LogError(se, "Stripe error {Code} ({Type})", se.StripeError?.Code, se.StripeError?.Type);
                var status = se.StripeError?.Type is "card_error" or "invalid_request_error" ? 402 : 502;
                // Stripe messages are safe for operators but do not leak keys; keep them short.
                context.Result = Error(status, "stripe_error", se.StripeError?.Message ?? "Payment provider error.", new { stripeCode = se.StripeError?.Code }, correlationId);
                context.ExceptionHandled = true;
                break;
            case OperationCanceledException when context.HttpContext.RequestAborted.IsCancellationRequested:
                context.Result = new StatusCodeResult(499);
                context.ExceptionHandled = true;
                break;
            default:
                _logger.LogError(context.Exception, "Unhandled billing error");
                context.Result = Error(500, "internal_error", "An unexpected error occurred.", null, correlationId);
                context.ExceptionHandled = true;
                break;
        }
    }

    public static ObjectResult Error(int status, string code, string message, object? details, string? correlationId) =>
        new(new { error = new { code, message, details }, correlationId }) { StatusCode = status };
}

/// <summary>Who performed an administrative action, for billing_events / audit_log.</summary>
public static class BillingActor
{
    /// <summary>
    /// Platform admin → "admin:{email}" (from the validated token; the X-Nexa-Actor header is ignored so a human cannot impersonate another).
    /// Service client → "service:{client}" or "service:{client}/{X-Nexa-Actor}" (the console operator relayed by a trusted service).
    /// </summary>
    public static string Of(HttpContext ctx)
    {
        var user = ctx.User;
        var adminIdentity = user.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == PlatformAdminAuth.Scheme);
        if (adminIdentity is not null)
        {
            var email = adminIdentity.FindFirst("email")?.Value ?? adminIdentity.FindFirst("sub")?.Value ?? "unknown";
            return $"admin:{Clean(email)}";
        }
        var client = user.FindFirst(ServiceAuth.ClientClaim)?.Value ?? "unknown";
        var human = Clean(ctx.Request.Headers["X-Nexa-Actor"].ToString());
        return string.IsNullOrWhiteSpace(human) ? $"service:{client}" : $"service:{client}/{human}";
    }

    private static string Clean(string value) => new(value.Where(ch => !char.IsControl(ch)).Take(150).ToArray());
}

/// <summary>Org-scoped caller from the Nexa JWT.</summary>
public sealed record OrgCaller(Guid UserId, Guid OrgId, string Role, string? Email)
{
    public static OrgCaller? From(ClaimsPrincipal user)
    {
        var sub = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var org = user.FindFirst("org_id")?.Value;
        var role = user.FindFirst("role")?.Value ?? user.FindFirst(ClaimTypes.Role)?.Value ?? "member";
        var email = user.FindFirst("email")?.Value ?? user.FindFirst(ClaimTypes.Email)?.Value;
        return Guid.TryParse(sub, out var u) && Guid.TryParse(org, out var o) ? new OrgCaller(u, o, role, email) : null;
    }
}
