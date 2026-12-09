using System.Diagnostics;
using System.Diagnostics.Metrics;
using NexaApi.Billing.Services;

namespace NexaApi.Tests.Billing;

/// <summary>
/// Observability contract (Phase 9.1.B). What an exporter would pick up by name: the "Nexa.Billing" meter and activity source, the instrument
/// names, units and the tags, and the absence of secrets or customer data. Nexa-Api has no exporter wired (documented in BillingMetrics); this
/// test proves the instruments emit so that adding one later (AddMeter("Nexa.Billing")) exports them, it does not test an exporter.
/// </summary>
public class BillingMetricsExportTests
{
    private sealed record Sample(string Instrument, double Value, Dictionary<string, object?> Tags);

    private static List<Sample> Capture(Action act)
    {
        var samples = new List<Sample>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (inst, l) => { if (inst.Meter.Name == BillingMetrics.MeterName) l.EnableMeasurementEvents(inst); };
        listener.SetMeasurementEventCallback<long>((i, v, tags, _) => samples.Add(new(i.Name, v, tags.ToArray().ToDictionary(t => t.Key, t => t.Value))));
        listener.SetMeasurementEventCallback<double>((i, v, tags, _) => samples.Add(new(i.Name, v, tags.ToArray().ToDictionary(t => t.Key, t => t.Value))));
        listener.Start();
        act();
        return samples;
    }

    [Fact]
    public void Every_business_event_emits_a_named_instrument_with_its_tags()
    {
        var s = Capture(() =>
        {
            BillingMetrics.Reservation("leadsphere", "leadsphere.search.market.monthly", "reserved");
            BillingMetrics.AiUsage("leadsphere", "gpt-test", 2260, 0.0123m);
            BillingMetrics.CreditsGranted("leadsphere", 5_000_000);
            BillingMetrics.Webhook("invoice.paid", "processed");
            BillingMetrics.Webhook("invoice.paid", "duplicate");
            BillingMetrics.Denied("nexthire", "nexthire.jobs.active.max", "limit_reached");
            BillingMetrics.SubscriptionActivated("leadsphere", "leadsphere_professional", "stripe");
            BillingMetrics.CheckoutCompleted("leadsphere", "subscription");
            BillingMetrics.PaymentFailed("nexthire");
            BillingMetrics.ReconciliationDiscrepancy("leadsphere", "leadsphere.ai.tokens.monthly");
        });
        var names = s.Select(x => x.Instrument).ToHashSet();
        foreach (var expected in new[] { "billing.usage.reservations", "billing.ai.billable_tokens", "billing.ai.estimated_cost", "billing.credits.granted", "billing.credits.purchases",
                     "billing.stripe.webhooks", "billing.entitlements.denied", "billing.subscriptions.activated", "billing.checkout.completed", "billing.payments.failed",
                     "billing.usage.reconciliation_discrepancies" })
            Assert.Contains(expected, names);
        Assert.Equal(2, s.Count(x => x.Instrument == "billing.stripe.webhooks"));
        var wh = s.First(x => x.Instrument == "billing.stripe.webhooks");
        Assert.Equal("invoice.paid", wh.Tags["type"]); Assert.Equal("processed", wh.Tags["outcome"]);
        Assert.Equal(2260, s.Single(x => x.Instrument == "billing.ai.billable_tokens").Value);
        Assert.Equal(0.0123, s.Single(x => x.Instrument == "billing.ai.estimated_cost").Value, 6);
    }

    [Fact]
    public void Metric_tags_carry_no_customer_identity_or_secret()
    {
        var s = Capture(() =>
        {
            BillingMetrics.Reservation("leadsphere", "f", "reserved"); BillingMetrics.Webhook("t", "o"); BillingMetrics.AiUsage("leadsphere", "m", 1, 0.1m);
            BillingMetrics.Denied("p", "f", "r");
        });
        var allowed = new HashSet<string> { "product", "feature", "outcome", "model", "type", "reason", "plan", "mode", "kind" };
        Assert.All(s.SelectMany(x => x.Tags.Keys), k => Assert.Contains(k, allowed));   // no org id, user id, e-mail, customer id, key or token tag
    }

    [Fact]
    public void Activity_source_shares_the_meter_name_so_one_registration_exports_traces_and_metrics()
    {
        Assert.Equal(BillingMetrics.MeterName, BillingMetrics.Source.Name);
        Assert.Equal("Nexa.Billing", BillingMetrics.MeterName);
        var started = new List<Activity>();
        using var l = new ActivityListener
        {
            ShouldListenTo = src => src.Name == BillingMetrics.MeterName, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = a => started.Add(a),
        };
        ActivitySource.AddActivityListener(l);
        using (var a = BillingMetrics.Start("billing.test", "leadsphere", "leadsphere.x")) { Assert.NotNull(a); }
        Assert.Single(started);
        Assert.Equal("leadsphere", started[0].GetTagItem("nexa.product"));
    }
}
