using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace NexaApi.Billing.Stripe;

public sealed record StripeSessionResult(string Id, string Url);

public sealed record StripeLine(string PriceId, long Quantity);

/// <summary>One subscription-schedule phase. The first phase starts at the schedule's current phase start; EndsAt null = open last phase.</summary>
public sealed record StripePhaseSpec(DateTimeOffset? EndsAt, IReadOnlyList<StripeLine> Items, IReadOnlyList<string> CouponIds);

public sealed record PaymentDispute(string Id, string Status);
public sealed record PaymentLifecycle(string ChargeId, long AmountMinor, long AmountRefundedMinor, string? Currency, IReadOnlyList<PaymentDispute> Disputes);
public sealed record StripeChangePreview(long AmountDueMinor, string Currency, DateTimeOffset? NextPaymentAttempt, IReadOnlyList<(string Description, long AmountMinor)> Lines);

/// <summary>Thin, mockable wrapper over the Stripe API (one place to audit every outbound call).</summary>
public interface IStripeGateway
{
    bool IsConfigured { get; }
    bool IsLiveKey { get; }
    Task<(string Id, bool Livemode)> CreateCustomerAsync(Guid orgId, string name, string? email, CancellationToken ct);
    Task<StripeSessionResult> CreateSubscriptionCheckoutAsync(string customerId, string priceId, int trialDays, IDictionary<string, string> metadata,
        string successUrl, string cancelUrl, string idempotencyKey, CancellationToken ct);
    Task<StripeSessionResult> CreatePaymentCheckoutAsync(string customerId, string priceId, int quantity, IDictionary<string, string> metadata,
        string successUrl, string cancelUrl, string idempotencyKey, CancellationToken ct);
    Task<string> CreatePortalSessionAsync(string customerId, string returnUrl, string? configurationId, CancellationToken ct);
    Task<Subscription> GetSubscriptionAsync(string subscriptionId, CancellationToken ct);
    Task<Invoice> GetInvoiceAsync(string invoiceId, CancellationToken ct);
    Task<Session> GetCheckoutSessionAsync(string sessionId, CancellationToken ct);
    /// <summary>Expires an open Checkout session so it can no longer be paid (no error when it is already complete or expired).</summary>
    Task ExpireCheckoutSessionAsync(string sessionId, CancellationToken ct);
    Task<Charge> GetChargeAsync(string chargeId, CancellationToken ct);
    Task<Dispute> GetDisputeAsync(string disputeId, CancellationToken ct);
    /// <summary>Authoritative payment state of a PaymentIntent (refunds and disputes), independent of webhook arrival order; null when Stripe has no charge for it.</summary>
    Task<PaymentLifecycle?> GetPaymentLifecycleAsync(string paymentIntentId, CancellationToken ct);
    Task<Subscription> ChangeSubscriptionPriceAsync(string subscriptionId, string itemId, string newPriceId, string prorationBehavior, string idempotencyKey, CancellationToken ct);
    Task<StripeChangePreview> PreviewChangeAsync(string customerId, string subscriptionId, string itemId, string newPriceId, string prorationBehavior, CancellationToken ct);
    /// <summary>Invoice preview of adding, re-quantifying or removing (quantity 0) one recurring add-on item. Changes nothing.</summary>
    Task<StripeChangePreview> PreviewItemQuantityAsync(string customerId, string subscriptionId, string? itemId, string priceId, int quantity,
        string prorationBehavior, CancellationToken ct);
    Task<string> ScheduleChangeAtPeriodEndAsync(Subscription subscription, string planItemId, string newPriceId, string newInterval, CancellationToken ct);
    /// <summary>Adds, updates (quantity) or removes (quantity 0) one recurring add-on item of a subscription.</summary>
    Task<Subscription> SetSubscriptionItemQuantityAsync(string subscriptionId, string? itemId, string priceId, int quantity, string prorationBehavior,
        bool requirePayment, string idempotencyKey, CancellationToken ct);
    Task ReleaseScheduleAsync(string scheduleId, CancellationToken ct);
    Task<Subscription> SetCancelAtPeriodEndAsync(string subscriptionId, bool cancel, CancellationToken ct);
    Task<Subscription> CreateInvoicedSubscriptionAsync(string customerId, string priceId, int daysUntilDue, IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct);
    Task<Price?> FindPriceByLookupKeyAsync(string lookupKey, CancellationToken ct);
    Task<Product> GetProductAsync(string productId, CancellationToken ct);
    /// <summary>Renames a product and merges metadata in place (the Stripe product id never changes).</summary>
    Task<Product> UpdateProductAsync(string productId, string name, IDictionary<string, string> metadata, CancellationToken ct);
    /// <summary>Sets the nickname and merges metadata of a price in place (amount, currency and interval are immutable and untouched).</summary>
    Task<Price> UpdatePriceAsync(string priceId, string nickname, IDictionary<string, string> metadata, CancellationToken ct);
    Task<Price> GetPriceAsync(string priceId, CancellationToken ct);
    Task<Product> CreateProductAsync(string name, string? description, IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct);
    Task<Price> CreatePriceAsync(string productId, long unitAmountMinor, string currency, string? interval, string lookupKey, IDictionary<string, string> metadata,
        string idempotencyKey, CancellationToken ct, string? nickname = null);
    Event ConstructEvent(string payload, string signatureHeader);

