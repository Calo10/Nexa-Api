using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Services;
using Stripe;
using Stripe.Checkout;

namespace NexaApi.Billing.Stripe;

public sealed record WebhookOutcome(string Status, string? Note, Guid? OrgId);

/// <summary>
/// Verifies, persists and processes Stripe events. Processing is idempotent: every handler re-reads current state
/// (subscriptions are re-fetched from Stripe), credit grants are keyed by checkout session, refunds/disputes by their ids.
/// Failed events stay in stripe_webhook_events for automatic retry (maintenance worker) and manual replay.
/// </summary>
public class StripeWebhookProcessor
{
    private readonly IStripeGateway _stripe;
    private readonly WebhookEventStore _store;
    private readonly StripeSubscriptionSync _sync;
    private readonly OrgBillingRepository _orgs;
    private readonly BillingCatalogRepository _catalog;
    private readonly CreditService _credits;
    private readonly BillingOptions _options;
    private readonly ILogger<StripeWebhookProcessor> _logger;

    private readonly NexaApi.Billing.Agreements.AgreementService _agreements;

    public StripeWebhookProcessor(IStripeGateway stripe, WebhookEventStore store, StripeSubscriptionSync sync, OrgBillingRepository orgs,
        BillingCatalogRepository catalog, CreditService credits, IOptions<BillingOptions> options, ILogger<StripeWebhookProcessor> logger,
        NexaApi.Billing.Agreements.AgreementService agreements)
    {
        _agreements = agreements;
        _stripe = stripe;
        _store = store;
        _sync = sync;
        _orgs = orgs;
        _catalog = catalog;
        _credits = credits;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>Entry point for the webhook endpoint. Throws <see cref="StripeException"/> / <see cref="BillingException"/> for invalid signatures.</summary>
    public async Task<WebhookOutcome> ReceiveAsync(string payload, string signature, CancellationToken ct)
    {
        var stripeEvent = _stripe.ConstructEvent(payload, signature);
        var (row, duplicate) = await _store.SaveAsync(stripeEvent.Id, stripeEvent.Type, stripeEvent.Livemode, stripeEvent.ApiVersion,
            new DateTimeOffset(DateTime.SpecifyKind(stripeEvent.Created, DateTimeKind.Utc)), payload, ct);
        if (duplicate && row.Status is "processed" or "ignored")
        {
            BillingMetrics.Webhook(stripeEvent.Type, "duplicate");
            return new WebhookOutcome("duplicate", null, row.OrgId);
        }
        return await ProcessStoredAsync(row, stripeEvent, force: false, ct);
    }

    /// <summary>Re-processes a stored event (admin replay / automatic retry) from its persisted payload.</summary>
    public async Task<WebhookOutcome> ReplayAsync(string stripeEventId, bool force, CancellationToken ct)
    {
        var row = await _store.GetByEventIdAsync(stripeEventId, ct) ?? throw BillingException.NotFound("Stripe event not found.");
        var stripeEvent = EventUtility.ParseEvent(row.Payload, throwOnApiVersionMismatch: false);
        return await ProcessStoredAsync(row, stripeEvent, force, ct);
    }

    private async Task<WebhookOutcome> ProcessStoredAsync(StripeEventRow row, Event stripeEvent, bool force, CancellationToken ct)
    {
        if (!await _store.TryClaimAsync(row.Id, force, ct)) return new WebhookOutcome("in_progress_or_done", null, row.OrgId);
        using var activity = BillingMetrics.Start("billing.stripe.webhook");
        activity?.SetTag("stripe.event_type", stripeEvent.Type);
        activity?.SetTag("stripe.event_id", stripeEvent.Id);
        try
        {
            if (stripeEvent.Livemode && !_options.Stripe.AllowLiveMode)
            {
                await _store.CompleteAsync(row.Id, "ignored", null, "live event while live mode is disabled", ct);
                BillingMetrics.Webhook(stripeEvent.Type, "ignored_live");
                return new WebhookOutcome("ignored", "live mode disabled", null);
            }
            // USD-only: an event denominated in another currency is stored for investigation but never processed (no entitlement, credit, invoice or
            // subscription change, no reinterpretation of minor units). Returning 2xx avoids an endless Stripe retry of a permanent incompatibility.
            var foreign = ForeignCurrency(stripeEvent);
            if (foreign is not null)
            {
                _logger.LogError("Stripe event {EventId} ({Type}) is denominated in {Currency}, not USD: stored as ignored for review", stripeEvent.Id, stripeEvent.Type, foreign);
                await _store.CompleteAsync(row.Id, "ignored", null, $"unsupported_currency:{foreign}", ct);
                BillingMetrics.Webhook(stripeEvent.Type, "unsupported_currency");
                return new WebhookOutcome("ignored", $"unsupported_currency:{foreign}", null);
            }
            var outcome = await DispatchAsync(stripeEvent, ct);
            await _store.CompleteAsync(row.Id, outcome.Status, outcome.OrgId, outcome.Note, ct);
            BillingMetrics.Webhook(stripeEvent.Type, outcome.Status);
            activity?.SetTag("nexa.outcome", outcome.Status);
            return outcome;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stripe event {EventId} ({Type}) failed", stripeEvent.Id, stripeEvent.Type);
            await _store.FailAsync(row.Id, $"{ex.GetType().Name}: {ex.Message}", CancellationToken.None);
            BillingMetrics.Webhook(stripeEvent.Type, "failed");
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.GetType().Name);
            throw;
        }
    }

