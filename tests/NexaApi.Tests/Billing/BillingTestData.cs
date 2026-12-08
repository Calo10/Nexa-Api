using Dapper;
using Microsoft.Data.SqlClient;

namespace NexaApi.Tests.Billing;

/// <summary>
/// Test data ownership for DB integration tests. Every organization a test creates carries an explicit marker
/// (slug "it-billing-{runId}-{orgId}") and cleanup deletes only rows of organizations owned by the current run,
/// by primary key. Nothing is ever truncated or deleted by pattern across the whole table.
/// </summary>
public sealed class BillingTestData
{
    public const string Prefix = "it-billing-";
    private readonly string _connection;
    private readonly List<Guid> _created = new();

    public BillingTestData(string connection, string? runId = null)
    {
        _connection = connection;
        RunId = runId ?? Guid.NewGuid().ToString("N")[..12];
    }

    public string RunId { get; }
    public string Marker => $"{Prefix}{RunId}-";

    public static async Task<string> RequireDevDatabaseAsync(string connection)
    {
        await using var c = new SqlConnection(connection);
        var db = await c.ExecuteScalarAsync<string>("SELECT DB_NAME()");
        if (db is null || !db.Contains("dev", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Refusing to run integration tests on '{db}'.");
        return db;
    }

    public async Task<Guid> CreateOrganizationAsync()
    {
        var id = Guid.NewGuid();
        await using var c = new SqlConnection(_connection);
        await c.ExecuteAsync("INSERT INTO organizations (id, name, slug, status, created_at, updated_at) VALUES (@Id, @Slug, @Slug, 'active', SYSUTCDATETIME(), SYSUTCDATETIME())",
            new { Id = id, Slug = $"{Marker}{id:N}" });
        _created.Add(id);
        return id;
    }

    /// <summary>Deletes one organization created by this run and its ledger rows (tables without FK cascade). Refuses anything else.</summary>
    public async Task DeleteAsync(Guid orgId)
    {
        await using var c = new SqlConnection(_connection);
        var slug = await c.ExecuteScalarAsync<string?>("SELECT slug FROM organizations WHERE id = @Id", new { Id = orgId });
        if (slug is null) return;
        if (!slug.StartsWith(Marker, StringComparison.Ordinal) || !_created.Contains(orgId))
            throw new InvalidOperationException($"Organization {orgId} was not created by test run {RunId}; refusing to delete it.");
        await c.ExecuteAsync(@"
            DELETE FROM usage_events WHERE org_id = @Id;
            DELETE FROM ai_usage_events WHERE org_id = @Id;
            DELETE FROM credit_transactions WHERE org_id = @Id;
            DELETE FROM billing_events WHERE org_id = @Id;
            DELETE FROM billing_invoices WHERE org_id = @Id;
            DELETE FROM organizations WHERE id = @Id;", new { Id = orgId });
        _created.Remove(orgId);
    }

    public async Task CleanupAsync()
    {
        foreach (var id in _created.ToList()) await DeleteAsync(id);
    }
}
