using Microsoft.Extensions.Options;
using NexaApi.Billing.Stripe;

namespace NexaApi.Billing.Services;

/// <summary>
/// Periodic housekeeping (every Billing:Maintenance:IntervalSeconds):
///   * releases expired usage reservations (returns allowance / credits / budget);
///   * expires purchased credit grants past their expiry;
///   * applies due downgrades and contract ends of manual subscriptions;
///   * retries failed Stripe webhook events with exponential backoff (max 8 attempts).
/// Every step is idempotent and safe to run on several instances at once.
/// </summary>
public class BillingMaintenanceWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly MaintenanceOptions _options;
    private readonly ILogger<BillingMaintenanceWorker> _logger;

    public BillingMaintenanceWorker(IServiceScopeFactory scopes, IOptions<BillingOptions> options, ILogger<BillingMaintenanceWorker> logger)
    {
        _scopes = scopes;
        _options = options.Value.Maintenance;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled) { _logger.LogWarning("Billing maintenance worker disabled (Billing:Maintenance:Enabled = false)"); return; }
        _logger.LogInformation("Billing maintenance worker started (every {Seconds} s)", Math.Max(10, _options.IntervalSeconds));
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, _options.IntervalSeconds)));
        do
        {
            try
            {
                _logger.LogDebug("Billing maintenance run starting");
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Billing maintenance run failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).AsTask().ContinueWith(t => !t.IsCanceled && t.Result, CancellationToken.None));
    }

    public async Task<object> RunOnceAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var ledger = sp.GetRequiredService<UsageLedger>();
        var credits = sp.GetRequiredService<CreditService>();
        var admin = sp.GetRequiredService<BillingAdminService>();
        var store = sp.GetRequiredService<WebhookEventStore>();
        var processor = sp.GetRequiredService<StripeWebhookProcessor>();

        var released = 0;
        foreach (var (id, orgId, product) in await ledger.ListExpiredReservationsAsync(DateTimeOffset.UtcNow, 200, ct))
        {
            await ledger.ReleaseAsync(orgId, product, id, "expired", ct);
            EntitlementService.Invalidate(orgId);
            released++;
        }
        var expiredGrants = await credits.ExpireDueGrantsAsync(ct);
        var manual = await admin.ApplyDueManualChangesAsync(ct);
        var trialsEnded = await sp.GetRequiredService<TrialService>().ExpireDueAsync(ct);
        var providerReleased = await sp.GetRequiredService<ProviderUsageService>().ReleaseExpiredAsync(ct);

        var retried = 0;
        foreach (var e in await store.ListRetryableAsync(8, 20, ct))
        {
            try
            {
                await processor.ReplayAsync(e.StripeEventId, force: false, ct);
                retried++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Retry of Stripe event {EventId} failed (attempt {Attempt})", e.StripeEventId, e.Attempts + 1);
            }
        }

        var mrrSnapshotRows = 0;
        try
        {
            mrrSnapshotRows = await sp.GetRequiredService<NexaApi.Billing.Admin.BillingConsoleService>().SnapshotMrrIfDueAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Daily MRR snapshot failed");
        }

        if (trialsEnded + providerReleased > 0)
            _logger.LogInformation("Billing maintenance: {Trials} trials ended, {Provider} provider reservations released", trialsEnded, providerReleased);
        if (released + expiredGrants + manual + retried > 0)
            _logger.LogInformation("Billing maintenance: {Released} reservations released, {Expired} credit grants expired, {Manual} manual changes, {Retried} webhooks retried",
                released, expiredGrants, manual, retried);
        return new { released, expiredGrants, manual, retried, mrrSnapshotRows, trialsEnded, providerReleased };
    }
}