    /// <summary>Applies the current Stripe refund/dispute state of a payment to its credit grants. Open disputes freeze, lost disputes revoke,
    /// won disputes restore, refunds revoke the unused refunded share. Consumed credits are never erased (recorded as unrecoverable).</summary>
    internal async Task<int> ReconcilePaymentAsync(string paymentIntentId, CancellationToken ct)
    {
        var state = await _stripe.GetPaymentLifecycleAsync(paymentIntentId, ct);
        if (state is null) return 0;
        var changed = 0;
        if (state.AmountRefundedMinor > 0)
            changed += await _credits.RevokeForRefundAsync(paymentIntentId, state.AmountRefundedMinor, state.AmountMinor, $"{state.ChargeId}:{state.AmountRefundedMinor}", ct);
        foreach (var d in state.Disputes)
            changed += await _credits.HandleDisputeAsync(paymentIntentId, d.Status, d.Id, ct);
        if (changed > 0) _logger.LogWarning("Payment {PaymentIntent}: reconciled {Changed} credit grant change(s) from refunds/disputes that arrived before the grant", paymentIntentId, changed);
        return changed;
    }

    /// <summary>The currency of the money-bearing object of the event when it is not USD; null for USD or for events without a currency.</summary>
    internal static string? ForeignCurrency(Event e)
    {
        var currency = e.Data?.Object switch
        {
            global::Stripe.Checkout.Session s => s.Currency,
            Invoice i => i.Currency,
            Charge c => c.Currency,
            Dispute d => d.Currency,
            Subscription sub => sub.Currency,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(currency) || NexaApi.Billing.Domain.BillingCurrency.IsUsd(currency) ? null : currency.ToUpperInvariant();
    }

    private async Task<WebhookOutcome> DispatchAsync(Event e, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(e.ApiVersion) && e.ApiVersion != StripeConfiguration.ApiVersion)
            _logger.LogWarning("Stripe event {EventId} uses API version {EventVersion}; the SDK expects {SdkVersion}. Configure the webhook endpoint with the SDK version. " +
                               "Subscriptions, invoices, checkout sessions, charges and disputes are re-fetched, so they are processed with the SDK version anyway.", e.Id, e.ApiVersion, StripeConfiguration.ApiVersion);
        var created = new DateTimeOffset(DateTime.SpecifyKind(e.Created, DateTimeKind.Utc));
        switch (e.Type)
        {
            case "checkout.session.completed":
            case "checkout.session.async_payment_succeeded":
                return await HandleCheckoutCompletedAsync(await RefetchAsync((Session)e.Data.Object, o => _stripe.GetCheckoutSessionAsync(o.Id, ct)), e, created, ct);
            case "checkout.session.expired":
            case "checkout.session.async_payment_failed":
            {
                var s = await RefetchAsync((Session)e.Data.Object, o => _stripe.GetCheckoutSessionAsync(o.Id, ct));
                var checkout = await FindCheckoutAsync(s, ct);
                if (checkout is not null) await _orgs.SetCheckoutStatusAsync(checkout.Id, e.Type.EndsWith("expired") ? "expired" : "failed", ct);
                return new WebhookOutcome("processed", null, checkout?.OrgId);
            }
            case "customer.subscription.created":
            case "customer.subscription.updated":
            case "customer.subscription.deleted":
            case "customer.subscription.paused":
            case "customer.subscription.resumed":
            case "customer.subscription.pending_update_applied":
            case "customer.subscription.pending_update_expired":
            case "customer.subscription.trial_will_end":
                return await SyncSubscriptionAsync(((Subscription)e.Data.Object).Id, created, e.Id, ct);
            case "subscription_schedule.released":
            case "subscription_schedule.completed":
            case "subscription_schedule.canceled":
            case "subscription_schedule.updated":
            {
                var schedule = (SubscriptionSchedule)e.Data.Object;
                var subId = schedule.SubscriptionId ?? schedule.ReleasedSubscription;
                return subId is null ? new WebhookOutcome("ignored", "schedule without subscription", null) : await SyncSubscriptionAsync(subId, created, e.Id, ct);
            }
            case "invoice.created":
            case "invoice.finalized":
            case "invoice.paid":
            case "invoice.payment_succeeded":
            case "invoice.payment_failed":
            case "invoice.voided":
            case "invoice.marked_uncollectible":
            case "invoice.updated":
                return await HandleInvoiceAsync((Invoice)e.Data.Object, created, e.Id, e.Type, ct);
            case "charge.refunded":
            {
                var charge = await RefetchAsync((Charge)e.Data.Object, o => _stripe.GetChargeAsync(o.Id, ct));
                var refundCustomer = charge.CustomerId is null ? null : await _orgs.GetCustomerByStripeIdAsync(charge.CustomerId, ct);
                if (refundCustomer is not null)
                    await _orgs.AddStripeBillingEventOnceAsync(refundCustomer.OrgId, charge.Metadata?.GetValueOrDefault("nexa_product"), "charge.refunded", new
                    {
                        chargeId = charge.Id, amountRefundedMinor = charge.AmountRefunded, amountMinor = charge.Amount, currency = charge.Currency?.ToUpperInvariant(),
                        invoiceId = (string?)null,
                    }, e.Id, ct);
                if (charge.PaymentIntentId is null) return new WebhookOutcome("ignored", "charge without payment intent", null);
                var n = await _credits.RevokeForRefundAsync(charge.PaymentIntentId, charge.AmountRefunded, charge.Amount, $"{charge.Id}:{charge.AmountRefunded}", ct);
                return new WebhookOutcome(n > 0 ? "processed" : "ignored", n > 0 ? null : "no credit grants for this payment", null);
            }
            case "charge.dispute.created":
            case "charge.dispute.updated":
            case "charge.dispute.closed":
            {
                var dispute = await RefetchAsync((Dispute)e.Data.Object, o => _stripe.GetDisputeAsync(o.Id, ct));
                if (dispute.PaymentIntentId is null) return new WebhookOutcome("ignored", "dispute without payment intent", null);
                var n = await _credits.HandleDisputeAsync(dispute.PaymentIntentId, dispute.Status, dispute.Id, ct);
                return new WebhookOutcome(n > 0 ? "processed" : "ignored", n > 0 ? null : "no credit grants affected", null);
            }
            case "customer.updated":
            {
                var customer = (Customer)e.Data.Object;
                await _orgs.UpdateCustomerSnapshotAsync(customer.Id, customer.Email, customer.Name, ct);
                return new WebhookOutcome("processed", null, (await _orgs.GetCustomerByStripeIdAsync(customer.Id, ct))?.OrgId);
            }
            default:
                return new WebhookOutcome("ignored", "event type not handled", null);
        }
    }

