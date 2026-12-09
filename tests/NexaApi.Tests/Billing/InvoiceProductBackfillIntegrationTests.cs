using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Billing.Data;
using NexaApi.Data;

namespace NexaApi.Tests.Billing;

/// <summary>
/// Opt-in database test (DEV database only, NEXA_BILLING_IT_CONNECTION). Regression for out-of-order Stripe delivery: the first invoice of a
/// Checkout can be stored before the subscription is known locally and must be attributed to its product once the subscription exists.
/// </summary>
public class InvoiceProductBackfillIntegrationTests : IAsyncLifetime
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("NEXA_BILLING_IT_CONNECTION");
    private BillingTestData? _data;
    private Guid _org;
    private OrgBillingRepository? _repo;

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
        _repo = new OrgBillingRepository(new Factory());
    }

    public async Task DisposeAsync()
    {
        if (_data is not null) await _data.CleanupAsync();
    }

    private static InvoiceRow Invoice(Guid org, string id, string? subscription, string? product) => new()
    {
        OrgId = org, ProductKey = product, StripeInvoiceId = id, StripeSubscriptionId = subscription, Status = "paid", Currency = "USD",
        AmountDueMinor = 1000, AmountPaidMinor = 1000, PeriodStart = DateTimeOffset.UtcNow, PeriodEnd = DateTimeOffset.UtcNow.AddMonths(1),
        StripeCreatedAt = DateTimeOffset.UtcNow,
    };

    private async Task<string?> ProductOf(string invoiceId)
    {
        using var c = new SqlConnection(Connection);
        return await c.ExecuteScalarAsync<string?>("SELECT product_key FROM billing_invoices WHERE stripe_invoice_id = @Id", new { Id = invoiceId });
    }

    [SkippableIntegrationFact]
    public async Task Invoice_stored_before_its_subscription_is_attributed_when_the_subscription_arrives()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        string early = $"in_it_early_{tag}", attributed = $"in_it_attr_{tag}", other = $"in_it_other_{tag}";
        string sub = $"sub_it_{tag}", otherSub = $"sub_it_other_{tag}";
        await _repo!.UpsertInvoiceAsync(Invoice(_org, early, sub, null), default);          // arrived first: product unknown
        await _repo.UpsertInvoiceAsync(Invoice(_org, attributed, sub, "nexthire"), default); // already attributed: must not change
        await _repo.UpsertInvoiceAsync(Invoice(_org, other, otherSub, null), default);       // another subscription: must stay untouched

        Assert.Equal(1, await _repo.BackfillInvoiceProductAsync(_org, sub, "leadsphere", default));

        Assert.Equal("leadsphere", await ProductOf(early));
        Assert.Equal("nexthire", await ProductOf(attributed));
        Assert.Null(await ProductOf(other));
        Assert.Equal(0, await _repo.BackfillInvoiceProductAsync(_org, sub, "leadsphere", default)); // idempotent
        Assert.Equal(0, await _repo.BackfillInvoiceProductAsync(_org, null, "leadsphere", default));
    }
}
