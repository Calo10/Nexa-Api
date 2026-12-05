using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace NexaApi.Billing.Services;

/// <summary>
/// OpenTelemetry-compatible telemetry: Meter "Nexa.Billing" (metrics) and ActivitySource "Nexa.Billing" (traces).
/// Nexa-Api has no Application Insights / OpenTelemetry pipeline yet (and no App Insights resource exists for it), so no exporter
/// is added here; an exporter configured later picks these up by name (see docs/billing/operations.md). Business events are also
/// written as structured logs, which App Service / any log pipeline already collects. No secrets or payment details are recorded.
/// </summary>
public static class BillingMetrics
{
    public const string MeterName = "Nexa.Billing";
    private static readonly Meter Meter = new(MeterName, "1.1");
    public static readonly ActivitySource Source = new(MeterName, "1.1");

    private static readonly Counter<long> Reservations = Meter.CreateCounter<long>("billing.usage.reservations", description: "Usage reservations by outcome");
    private static readonly Counter<long> AiTokens = Meter.CreateCounter<long>("billing.ai.billable_tokens", unit: "tokens");
    private static readonly Counter<double> AiCost = Meter.CreateCounter<double>("billing.ai.estimated_cost", unit: "USD");
    private static readonly Counter<long> Credits = Meter.CreateCounter<long>("billing.credits.granted", unit: "tokens");
    private static readonly Counter<long> Webhooks = Meter.CreateCounter<long>("billing.stripe.webhooks", description: "Stripe webhook events by type and outcome");
    private static readonly Counter<long> EntitlementDenials = Meter.CreateCounter<long>("billing.entitlements.denied");
    private static readonly Counter<long> Activations = Meter.CreateCounter<long>("billing.subscriptions.activated", description: "Subscriptions that became active/trialing");
    private static readonly Counter<long> Checkouts = Meter.CreateCounter<long>("billing.checkout.completed", description: "Completed Stripe Checkout sessions by kind");
    private static readonly Counter<long> PaymentFailures = Meter.CreateCounter<long>("billing.payments.failed", description: "invoice.payment_failed events");
    private static readonly Counter<long> CreditPurchases = Meter.CreateCounter<long>("billing.credits.purchases", description: "Credit pack purchases");
    private static readonly Counter<long> Discrepancies = Meter.CreateCounter<long>("billing.usage.reconciliation_discrepancies", description: "Counters that differ from the ledger");

    public static Activity? Start(string name, string? product = null, string? feature = null)
    {
        var a = Source.StartActivity(name);
        if (a is not null)
        {
            if (product is not null) a.SetTag("nexa.product", product);
            if (feature is not null) a.SetTag("nexa.feature", feature);
        }
        return a;
    }

    public static void SubscriptionActivated(string product, string plan, string mode) =>
        Activations.Add(1, new("product", product), new("plan", plan), new KeyValuePair<string, object?>("mode", mode));

    public static void CheckoutCompleted(string product, string kind) => Checkouts.Add(1, new("product", product), new KeyValuePair<string, object?>("kind", kind));

    public static void PaymentFailed(string product) => PaymentFailures.Add(1, new KeyValuePair<string, object?>("product", product));

    public static void ReconciliationDiscrepancy(string product, string feature) =>
        Discrepancies.Add(1, new("product", product), new KeyValuePair<string, object?>("feature", feature));

    public static void Reservation(string product, string feature, string outcome) =>
        Reservations.Add(1, new("product", product), new("feature", feature), new("outcome", outcome));

    public static void AiUsage(string product, string model, long billableTokens, decimal cost)
    {
        AiTokens.Add(billableTokens, new KeyValuePair<string, object?>("product", product), new("model", model));
        AiCost.Add((double)cost, new KeyValuePair<string, object?>("product", product), new("model", model));
    }

    public static void CreditsGranted(string product, long tokens)
    {
        Credits.Add(tokens, new KeyValuePair<string, object?>("product", product));
        CreditPurchases.Add(1, new KeyValuePair<string, object?>("product", product));
    }

    public static void Webhook(string type, string outcome) => Webhooks.Add(1, new("type", type), new KeyValuePair<string, object?>("outcome", outcome));

    public static void Denied(string product, string feature, string reason) =>
        EntitlementDenials.Add(1, new("product", product), new("feature", feature), new KeyValuePair<string, object?>("reason", reason));
}