    private async Task<WebhookOutcome> SyncSubscriptionAsync(string subscriptionId, DateTimeOffset created, string eventId, CancellationToken ct)
    {
        // Always apply the CURRENT state from Stripe (handles out-of-order and duplicated deliveries).
        var sub = await _stripe.GetSubscriptionAsync(subscriptionId, ct);
        var result = await _sync.ApplyAsync(sub, created, eventId, ct);
        // Negotiated agreements: activation (discount windows, audit) and the subscription schedule for dated terms. Idempotent.
        if (sub.Metadata?.ContainsKey("nexa_agreement_id") == true) await _agreements.OnStripeSubscriptionAsync(sub, "stripe", ct);
        return new WebhookOutcome(result.Applied ? "processed" : "ignored", result.Outcome, result.OrgId);
    }

    private async Task<WebhookOutcome> HandleCheckoutCompletedAsync(Session s, Event e, DateTimeOffset created, CancellationToken ct)
    {
        var checkout = await FindCheckoutAsync(s, ct);
        if (s.Mode == "subscription")
        {
            if (checkout is not null)
            {
                await _orgs.SetCheckoutStatusAsync(checkout.Id, "completed", ct);
                BillingMetrics.CheckoutCompleted(checkout.ProductKey, "subscription");
                _logger.LogInformation("Checkout {CheckoutId} completed: subscription {SubscriptionId} for org {OrgId}", checkout.Id, s.SubscriptionId, checkout.OrgId);
            }
            if (s.SubscriptionId is null) return new WebhookOutcome("ignored", "no subscription on session", checkout?.OrgId);
            return await SyncSubscriptionAsync(s.SubscriptionId, created, e.Id, ct);
        }

        if (s.Mode != "payment") return new WebhookOutcome("ignored", $"mode {s.Mode}", checkout?.OrgId);
        if (s.PaymentStatus != "paid")
            return new WebhookOutcome("processed", "payment not settled yet (waiting for async_payment_succeeded)", checkout?.OrgId);

        // One-time add-on purchase: grant credits once per checkout session.
        if (checkout is null || checkout.AddonPriceId is null) return new WebhookOutcome("ignored", "checkout not created by Nexa", null);
        var price = await _catalog.GetAddonPriceAsync(checkout.AddonPriceId.Value, ct);
        var addon = price is null ? null : await _catalog.GetAddonAsync(price.AddonId, ct);
        if (addon is null) return new WebhookOutcome("ignored", "unknown add-on", checkout.OrgId);
        await _credits.GrantPurchaseAsync(checkout.OrgId, addon, checkout.Quantity, s.Id, s.PaymentIntentId, $"checkout:{s.Id}", ct);
        // Refund/dispute events can arrive before this grant exists (Stripe does not guarantee order) and were then a no-op: apply the
        // authoritative Stripe state now. Idempotent per refund/dispute id, so it is safe on duplicate or concurrent deliveries.
        if (s.PaymentIntentId is not null) await ReconcilePaymentAsync(s.PaymentIntentId, ct);
        await _orgs.SetCheckoutStatusAsync(checkout.Id, "completed", ct);
        BillingMetrics.CheckoutCompleted(addon.ProductKey, "addon");
        _logger.LogInformation("Checkout {CheckoutId} completed: add-on {Addon} x{Quantity} for org {OrgId}", checkout.Id, addon.Code, checkout.Quantity, checkout.OrgId);
        return new WebhookOutcome("processed", null, checkout.OrgId);
    }

