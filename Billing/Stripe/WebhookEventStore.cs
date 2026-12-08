using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Billing.Data;
using NexaApi.Data;

namespace NexaApi.Billing.Stripe;

/// <summary>Persists every verified Stripe event before processing (dedupe, audit, replay).</summary>
public class WebhookEventStore
{
    private readonly IDbConnectionFactory _db;

    public WebhookEventStore(IDbConnectionFactory db) => _db = db;

    private const string Select = @"
        SELECT id AS Id, stripe_event_id AS StripeEventId, type AS Type, livemode AS Livemode, api_version AS ApiVersion,
               stripe_created_at AS StripeCreatedAt, payload AS Payload, status AS Status, attempts AS Attempts, last_error AS LastError,
               org_id AS OrgId, received_at AS ReceivedAt, processed_at AS ProcessedAt
        FROM stripe_webhook_events";

    /// <summary>Inserts the event; returns the stored row and whether it was already known.</summary>
    public async Task<(StripeEventRow Row, bool Duplicate)> SaveAsync(string eventId, string type, bool livemode, string? apiVersion, DateTimeOffset created,
        string payload, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        try
        {
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO stripe_webhook_events (id, stripe_event_id, type, livemode, api_version, stripe_created_at, payload, status, attempts, received_at)
                VALUES (NEWID(), @EventId, @Type, @Live, @Api, @Created, @Payload, 'received', 0, SYSUTCDATETIME())",
                new { EventId = eventId, Type = type, Live = livemode, Api = apiVersion, Created = created, Payload = payload }, cancellationToken: ct));
            return ((await GetByEventIdAsync(eventId, ct))!, false);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return ((await GetByEventIdAsync(eventId, ct))!, true);
        }
    }

    /// <summary>Claims the event for processing (one worker at a time). False when another worker holds it or it is finished.</summary>
    public async Task<bool> TryClaimAsync(Guid id, bool force, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE stripe_webhook_events SET status = 'processing', attempts = attempts + 1, last_error = NULL
            WHERE id = @Id AND (status IN ('received', 'failed')
                                OR (status = 'processing' AND received_at < DATEADD(MINUTE, -10, SYSUTCDATETIME()))
                                OR (@Force = 1 AND status <> 'processing'))",
            new { Id = id, Force = force }, cancellationToken: ct)) > 0;
    }

    public async Task CompleteAsync(Guid id, string status, Guid? orgId, string? note, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE stripe_webhook_events SET status = @Status, org_id = COALESCE(@OrgId, org_id), last_error = @Note, processed_at = SYSUTCDATETIME()
            WHERE id = @Id", new { Id = id, Status = status, OrgId = orgId, Note = Truncate(note) }, cancellationToken: ct));
    }

    public async Task FailAsync(Guid id, string error, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE stripe_webhook_events SET status = 'failed', last_error = @Error WHERE id = @Id",
            new { Id = id, Error = Truncate(error) }, cancellationToken: ct));
    }

    public async Task<StripeEventRow?> GetByEventIdAsync(string eventId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<StripeEventRow>(new CommandDefinition(Select + " WHERE stripe_event_id = @E", new { E = eventId }, cancellationToken: ct));
    }

    public async Task<List<StripeEventRow>> ListAsync(string? status, string? type, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<StripeEventRow>(new CommandDefinition(Select + @"
            WHERE (@Status IS NULL OR status = @Status) AND (@Type IS NULL OR type = @Type) ORDER BY received_at DESC
            OFFSET 0 ROWS FETCH NEXT @Take ROWS ONLY", new { Status = status, Type = type, Take = take }, cancellationToken: ct))).ToList();
    }

    /// <summary>Failed events eligible for automatic retry (bounded attempts, backoff by attempt count).</summary>
    public async Task<List<StripeEventRow>> ListRetryableAsync(int maxAttempts, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<StripeEventRow>(new CommandDefinition(Select + @"
            WHERE status = 'failed' AND attempts < @Max AND received_at < DATEADD(MINUTE, -POWER(2, attempts), SYSUTCDATETIME())
            ORDER BY received_at OFFSET 0 ROWS FETCH NEXT @Take ROWS ONLY", new { Max = maxAttempts, Take = take }, cancellationToken: ct))).ToList();
    }

    private static string? Truncate(string? s) => s is null ? null : s.Length > 2000 ? s[..2000] : s;
}