    // ---- negotiated agreements
    /// <summary>Returns the coupon with this deterministic id, creating it when missing (retries never create a second coupon).</summary>
    Task<Coupon> EnsureCouponAsync(string couponId, string name, long? amountOffMinor, decimal? percentOff, string currency, string duration, int? durationInMonths,
        IDictionary<string, string> metadata, CancellationToken ct);
    Task<StripeSessionResult> CreateAgreementCheckoutAsync(string customerId, IReadOnlyList<StripeLine> items, IReadOnlyList<string> couponIds,
        IDictionary<string, string> metadata, string successUrl, string cancelUrl, string idempotencyKey, CancellationToken ct);
    Task<Subscription> CreateAgreementSubscriptionAsync(string customerId, IReadOnlyList<StripeLine> items, IReadOnlyList<string> couponIds, int daysUntilDue,
        IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct);
    /// <summary>Creates (from the subscription) or updates the subscription schedule so its phases are exactly <paramref name="phases"/>;
    /// end_behavior release keeps the last phase's terms afterwards.</summary>
    Task<string> UpsertAgreementScheduleAsync(Subscription subscription, IReadOnlyList<StripePhaseSpec> phases, string interval,
        IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct);
}

public class StripeGateway : IStripeGateway
{
    private readonly StripeBillingOptions _options;
    private readonly string? _secretKey;
    private readonly string? _webhookSecret;
    private readonly Lazy<IStripeClient> _client;

    public StripeGateway(IOptions<BillingOptions> options, IConfiguration configuration)
    {
        _options = options.Value.Stripe;
        _secretKey = string.IsNullOrWhiteSpace(_options.SecretKey) ? configuration["Stripe:SecretKey"] : _options.SecretKey;
        _webhookSecret = string.IsNullOrWhiteSpace(_options.WebhookSecret) ? configuration["Stripe:WebhookSecret"] : _options.WebhookSecret;
        _client = new Lazy<IStripeClient>(() =>
        {
            if (string.IsNullOrWhiteSpace(_secretKey)) throw new BillingException(503, "stripe_not_configured", "Stripe is not configured.");
            if (IsLiveKey && !_options.AllowLiveMode)
                throw new BillingException(503, "stripe_live_mode_blocked", "A live Stripe key is configured but Billing:Stripe:AllowLiveMode is false.");
            return new StripeClient(_secretKey);
        });
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_secretKey);
    public bool IsLiveKey => _secretKey?.StartsWith("sk_live_", StringComparison.Ordinal) == true || _secretKey?.StartsWith("rk_live_", StringComparison.Ordinal) == true;

    private IStripeClient Client => _client.Value;
    private static RequestOptions Idem(string key) => new() { IdempotencyKey = key };

    public async Task<(string Id, bool Livemode)> CreateCustomerAsync(Guid orgId, string name, string? email, CancellationToken ct)
    {
        var customer = await new CustomerService(Client).CreateAsync(new CustomerCreateOptions
        {
            Name = name,
            Email = email,
            Metadata = new Dictionary<string, string> { ["nexa_org_id"] = orgId.ToString() },
        }, Idem($"nexa-customer-{orgId}"), ct);
        return (customer.Id, customer.Livemode);
    }