    private async Task<CheckoutSessionRow?> FindCheckoutAsync(Session s, CancellationToken ct)
    {
        var byStripe = await _orgs.GetCheckoutSessionByStripeIdAsync(s.Id, ct);
        if (byStripe is not null) return byStripe;
        // Webhook may arrive before the session id was stored: fall back to our own id in client_reference_id.
        return Guid.TryParse(s.ClientReferenceId, out var id) ? await _orgs.GetCheckoutSessionAsync(id, ct) : null;
    }

    /// <summary>
    /// Event payloads are rendered with the webhook endpoint's API version, which may differ from the SDK's (the test account default is
    /// 2018-02-06). Objects whose shape matters are re-fetched with the SDK version; if the object is gone the payload is used.
    /// </summary>
    private async Task<T> RefetchAsync<T>(T fromEvent, Func<T, Task<T>> fetch) where T : class
    {
        try
        {
            return await fetch(fromEvent);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
        {
            _logger.LogWarning("{Type} from the event no longer exists in Stripe; using the event payload", typeof(T).Name);
            return fromEvent;
        }
    }

    private async Task<WebhookOutcome> HandleInvoiceAsync(Invoice invoice, DateTimeOffset created, string eventId, string eventType, CancellationToken ct)
    {
        // Re-fetch with the SDK's API version: the payload shape depends on the webhook endpoint's version (e.g. invoice → subscription link).
        try
        {
            invoice = await _stripe.GetInvoiceAsync(invoice.Id, ct);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
        {
            _logger.LogWarning("Invoice {InvoiceId} not found in Stripe; using the event payload", invoice.Id);
        }
        var customer = invoice.CustomerId is null ? null : await _orgs.GetCustomerByStripeIdAsync(invoice.CustomerId, ct);
        if (customer is null) return new WebhookOutcome("ignored", "customer not linked to an organization", null);

        var subscriptionId = invoice.Parent?.SubscriptionDetails?.SubscriptionId;
        string? product = null;
        if (subscriptionId is not null) product = (await _orgs.GetSubscriptionByStripeIdAsync(subscriptionId, ct))?.ProductKey;
        if (product is null && invoice.Metadata is not null && invoice.Metadata.TryGetValue("nexa_product", out var p)) product = p;

        await _orgs.UpsertInvoiceAsync(new InvoiceRow
        {
            OrgId = customer.OrgId,
            ProductKey = product,
            StripeInvoiceId = invoice.Id,
            StripeSubscriptionId = subscriptionId,
            Number = invoice.Number,
            Status = invoice.Status ?? "draft",
            Currency = invoice.Currency?.ToUpperInvariant() ?? "USD",
            AmountDueMinor = invoice.AmountDue,
            AmountPaidMinor = invoice.AmountPaid,
            HostedInvoiceUrl = invoice.HostedInvoiceUrl,
            InvoicePdfUrl = invoice.InvoicePdf,
            PeriodStart = new DateTimeOffset(DateTime.SpecifyKind(invoice.PeriodStart, DateTimeKind.Utc)),
            PeriodEnd = new DateTimeOffset(DateTime.SpecifyKind(invoice.PeriodEnd, DateTimeKind.Utc)),
            StripeCreatedAt = new DateTimeOffset(DateTime.SpecifyKind(invoice.Created, DateTimeKind.Utc)),
        }, ct);

        if (eventType is "invoice.paid" or "invoice.payment_failed")
            await _orgs.AddStripeBillingEventOnceAsync(customer.OrgId, product, eventType, new
            {
                invoiceId = invoice.Id, number = invoice.Number, amountDueMinor = invoice.AmountDue, amountPaidMinor = invoice.AmountPaid,
                currency = invoice.Currency?.ToUpperInvariant(), attemptCount = invoice.AttemptCount, billingReason = invoice.BillingReason,
            }, eventId, ct);

        if (eventType == "invoice.payment_failed")
        {
            BillingMetrics.PaymentFailed(product ?? "unknown");
            _logger.LogWarning("Payment failed for invoice {InvoiceId} (org {OrgId}, product {Product}, attempt {Attempt})", invoice.Id, customer.OrgId, product,
                invoice.AttemptCount);
        }

        // Payment success / failure moves the subscription status (active / past_due / unpaid): re-sync it.
        if (subscriptionId is not null)
            await SyncSubscriptionAsync(subscriptionId, created, eventId, ct);
        return new WebhookOutcome("processed", null, customer.OrgId);
    }
}
