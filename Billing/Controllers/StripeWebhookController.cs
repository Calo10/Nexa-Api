using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Stripe;
using Stripe;

namespace NexaApi.Billing.Controllers;

/// <summary>
/// Stripe webhook (configure in the Stripe dashboard: POST {api}/v1/integrations/stripe/webhook).
/// The signature is verified against the raw body. 2xx = stored and processed (or duplicate); 5xx = Stripe retries.
/// </summary>
[ApiController]
[Route("v1/integrations/stripe/webhook")]
[AllowAnonymous]
[EnableRateLimiting(BillingModule.WebhookRateLimit)]
public class StripeWebhookController : ControllerBase
{
    private const int MaxPayloadBytes = 512 * 1024;
    private readonly StripeWebhookProcessor _processor;
    private readonly ILogger<StripeWebhookController> _logger;

    public StripeWebhookController(StripeWebhookProcessor processor, ILogger<StripeWebhookController> logger)
    {
        _processor = processor;
        _logger = logger;
    }

    [HttpPost]
    [RequestSizeLimit(MaxPayloadBytes)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        var signature = Request.Headers["Stripe-Signature"].ToString();
        if (string.IsNullOrWhiteSpace(signature)) return BadRequest(new { error = new { code = "missing_signature" } });

        string payload;
        using (var reader = new StreamReader(Request.Body))
            payload = await reader.ReadToEndAsync(ct);

        try
        {
            var outcome = await _processor.ReceiveAsync(payload, signature, ct);
            return Ok(new { received = true, outcome.Status });
        }
        catch (StripeException ex) when (ex.Message.Contains("signature", StringComparison.OrdinalIgnoreCase) || ex.StripeError is null)
        {
            _logger.LogWarning("Rejected Stripe webhook: {Message}", ex.Message);
            return BadRequest(new { error = new { code = "invalid_signature" } });
        }
        catch (BillingException ex) when (ex.StatusCode == 503)
        {
            return StatusCode(503, new { error = new { code = ex.Code } });
        }
        catch (Exception ex)
        {
            // The event is stored as failed; Stripe retries and the maintenance worker retries too.
            _logger.LogError(ex, "Stripe webhook processing failed");
            return StatusCode(500, new { error = new { code = "processing_failed" }, correlationId = HttpContext.CorrelationId() });
        }
    }
}
