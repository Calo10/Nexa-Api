using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Services;
using NexaApi.Data;

namespace NexaApi.Tests.Billing;

/// <summary>
/// Opt-in database tests for the atomic ledger (concurrency, credits, idempotency).
/// Run against a DEV database only: set NEXA_BILLING_IT_CONNECTION to its connection string.
/// Each test creates its own throw-away organization and deletes it at the end (cascade).
/// </summary>
public class UsageLedgerIntegrationTests : IAsyncLifetime
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("NEXA_BILLING_IT_CONNECTION");
    private BillingTestData? _data;
    private Guid _org;
    private UsageLedger? _ledger;

    private sealed class Factory : IDbConnectionFactory
    {
        public SqlConnection CreateConnection() => new(Connection);
    }

    public async Task InitializeAsync()
    {
        if (Connection is null) return;
        await BillingTestData.RequireDevDatabaseAsync(Connection);
        _data = new BillingTestData(Connection);
        _org = await _data.CreateOrganizationAsync();
        _ledger = new UsageLedger(new Factory());
    }

    public async Task DisposeAsync()
    {
        if (_data is not null) await _data.CleanupAsync();
    }

    private LedgerScope Scope(decimal? limit, string? creditType = null, bool cost = false, decimal? budget = null) =>
        new(_org, "nexthire", "nexthire.messaging.email.monthly", new UsagePeriod(new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            limit, creditType, cost, budget);

    [SkippableIntegrationFact]
    public async Task Concurrent_reservations_never_exceed_the_limit()
    {
        var scope = Scope(limit: 1000);
        var tasks = Enumerable.Range(0, 40).Select(i => _ledger!.ReserveAsync(scope, 100, 0m, $"k{i}", null, DateTimeOffset.UtcNow.AddMinutes(5), default));
        var results = await Task.WhenAll(tasks);
        Assert.Equal(10, results.Count(r => r.Success));
        Assert.All(results.Where(r => !r.Success), r => Assert.Equal("limit_exceeded", r.Reason));
        var counter = (await _ledger!.GetCountersAsync(_org, "nexthire", scope.Period.Start, default)).Single();
        Assert.Equal(1000, counter.Reserved);
        Assert.Equal(0, counter.Used);
    }

    [SkippableIntegrationFact]
    public async Task Same_idempotency_key_returns_the_same_reservation_under_concurrency()
    {
        var scope = Scope(limit: 1000);
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _ledger!.ReserveAsync(scope, 100, 0m, "same", null, DateTimeOffset.UtcNow.AddMinutes(5), default)));
        Assert.All(results, r => Assert.True(r.Success));
        Assert.Single(results.Select(r => r.Reservation!.Id).Distinct());
        var counter = (await _ledger!.GetCountersAsync(_org, "nexthire", scope.Period.Start, default)).Single();
        Assert.Equal(100, counter.Reserved);
    }

    [SkippableIntegrationFact]
    public async Task Commit_moves_reserved_to_used_and_release_returns_it()
    {
        var scope = Scope(limit: 1000);
        var a = await _ledger!.ReserveAsync(scope, 300, 0m, "a", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        var b = await _ledger.ReserveAsync(scope, 200, 0m, "b", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        var commit = await _ledger.CommitAsync(scope, a.Reservation!.Id, 250, null, default);
        var replay = await _ledger.CommitAsync(scope, a.Reservation.Id, 250, null, default);
        await _ledger.ReleaseAsync(_org, "nexthire", b.Reservation!.Id, "released", default);
        Assert.Equal(250, commit.FromIncluded);
        Assert.True(replay.Replayed);
        var counter = (await _ledger.GetCountersAsync(_org, "nexthire", scope.Period.Start, default)).Single();
        Assert.Equal(250, counter.Used);
        Assert.Equal(0, counter.Reserved);
    }

    [SkippableIntegrationFact]
    public async Task Overflow_is_covered_by_credits_earliest_expiry_first()
    {
        await using (var c = new SqlConnection(Connection))
        {
            foreach (var (amount, months) in new[] { (500L, 6), (500L, 1) })
                await c.ExecuteAsync(@"
                    INSERT INTO credit_grants (id, org_id, product_key, credit_type, source, original_amount, remaining_amount, reserved_amount, status, granted_at, expires_at, idempotency_key)
                    VALUES (NEWID(), @Org, 'nexthire', 'ai_tokens', 'adjustment', @A, @A, 0, 'active', SYSUTCDATETIME(), DATEADD(MONTH, @M, SYSUTCDATETIME()), CONCAT('it-', NEWID()))",
                    new { Org = _org, A = amount, M = months });
        }
        var scope = Scope(limit: 100, creditType: "ai_tokens");
        var r = await _ledger!.ReserveAsync(scope, 700, 0m, "overflow", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.True(r.Success);
        Assert.Equal(100, r.Reservation!.FromIncluded);
        Assert.Equal(600, r.Reservation.FromCredits);
        var commit = await _ledger.CommitAsync(scope, r.Reservation.Id, 700, null, default);
        Assert.Equal(600, commit.FromCredits);
        await using var c2 = new SqlConnection(Connection);
        var remaining = (await c2.QueryAsync<long>("SELECT remaining_amount FROM credit_grants WHERE org_id = @Org ORDER BY expires_at", new { Org = _org })).ToList();
        Assert.Equal(new long[] { 0, 400 }, remaining); // the grant expiring first is consumed first
        var tooMuch = await _ledger.ReserveAsync(scope, 401, 0m, "too-much", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.False(tooMuch.Success);
        Assert.Equal("insufficient_balance", tooMuch.Reason);
    }

    [SkippableIntegrationFact]
    public async Task Cost_budget_blocks_ai_reservations_beyond_budget()
    {
        var scope = Scope(limit: 1_000_000, cost: true, budget: 1.00m);
        var ok = await _ledger!.ReserveAsync(scope, 1000, 0.80m, "c1", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        var over = await _ledger.ReserveAsync(scope, 1000, 0.30m, "c2", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.True(ok.Success);
        Assert.False(over.Success);
        Assert.Equal("ai_budget_exceeded", over.Reason);
    }

    [SkippableIntegrationFact]
    public async Task Purchased_credits_cannot_bypass_the_cost_budget()
    {
        // 1M purchased tokens that carry NO cost budget, plan budget exhausted (0): a cost-bearing AI call must be refused.
        await using (var c = new SqlConnection(Connection))
            await c.ExecuteAsync(@"
                INSERT INTO credit_grants (id, org_id, product_key, credit_type, source, original_amount, remaining_amount, reserved_amount, cost_budget_usd, cost_remaining_usd,
                                           status, granted_at, expires_at, idempotency_key)
                VALUES (NEWID(), @Org, 'nexthire', 'ai_tokens', 'adjustment', 1000000, 1000000, 0, 0, 0, 'active', SYSUTCDATETIME(), DATEADD(MONTH, 12, SYSUTCDATETIME()), CONCAT('it-', NEWID()))",
                new { Org = _org });
        var scope = Scope(limit: 0, creditType: "ai_tokens", cost: true, budget: 0m);
        var blocked = await _ledger!.ReserveAsync(scope, 1000, 0.01m, "no-budget", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.False(blocked.Success);
        Assert.Equal("ai_budget_exceeded", blocked.Reason);

        // With a budget extension of 0.05 USD the same credits can be used up to that cost, not beyond.
        await using (var c = new SqlConnection(Connection))
            await c.ExecuteAsync("UPDATE credit_grants SET cost_budget_usd = 0.05, cost_remaining_usd = 0.05 WHERE org_id = @Org", new { Org = _org });
        Assert.True((await _ledger.ReserveAsync(scope, 1000, 0.04m, "within", null, DateTimeOffset.UtcNow.AddMinutes(5), default)).Success);
        var over = await _ledger.ReserveAsync(scope, 1000, 0.02m, "over", null, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.False(over.Success);
        Assert.Equal("ai_budget_exceeded", over.Reason);
    }

    [SkippableIntegrationFact]
    public async Task Cleanup_only_touches_records_owned_by_the_test_run()
    {
        var other = new BillingTestData(Connection!);
        var bystander = await other.CreateOrganizationAsync();
        try
        {
            var bystanderScope = new LedgerScope(bystander, "nexthire", "nexthire.messaging.email.monthly",
                new UsagePeriod(new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), 100, null, false, null);
            await _ledger!.RecordAsync(bystanderScope, 5, 0m, "bystander-usage", "test", null, DateTimeOffset.UtcNow, null, default);

            // This run cannot delete an organization owned by another run...
            await Assert.ThrowsAsync<InvalidOperationException>(() => _data!.DeleteAsync(bystander));
            // ...and cleaning up this run leaves the other run's organization and ledger rows untouched.
            await _data!.CleanupAsync();
            await using var c = new SqlConnection(Connection);
            Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM organizations WHERE id = @Id", new { Id = _org }));
            Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM organizations WHERE id = @Id", new { Id = bystander }));
            Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM usage_events WHERE org_id = @Id", new { Id = bystander }));
        }
        finally
        {
            await other.CleanupAsync();
        }
    }
}

/// <summary>Fact that is skipped unless NEXA_BILLING_IT_CONNECTION is set.</summary>
public sealed class SkippableIntegrationFactAttribute : FactAttribute
{
    public SkippableIntegrationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NEXA_BILLING_IT_CONNECTION")))
            Skip = "Set NEXA_BILLING_IT_CONNECTION (dev database) to run billing integration tests.";
    }
}
