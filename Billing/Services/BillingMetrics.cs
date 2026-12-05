using System.Diagnostics.Metrics;

namespace NexaApi.Billing.Services;

/// <summary>
/// OpenTelemetry-compatible metrics (Meter "Nexa.Billing"). No exporter is configured in this repository yet;
/// any OpenTelemetry / Application Insights exporter added later picks these instruments up by meter name.
/// </summary>
public static class BillingMetrics
{
    public const string MeterName = "Nexa.Billing";
    private static readonly Meter Meter = new(MeterName, "1.0");

    private static readonly Counter<long> Reservations = Meter.CreateCounter<long>("billing.usage.reservations", description: "Usage reservations by outcome");
    private static readonly Counter<long> AiTokens = Meter.CreateCounter<long>("billing.ai.billable_tokens", unit: "tokens");
    private static readonly Counter<double> AiCost = Meter.CreateCounter<double>("billing.ai.estimated_cost", unit: "USD");
    private static readonly Counter<long> Credits = Meter.CreateCounter<long>("billing.credits.granted", unit: "tokens");
    private static readonly Counter<long> Webhooks = Meter.CreateCounter<long>("billing.stripe.webhooks", description: "Stripe webhook events by type and outcome");
    private static readonly Counter<long> EntitlementDenials = Meter.CreateCounter<long>("billing.entitlements.denied");

    public static void Reservation(string product, string feature, string outcome) =>
        Reservations.Add(1, new("product", product), new("feature", feature), new("outcome", outcome));

    public static void AiUsage(string product, string model, long billableTokens, decimal cost)
    {
        AiTokens.Add(billableTokens, new KeyValuePair<string, object?>("product", product), new("model", model));
        AiCost.Add((double)cost, new KeyValuePair<string, object?>("product", product), new("model", model));
    }

    public static void CreditsGranted(string product, long tokens) => Credits.Add(tokens, new KeyValuePair<string, object?>("product", product));

    public static void Webhook(string type, string outcome) => Webhooks.Add(1, new("type", type), new KeyValuePair<string, object?>("outcome", outcome));

    public static void Denied(string product, string feature, string reason) =>
        EntitlementDenials.Add(1, new("product", product), new("feature", feature), new KeyValuePair<string, object?>("reason", reason));
}
