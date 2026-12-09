using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Stripe;
using NexaApi.Data;
using Stripe;

namespace NexaApi.Tests.Billing;

/// <summary>
/// Deterministic webhook ordering and idempotency tests (Phase 9.1.B). Opt-in database test (DEV database only, NEXA_BILLING_IT_CONNECTION).
/// No call to Stripe: subscription states are built in memory and fed to the real <see cref="StripeSubscriptionSync"/> and
/// <see cref="WebhookEventStore"/> against the dev database, in the orders Stripe is allowed to deliver them. These are NOT Stripe end-to-end
/// tests; the genuine Stripe flows are covered by the Azure acceptance runs (checkout, test clocks, signed webhooks).
/// </summary>
public class WebhookOrderingIntegrationTests : IAsyncLifetime
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("NEXA_BILLING_IT_CONNECTION");
    private BillingTestData? _data;
    private Guid _org;
    private StripeSubscriptionSync? _sync;
    private OrgBillingRepository? _orgs;
    private WebhookEventStore? _store;
    private string _priceStarter = "", _priceProfessional = "";
    private readonly List<string> _events = new();
    private readonly string _run = Guid.NewGuid().ToString("N")[..10];

    private sealed class Factory : IDbConnectionFactory { public SqlConnection CreateConnection() => new(Connection); }

    public async Task InitializeAsync()
    {
        if (Connection is null) return;
        await BillingTestData.RequireDevDatabaseAsync(Connection);
        _data = new BillingTestData(Connection);
        _org = await _data.CreateOrganizationAsync();
        var f = new Factory();
        _orgs = new OrgBillingRepository(f);
        _store = new WebhookEventStore(f);
        _sync = new StripeSubscriptionSync(new BillingCatalogRepository(f), _orgs, TimeProvider.System, NullLogger<StripeSubscriptionSync>.Instance);
        await using var c = new SqlConnection(Connection);
        string Price(string plan) => c.ExecuteScalar<string>(@"SELECT TOP 1 pp.stripe_price_id FROM plan_prices pp JOIN plans p ON p.id = pp.plan_id
            WHERE p.[key] = @Plan AND pp.billing_interval = 'month' AND pp.currency = 'USD' AND pp.is_active = 1 AND pp.stripe_price_id IS NOT NULL", new { Plan = plan })
            ?? throw new InvalidOperationException($"no mapped monthly USD price for {plan} in the dev catalog");
        _priceStarter = Price("nexthire_starter");
        _priceProfessional = Price("nexthire_professional");
    }

    public async Task DisposeAsync()
    {
        if (_data is null) return;
        await using var c = new SqlConnection(Connection);
        await c.ExecuteAsync("DELETE FROM product_subscriptions WHERE org_id = @Org", new { Org = _org });
        foreach (var e in _events) await c.ExecuteAsync("DELETE FROM stripe_webhook_events WHERE stripe_event_id = @E", new { E = e });
        await _data.CleanupAsync();
    }

    private Subscription Sub(string id, string status, string price, DateTime? periodEnd = null, string? customer = null) => new()
    {
        Id = id, Status = status, CustomerId = customer ?? $"cus_it_{_run}", StartDate = DateTime.UtcNow.AddDays(-3),
        Metadata = new Dictionary<string, string> { ["nexa_org_id"] = _org.ToString() },
        Items = new StripeList<SubscriptionItem>
        {
            Data = new List<SubscriptionItem>
            {
                new() { Id = $"si_{id}", Price = new Price { Id = price }, CurrentPeriodStart = DateTime.UtcNow.AddDays(-3), CurrentPeriodEnd = periodEnd ?? DateTime.UtcNow.AddDays(27) },
            },
        },
    };

    private async Task<int> Rows()
    {
        await using var c = new SqlConnection(Connection);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM product_subscriptions WHERE org_id = @Org", new { Org = _org });
    }

    [SkippableIntegrationFact]
    public async Task Duplicate_event_is_stored_once_and_processed_once()
    {
        var id = $"evt_it_{_run}_dup"; _events.Add(id);
        var created = DateTimeOffset.UtcNow;
        var (first, dup1) = await _store!.SaveAsync(id, "customer.subscription.updated", false, null, created, "{}", CancellationToken.None);
        Assert.False(dup1);
        Assert.True(await _store.TryClaimAsync(first.Id, false, CancellationToken.None));
        Assert.False(await _store.TryClaimAsync(first.Id, false, CancellationToken.None));   // a concurrent second delivery cannot claim it again
        await _store.CompleteAsync(first.Id, "processed", _org, null, CancellationToken.None);
        var (second, dup2) = await _store.SaveAsync(id, "customer.subscription.updated", false, null, created, "{}", CancellationToken.None);
        Assert.True(dup2);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("processed", second.Status);   // the processor answers "duplicate" without re-applying
        await using var c = new SqlConnection(Connection);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM stripe_webhook_events WHERE stripe_event_id = @E", new { E = id }));
    }

    [SkippableIntegrationFact]
    public async Task Same_subscription_applied_twice_leaves_one_identical_row()
    {
        var sub = Sub($"sub_it_{_run}_a", "active", _priceStarter);
        var r1 = await _sync!.ApplyAsync(sub, DateTimeOffset.UtcNow.AddMinutes(-5), "evt_1", CancellationToken.None);
        var before = await _orgs!.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        var r2 = await _sync.ApplyAsync(sub, DateTimeOffset.UtcNow, "evt_2", CancellationToken.None);
        var after = await _orgs.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.True(r1.Applied); Assert.True(r2.Applied);
        Assert.Equal(1, await Rows());
        Assert.Equal(before!.Id, after!.Id);
        Assert.Equal(before.PlanId, after.PlanId);
        Assert.Equal("active", after.Status);
        Assert.Equal(before.UsageAnchorAt, after.UsageAnchorAt);   // a duplicate never re-anchors the usage cycle
    }

    [SkippableIntegrationFact]
    public async Task Events_delivered_out_of_order_converge_on_the_current_stripe_state()
    {
        // Stripe's CURRENT state is canceled. The processor always fetches the current state, so the late arrival of an older event
        // (created earlier, delivered last) applies the same final state and cannot resurrect the subscription.
        var id = $"sub_it_{_run}_ooo";
        var active = Sub(id, "active", _priceStarter);
        await _sync!.ApplyAsync(active, DateTimeOffset.UtcNow.AddMinutes(-10), "evt_created", CancellationToken.None);
        var current = Sub(id, "canceled", _priceStarter); current.EndedAt = DateTime.UtcNow.AddMinutes(-1); current.CanceledAt = current.EndedAt;
        await _sync.ApplyAsync(current, DateTimeOffset.UtcNow.AddMinutes(-1), "evt_deleted", CancellationToken.None);         // newest event first
        await _sync.ApplyAsync(current, DateTimeOffset.UtcNow.AddMinutes(-9), "evt_updated_old", CancellationToken.None);       // older event delivered last
        var row = await _orgs!.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.Equal("canceled", row!.Status);
        Assert.Equal(1, await Rows());
        Assert.Equal(AccessLevel.None, AccessPolicy.Evaluate(new AccessInput(row.Status, row.PastDueSince, false, row.SuspendedAt, null, null), DateTimeOffset.UtcNow, 7).Level);
    }

    [SkippableIntegrationFact]
    public async Task A_stale_ended_subscription_never_replaces_the_live_one_for_the_product()
    {
        var live = Sub($"sub_it_{_run}_live", "active", _priceProfessional);
        await _sync!.ApplyAsync(live, DateTimeOffset.UtcNow, "evt_live", CancellationToken.None);
        var old = Sub($"sub_it_{_run}_old", "canceled", _priceStarter); old.EndedAt = DateTime.UtcNow.AddDays(-1);
        var r = await _sync.ApplyAsync(old, DateTimeOffset.UtcNow.AddDays(-1), "evt_old_deleted", CancellationToken.None);       // an old subscription's deletion arrives late
        var row = await _orgs!.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.False(r.Applied); Assert.Equal("superseded", r.Outcome);
        Assert.Equal($"sub_it_{_run}_live", row!.StripeSubscriptionId);
        Assert.Equal("active", row.Status);
    }

    [SkippableIntegrationFact]
    public async Task Before_the_subscription_webhook_there_is_no_paid_state_and_an_unpaid_one_never_grants_it()
    {
        static AccessLevel Level(NexaApi.Billing.Data.SubscriptionRow? r) => AccessPolicy.Evaluate(
            new AccessInput(r?.Status, r?.PastDueSince, false, r?.SuspendedAt, null, null), DateTimeOffset.UtcNow, gracePeriodDays: 7).Level;
        var none = await _orgs!.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.Null(none);                                                                                                           // nothing before any webhook
        Assert.Equal(AccessLevel.None, Level(none));
        var incomplete = Sub($"sub_it_{_run}_inc", "incomplete", _priceStarter);
        var r = await _sync!.ApplyAsync(incomplete, DateTimeOffset.UtcNow.AddMinutes(-2), "evt_incomplete", CancellationToken.None);
        var row = await _orgs.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.True(r.Applied);
        Assert.Equal(AccessLevel.None, Level(row));                                                                                  // checkout opened but not paid: no access
        var paid = Sub($"sub_it_{_run}_inc", "active", _priceStarter);
        await _sync.ApplyAsync(paid, DateTimeOffset.UtcNow, "evt_paid", CancellationToken.None);
        var after = await _orgs.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.Equal(AccessLevel.Full, Level(after));                                                                                // paid: full access
        Assert.Equal(1, await Rows());
    }

    [SkippableIntegrationFact]
    public async Task A_redelivered_past_due_event_keeps_the_original_past_due_timestamp()
    {
        var id = $"sub_it_{_run}_pd";
        var t1 = DateTimeOffset.UtcNow.AddHours(-6);
        await _sync!.ApplyAsync(Sub(id, "past_due", _priceStarter), t1, "evt_pd_1", CancellationToken.None);
        var first = await _orgs!.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        await _sync.ApplyAsync(Sub(id, "past_due", _priceStarter), DateTimeOffset.UtcNow, "evt_pd_2", CancellationToken.None);   // Stripe retry / duplicate
        var second = await _orgs.GetSubscriptionAsync(_org, "nexthire", CancellationToken.None);
        Assert.NotNull(first!.PastDueSince);
        Assert.Equal(first.PastDueSince, second!.PastDueSince);   // the grace window is not extended by redelivery
    }

    [SkippableIntegrationFact]
    public async Task Unmapped_price_or_unknown_organization_changes_nothing()
    {
        var unmapped = Sub($"sub_it_{_run}_um", "active", "price_does_not_exist");
        var r1 = await _sync!.ApplyAsync(unmapped, DateTimeOffset.UtcNow, "evt_um", CancellationToken.None);
        Assert.False(r1.Applied); Assert.Equal("unmapped_price", r1.Outcome);
        var stranger = Sub($"sub_it_{_run}_st", "active", _priceStarter); stranger.Metadata = new Dictionary<string, string> { ["nexa_org_id"] = Guid.NewGuid().ToString() };
        var r2 = await _sync.ApplyAsync(stranger, DateTimeOffset.UtcNow, "evt_st", CancellationToken.None);
        Assert.False(r2.Applied);
        Assert.Equal(0, await Rows());
    }
}
