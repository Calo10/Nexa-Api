using System.Reflection;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexaApi.Billing;
using NexaApi.Billing.Data;
using NexaApi.Billing.Services;
using NexaApi.Billing.Stripe;
using NexaApi.Data;

namespace NexaApi.Tests.Billing;

/// <summary>
/// Opt-in database test (DEV database only, NEXA_BILLING_IT_CONNECTION). Refunds and disputes against purchased credit grants, including the
/// out-of-order case (dispute/refund processed before the grant exists), duplicates, partial/full refunds, won/lost disputes and consumed credits.
/// </summary>
public class PaymentLifecycleIntegrationTests : IAsyncLifetime
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("NEXA_BILLING_IT_CONNECTION");
    private BillingTestData? _data;
    private Guid _org;
    private CreditService? _credits;

    private sealed class Factory : IDbConnectionFactory { public SqlConnection CreateConnection() => new(Connection); }

    public async Task InitializeAsync()
    {
        if (Connection is null) return;
        await BillingTestData.RequireDevDatabaseAsync(Connection);
        _data = new BillingTestData(Connection);
        _org = await _data.CreateOrganizationAsync();
        var f = new Factory();
        _credits = new CreditService(f, new BillingCatalogRepository(f), new OrgBillingRepository(f), Options.Create(new BillingOptions()), TimeProvider.System,
            NullLogger<CreditService>.Instance);
    }

    public async Task DisposeAsync()
    {
        if (_data is not null) await _data.CleanupAsync();
    }

    private async Task<Guid> Grant(string pi, long amount = 1000, long consumed = 0)
    {
        var id = Guid.NewGuid();
        await using var c = new SqlConnection(Connection);
        await c.ExecuteAsync(@"INSERT INTO credit_grants (id, org_id, product_key, credit_type, source, stripe_payment_intent_id, original_amount, remaining_amount, reserved_amount,
                cost_budget_usd, cost_remaining_usd, cost_reserved_usd, status, granted_at, expires_at, idempotency_key, created_at, updated_at)
            VALUES (@Id, @Org, 'leadsphere', 'ai_tokens', 'purchase', @PI, @Amount, @Remaining, 0, 10, 10, 0, 'active', SYSUTCDATETIME(), DATEADD(month, 12, SYSUTCDATETIME()), @Key, SYSUTCDATETIME(), SYSUTCDATETIME())",
            new { Id = id, Org = _org, PI = pi, Amount = amount, Remaining = amount - consumed, Key = $"it-{id:N}" });
        return id;
    }

    private async Task<(string Status, long Remaining)> State(Guid grant)
    {
        await using var c = new SqlConnection(Connection);
        var r = await c.QuerySingleAsync("SELECT status AS S, remaining_amount AS R FROM credit_grants WHERE id = @Id", new { Id = grant });
        return ((string)r.S, (long)r.R);
    }

    private static string Pi() => "pi_it_" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>Gateway stub answering only the authoritative payment state; every other call is a test error.</summary>
    private class StubGateway : DispatchProxy
    {
        public PaymentLifecycle? State;
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m!.Name == nameof(IStripeGateway.GetPaymentLifecycleAsync) ? Task.FromResult(State) : throw new NotSupportedException(m.Name);
    }

    private StripeWebhookProcessor Processor(PaymentLifecycle? state)
    {
        var gw = DispatchProxy.Create<IStripeGateway, StubGateway>();
        ((StubGateway)(object)gw).State = state;
        return new StripeWebhookProcessor(gw, null!, null!, null!, null!, _credits!, Options.Create(new BillingOptions()), NullLogger<StripeWebhookProcessor>.Instance, null!);
    }

    [SkippableIntegrationFact]
    public async Task Dispute_before_grant_is_applied_when_the_grant_is_created()
    {
        var pi = Pi();
        Assert.Equal(0, await _credits!.HandleDisputeAsync(pi, "needs_response", "dp_1", default)); // arrived first: no grant, no-op
        var g = await Grant(pi);
        var p = Processor(new PaymentLifecycle("ch_1", 1000, 0, "usd", new[] { new PaymentDispute("dp_1", "needs_response") }));
        Assert.Equal(1, await p.ReconcilePaymentAsync(pi, default));
        Assert.Equal("disputed", (await State(g)).Status);                                         // frozen, not consumable
        Assert.Equal(0, await p.ReconcilePaymentAsync(pi, default));                                // duplicate reconciliation: nothing changes
    }

    [SkippableIntegrationFact]
    public async Task Lost_dispute_before_grant_revokes_the_remaining_balance_once()
    {
        var pi = Pi();
        var g = await Grant(pi, 1000, consumed: 300);
        var p = Processor(new PaymentLifecycle("ch_2", 1000, 0, "usd", new[] { new PaymentDispute("dp_2", "lost") }));
        await p.ReconcilePaymentAsync(pi, default);
        await p.ReconcilePaymentAsync(pi, default);                                                 // duplicate: no double revocation
        var s = await State(g);
        Assert.Equal(("revoked", 0L), s);                                                           // consumed 300 stays consumed, remaining 700 revoked
        await using var c = new SqlConnection(Connection);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM credit_transactions WHERE grant_id=@G AND type='dispute_revoke'", new { G = g }));
    }

    [SkippableIntegrationFact]
    public async Task Won_dispute_restores_a_frozen_grant_and_is_idempotent()
    {
        var pi = Pi();
        var g = await Grant(pi);
        await _credits!.HandleDisputeAsync(pi, "needs_response", "dp_3", default);
        Assert.Equal("disputed", (await State(g)).Status);
        Assert.Equal(1, await _credits.HandleDisputeAsync(pi, "won", "dp_3", default));
        Assert.Equal("active", (await State(g)).Status);
        Assert.Equal(0, await _credits.HandleDisputeAsync(pi, "won", "dp_3", default));              // duplicate won event
    }

    [SkippableIntegrationFact]
    public async Task Refund_before_grant_partial_then_full_revokes_only_unused_share_without_duplicates()
    {
        var pi = Pi();
        var g = await Grant(pi, 1000, consumed: 200);
        var partial = Processor(new PaymentLifecycle("ch_4", 1000, 250, "usd", Array.Empty<PaymentDispute>()));
        await partial.ReconcilePaymentAsync(pi, default);
        await partial.ReconcilePaymentAsync(pi, default);                                           // duplicate partial refund
        Assert.Equal(550L, (await State(g)).Remaining);                                             // 800 remaining - 250 revoked
        var full = Processor(new PaymentLifecycle("ch_4", 1000, 1000, "usd", Array.Empty<PaymentDispute>()));
        await full.ReconcilePaymentAsync(pi, default);
        Assert.Equal(("revoked", 0L), await State(g));                                              // consumed 200 never erased; no negative balance
    }

    [SkippableIntegrationFact]
    public async Task Fully_consumed_grant_cannot_go_negative_and_other_packages_are_untouched()
    {
        var pi = Pi();
        var consumed = await Grant(pi, 500, consumed: 500);
        var other = await Grant(Pi(), 500);
        var p = Processor(new PaymentLifecycle("ch_5", 500, 500, "usd", Array.Empty<PaymentDispute>()));
        await p.ReconcilePaymentAsync(pi, default);
        Assert.Equal(0L, (await State(consumed)).Remaining);
        Assert.Equal(("active", 500L), await State(other));                                         // another package of the same org is isolated
    }
}