    public async Task<StripeSessionResult> CreateSubscriptionCheckoutAsync(string customerId, string priceId, int trialDays, IDictionary<string, string> metadata,
        string successUrl, string cancelUrl, string idempotencyKey, CancellationToken ct)
    {
        var options = new SessionCreateOptions
        {
            Mode = "subscription",
            Customer = customerId,
            ClientReferenceId = metadata.TryGetValue("nexa_checkout_id", out var cid) ? cid : null,
            LineItems = new List<SessionLineItemOptions> { new() { Price = priceId, Quantity = 1 } },
            SuccessUrl = successUrl,
            CancelUrl = cancelUrl,
            Metadata = new Dictionary<string, string>(metadata),
            SubscriptionData = new SessionSubscriptionDataOptions
            {
                Metadata = new Dictionary<string, string>(metadata),
                TrialPeriodDays = trialDays > 0 ? trialDays : null,
            },
            AllowPromotionCodes = false,
            // USD only: no local-currency presentment (Adaptive Pricing) for any Nexa-generated session.
            AdaptivePricing = new SessionAdaptivePricingOptions { Enabled = false },
        };
        var session = await new SessionService(Client).CreateAsync(options, Idem(idempotencyKey), ct);
        return new StripeSessionResult(session.Id, session.Url);
    }

    public async Task<StripeSessionResult> CreatePaymentCheckoutAsync(string customerId, string priceId, int quantity, IDictionary<string, string> metadata,
        string successUrl, string cancelUrl, string idempotencyKey, CancellationToken ct)
    {
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            Customer = customerId,
            ClientReferenceId = metadata.TryGetValue("nexa_checkout_id", out var cid) ? cid : null,
            LineItems = new List<SessionLineItemOptions> { new() { Price = priceId, Quantity = quantity } },
            SuccessUrl = successUrl,
            CancelUrl = cancelUrl,
            Metadata = new Dictionary<string, string>(metadata),
            PaymentIntentData = new SessionPaymentIntentDataOptions { Metadata = new Dictionary<string, string>(metadata) },
            InvoiceCreation = new SessionInvoiceCreationOptions { Enabled = true },
            // USD only: no local-currency presentment (Adaptive Pricing) for any Nexa-generated session.
            AdaptivePricing = new SessionAdaptivePricingOptions { Enabled = false },
        };
        var session = await new SessionService(Client).CreateAsync(options, Idem(idempotencyKey), ct);
        return new StripeSessionResult(session.Id, session.Url);
    }

    public async Task<string> CreatePortalSessionAsync(string customerId, string returnUrl, string? configurationId, CancellationToken ct)
    {
        var session = await new global::Stripe.BillingPortal.SessionService(Client).CreateAsync(new global::Stripe.BillingPortal.SessionCreateOptions
        {
            Customer = customerId,
            ReturnUrl = returnUrl,
            Configuration = string.IsNullOrWhiteSpace(configurationId) ? null : configurationId,
        }, null, ct);
        return session.Url;
    }

    public Task<Subscription> GetSubscriptionAsync(string subscriptionId, CancellationToken ct) =>
        new SubscriptionService(Client).GetAsync(subscriptionId, new SubscriptionGetOptions { Expand = new List<string> { "items.data.price" } }, null, ct);

    public Task<Invoice> GetInvoiceAsync(string invoiceId, CancellationToken ct) => new InvoiceService(Client).GetAsync(invoiceId, null, null, ct);

    public async Task ExpireCheckoutSessionAsync(string sessionId, CancellationToken ct)
    {
        try { await new SessionService(Client).ExpireAsync(sessionId, null, null, ct); }
        catch (StripeException ex) when (ex.StripeError?.Code is "resource_missing" or "checkout_session_expired" || ex.HttpStatusCode == System.Net.HttpStatusCode.BadRequest) { }
    }

    public Task<Session> GetCheckoutSessionAsync(string sessionId, CancellationToken ct) => new SessionService(Client).GetAsync(sessionId, null, null, ct);

    public Task<Charge> GetChargeAsync(string chargeId, CancellationToken ct) => new ChargeService(Client).GetAsync(chargeId, null, null, ct);

    public Task<Dispute> GetDisputeAsync(string disputeId, CancellationToken ct) => new DisputeService(Client).GetAsync(disputeId, null, null, ct);

    public async Task<PaymentLifecycle?> GetPaymentLifecycleAsync(string paymentIntentId, CancellationToken ct)
    {
        var pi = await new PaymentIntentService(Client).GetAsync(paymentIntentId, new PaymentIntentGetOptions { Expand = new List<string> { "latest_charge" } }, null, ct);
        var charge = pi.LatestCharge;
        if (charge is null) return null;
        var disputes = await new DisputeService(Client).ListAsync(new DisputeListOptions { PaymentIntent = paymentIntentId, Limit = 20 }, null, ct);
        return new PaymentLifecycle(charge.Id, charge.Amount, charge.AmountRefunded, charge.Currency,
            disputes.Data.Select(d => new PaymentDispute(d.Id, d.Status)).ToList());
    }

    public Task<Subscription> ChangeSubscriptionPriceAsync(string subscriptionId, string itemId, string newPriceId, string prorationBehavior, string idempotencyKey,
        CancellationToken ct) =>
        new SubscriptionService(Client).UpdateAsync(subscriptionId, new SubscriptionUpdateOptions
        {
            Items = new List<SubscriptionItemOptions> { new() { Id = itemId, Price = newPriceId } },
            ProrationBehavior = prorationBehavior,
            // The upgrade only takes effect once the proration invoice is paid; otherwise Stripe keeps the old price.
            PaymentBehavior = "pending_if_incomplete",
        }, Idem(idempotencyKey), ct);

    public async Task<StripeChangePreview> PreviewChangeAsync(string customerId, string subscriptionId, string itemId, string newPriceId, string prorationBehavior,
        CancellationToken ct)
    {
        var invoice = await new InvoiceService(Client).CreatePreviewAsync(new InvoiceCreatePreviewOptions
        {
            Customer = customerId,
            Subscription = subscriptionId,
            SubscriptionDetails = new InvoiceSubscriptionDetailsOptions
            {
                Items = new List<InvoiceSubscriptionDetailsItemOptions> { new() { Id = itemId, Price = newPriceId } },
                ProrationBehavior = prorationBehavior == "none" ? "none" : "always_invoice",
            },
        }, null, ct);
        var lines = invoice.Lines?.Data?.Select(l => (l.Description ?? "", l.Amount)).ToList() ?? new();
        return new StripeChangePreview(invoice.AmountDue, invoice.Currency, invoice.NextPaymentAttempt, lines);
    }

    public async Task<StripeChangePreview> PreviewItemQuantityAsync(string customerId, string subscriptionId, string? itemId, string priceId, int quantity,
        string prorationBehavior, CancellationToken ct)
    {
        var item = itemId is null
            ? new InvoiceSubscriptionDetailsItemOptions { Price = priceId, Quantity = quantity }
            : quantity == 0
                ? new InvoiceSubscriptionDetailsItemOptions { Id = itemId, Deleted = true }
                : new InvoiceSubscriptionDetailsItemOptions { Id = itemId, Quantity = quantity };
        var invoice = await new InvoiceService(Client).CreatePreviewAsync(new InvoiceCreatePreviewOptions
        {
            Customer = customerId,
            Subscription = subscriptionId,
            SubscriptionDetails = new InvoiceSubscriptionDetailsOptions
            {
                Items = new List<InvoiceSubscriptionDetailsItemOptions> { item },
                ProrationBehavior = prorationBehavior == "none" ? "none" : prorationBehavior,
            },
        }, null, ct);
        var lines = invoice.Lines?.Data?.Select(l => (l.Description ?? "", l.Amount)).ToList() ?? new();
        return new StripeChangePreview(invoice.AmountDue, invoice.Currency, invoice.NextPaymentAttempt, lines);
    }

    public async Task<string> ScheduleChangeAtPeriodEndAsync(Subscription subscription, string planItemId, string newPriceId, string newInterval, CancellationToken ct)
    {
        var schedules = new SubscriptionScheduleService(Client);
        var scheduleId = subscription.ScheduleId;
        SubscriptionSchedule schedule = scheduleId is null
            ? await schedules.CreateAsync(new SubscriptionScheduleCreateOptions { FromSubscription = subscription.Id }, Idem($"nexa-schedule-{subscription.Id}-{newPriceId}"), ct)
            : await schedules.GetAsync(scheduleId, null, null, ct);
        var current = schedule.Phases.First();
        var items = subscription.Items?.Data ?? new List<SubscriptionItem>();
        // Phase 1 keeps every current item (plan + recurring add-ons). Phase 2 swaps the plan price and carries the add-ons over
        // when their billing interval matches the new plan interval (Stripe requires one interval per subscription).
        var phase1 = items.Select(i => new SubscriptionSchedulePhaseItemOptions { Price = i.Price.Id, Quantity = i.Quantity }).ToList();
        var phase2 = new List<SubscriptionSchedulePhaseItemOptions> { new() { Price = newPriceId, Quantity = 1 } };
        phase2.AddRange(items.Where(i => i.Id != planItemId && string.Equals(i.Price.Recurring?.Interval, newInterval, StringComparison.Ordinal))
            .Select(i => new SubscriptionSchedulePhaseItemOptions { Price = i.Price.Id, Quantity = i.Quantity }));
        await schedules.UpdateAsync(schedule.Id, new SubscriptionScheduleUpdateOptions
        {
            EndBehavior = "release",
            ProrationBehavior = "none",
            Phases = new List<SubscriptionSchedulePhaseOptions>
            {
                new() { StartDate = current.StartDate, EndDate = current.EndDate, Items = phase1 },
                new()
                {
                    Items = phase2,
                    // One billing cycle of the new price; with end_behavior=release the subscription then continues on it.
                    Duration = new SubscriptionSchedulePhaseDurationOptions { Interval = newInterval, IntervalCount = 1 },
                },
            },
            Metadata = new Dictionary<string, string> { ["nexa_pending_price"] = newPriceId },
        }, null, ct);
        return schedule.Id;
    }

    public Task<Subscription> SetSubscriptionItemQuantityAsync(string subscriptionId, string? itemId, string priceId, int quantity, string prorationBehavior,
        bool requirePayment, string idempotencyKey, CancellationToken ct)
    {
        var item = quantity == 0
            ? new SubscriptionItemOptions { Id = itemId, Deleted = true }
            : itemId is null ? new SubscriptionItemOptions { Price = priceId, Quantity = quantity } : new SubscriptionItemOptions { Id = itemId, Quantity = quantity };
        return new SubscriptionService(Client).UpdateAsync(subscriptionId, new SubscriptionUpdateOptions
        {
            Items = new List<SubscriptionItemOptions> { item },
            ProrationBehavior = prorationBehavior,
            // Increases take effect only once paid; decreases never need a payment.
            PaymentBehavior = requirePayment ? "pending_if_incomplete" : null,
            Expand = new List<string> { "items.data.price" },
        }, Idem(idempotencyKey), ct);
    }

    public async Task ReleaseScheduleAsync(string scheduleId, CancellationToken ct) =>
        await new SubscriptionScheduleService(Client).ReleaseAsync(scheduleId, new SubscriptionScheduleReleaseOptions { PreserveCancelDate = true }, null, ct);

    public Task<Subscription> SetCancelAtPeriodEndAsync(string subscriptionId, bool cancel, CancellationToken ct) =>
        new SubscriptionService(Client).UpdateAsync(subscriptionId, new SubscriptionUpdateOptions { CancelAtPeriodEnd = cancel }, null, ct);

    public Task<Subscription> CreateInvoicedSubscriptionAsync(string customerId, string priceId, int daysUntilDue, IDictionary<string, string> metadata,
        string idempotencyKey, CancellationToken ct) =>
        new SubscriptionService(Client).CreateAsync(new SubscriptionCreateOptions
        {
            Customer = customerId,
            Items = new List<SubscriptionItemOptions> { new() { Price = priceId, Quantity = 1 } },
            CollectionMethod = "send_invoice",
            DaysUntilDue = daysUntilDue,
            Metadata = new Dictionary<string, string>(metadata),
        }, Idem(idempotencyKey), ct);

    public async Task<Price?> FindPriceByLookupKeyAsync(string lookupKey, CancellationToken ct)
    {
        var list = await new PriceService(Client).ListAsync(new PriceListOptions { LookupKeys = new List<string> { lookupKey }, Limit = 1 }, null, ct);
        return list.Data.FirstOrDefault();
    }

    public Task<Product> GetProductAsync(string productId, CancellationToken ct) => new ProductService(Client).GetAsync(productId, null, null, ct);
    public Task<Price> GetPriceAsync(string priceId, CancellationToken ct) => new PriceService(Client).GetAsync(priceId, null, null, ct);
    public Task<Product> UpdateProductAsync(string productId, string name, IDictionary<string, string> metadata, CancellationToken ct) =>
        new ProductService(Client).UpdateAsync(productId, new ProductUpdateOptions { Name = name, Metadata = new Dictionary<string, string>(metadata) }, null, ct);
    public Task<Price> UpdatePriceAsync(string priceId, string nickname, IDictionary<string, string> metadata, CancellationToken ct) =>
        new PriceService(Client).UpdateAsync(priceId, new PriceUpdateOptions { Nickname = nickname, Metadata = new Dictionary<string, string>(metadata) }, null, ct);

    public Task<Product> CreateProductAsync(string name, string? description, IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct) =>
        new ProductService(Client).CreateAsync(new ProductCreateOptions
        {
            Name = name,
            Description = string.IsNullOrWhiteSpace(description) ? null : description,
            Metadata = new Dictionary<string, string>(metadata),
        }, Idem(idempotencyKey), ct);

    public Task<Price> CreatePriceAsync(string productId, long unitAmountMinor, string currency, string? interval, string lookupKey, IDictionary<string, string> metadata,
        string idempotencyKey, CancellationToken ct, string? nickname = null) =>
        new PriceService(Client).CreateAsync(new PriceCreateOptions
        {
            Nickname = nickname,
            Product = productId,
            UnitAmount = unitAmountMinor,
            Currency = NexaApi.Billing.Domain.BillingCurrency.Require(currency).ToLowerInvariant(),
            Recurring = interval is null ? null : new PriceRecurringOptions { Interval = interval },
            LookupKey = lookupKey,
            Metadata = new Dictionary<string, string>(metadata),
        }, Idem(idempotencyKey), ct);

    // ------------------------------------------------------------------ negotiated agreements
    public async Task<Coupon> EnsureCouponAsync(string couponId, string name, long? amountOffMinor, decimal? percentOff, string currency, string duration,
        int? durationInMonths, IDictionary<string, string> metadata, CancellationToken ct)
    {
        var coupons = new CouponService(Client);
        try
        {
            return await coupons.GetAsync(couponId, null, null, ct);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
        {
        }
        try
        {
            return await coupons.CreateAsync(new CouponCreateOptions
            {
                Id = couponId,
                Name = name.Length > 40 ? name[..40] : name,
                AmountOff = amountOffMinor,
                PercentOff = percentOff,
                Currency = amountOffMinor is null ? null : NexaApi.Billing.Domain.BillingCurrency.Require(currency).ToLowerInvariant(),
                Duration = duration,
                DurationInMonths = duration == "repeating" ? durationInMonths : null,
                Metadata = new Dictionary<string, string>(metadata),
            }, Idem($"nexa-coupon-{couponId}"), ct);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_already_exists")
        {
            return await coupons.GetAsync(couponId, null, null, ct);
        }
    }

    public async Task<StripeSessionResult> CreateAgreementCheckoutAsync(string customerId, IReadOnlyList<StripeLine> items, IReadOnlyList<string> couponIds,
        IDictionary<string, string> metadata, string successUrl, string cancelUrl, string idempotencyKey, CancellationToken ct)
    {
        var options = new SessionCreateOptions
        {
            Mode = "subscription",
            Customer = customerId,
            ClientReferenceId = metadata.TryGetValue("nexa_checkout_id", out var cid) ? cid : null,
            LineItems = items.Select(i => new SessionLineItemOptions { Price = i.PriceId, Quantity = i.Quantity }).ToList(),
            Discounts = couponIds.Count == 0 ? null : couponIds.Select(c => new SessionDiscountOptions { Coupon = c }).ToList(),
            SuccessUrl = successUrl,
            CancelUrl = cancelUrl,
            Metadata = new Dictionary<string, string>(metadata),
            SubscriptionData = new SessionSubscriptionDataOptions { Metadata = new Dictionary<string, string>(metadata) },
            // Promotion codes and negotiated discounts are mutually exclusive in Checkout; customers never enter codes here.
            AllowPromotionCodes = couponIds.Count == 0 ? false : null,
            // A negotiated agreement is billed in its contract currency: no local-currency conversion for this session (account setting untouched).
            AdaptivePricing = new SessionAdaptivePricingOptions { Enabled = false },
        };
        var session = await new SessionService(Client).CreateAsync(options, Idem(idempotencyKey), ct);
        return new StripeSessionResult(session.Id, session.Url);
    }

    public Task<Subscription> CreateAgreementSubscriptionAsync(string customerId, IReadOnlyList<StripeLine> items, IReadOnlyList<string> couponIds, int daysUntilDue,
        IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct) =>
        new SubscriptionService(Client).CreateAsync(new SubscriptionCreateOptions
        {
            Customer = customerId,
            Items = items.Select(i => new SubscriptionItemOptions { Price = i.PriceId, Quantity = i.Quantity }).ToList(),
            Discounts = couponIds.Count == 0 ? null : couponIds.Select(c => new SubscriptionDiscountOptions { Coupon = c }).ToList(),
            CollectionMethod = "send_invoice",
            DaysUntilDue = daysUntilDue,
            Metadata = new Dictionary<string, string>(metadata),
            Expand = new List<string> { "items.data.price" },
        }, Idem(idempotencyKey), ct);

    public async Task<string> UpsertAgreementScheduleAsync(Subscription subscription, IReadOnlyList<StripePhaseSpec> phases, string interval,
        IDictionary<string, string> metadata, string idempotencyKey, CancellationToken ct)
    {
        if (phases.Count == 0) throw new ArgumentException("At least one phase is required.", nameof(phases));
        var schedules = new SubscriptionScheduleService(Client);
        var schedule = subscription.ScheduleId is null
            ? await schedules.CreateAsync(new SubscriptionScheduleCreateOptions { FromSubscription = subscription.Id }, Idem(idempotencyKey), ct)
            : await schedules.GetAsync(subscription.ScheduleId, null, null, ct);
        // The first phase must keep the start of the schedule's current phase; later phases follow the agreement timeline.
        var currentStart = (schedule.CurrentPhase?.StartDate ?? schedule.Phases.First().StartDate);
        var options = new List<SubscriptionSchedulePhaseOptions>();
        for (var i = 0; i < phases.Count; i++)
        {
            var p = phases[i];
            var phase = new SubscriptionSchedulePhaseOptions
            {
                Items = p.Items.Select(x => new SubscriptionSchedulePhaseItemOptions { Price = x.PriceId, Quantity = x.Quantity }).ToList(),
                // An empty list clears the discounts of the phase (nothing is inherited from the previous phase).
                Discounts = p.CouponIds.Select(c => new SubscriptionSchedulePhaseDiscountOptions { Coupon = c }).ToList(),
                ProrationBehavior = "none",
            };
            if (i == 0) phase.StartDate = currentStart;
            if (p.EndsAt is { } end) phase.EndDate = end.UtcDateTime;
            else phase.Duration = new SubscriptionSchedulePhaseDurationOptions { Interval = interval, IntervalCount = 1 };
            options.Add(phase);
        }
        await schedules.UpdateAsync(schedule.Id, new SubscriptionScheduleUpdateOptions
        {
            EndBehavior = "release",
            ProrationBehavior = "none",
            Phases = options,
            Metadata = new Dictionary<string, string>(metadata),
        }, null, ct); // a full replacement of the phases: repeating it is harmless, so no idempotency key (a cached response could hide a later change)
        return schedule.Id;
    }

    public Event ConstructEvent(string payload, string signatureHeader)
    {
        if (string.IsNullOrWhiteSpace(_webhookSecret)) throw new BillingException(503, "stripe_webhook_not_configured", "Stripe webhook secret is not configured.");
        return EventUtility.ConstructEvent(payload, signatureHeader, _webhookSecret, throwOnApiVersionMismatch: false);
    }
}
