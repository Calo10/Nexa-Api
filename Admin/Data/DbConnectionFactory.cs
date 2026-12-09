using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using NexaApi.Admin.Options;

namespace NexaApi.Admin.Data;

/// <summary>
/// Connects to the shared Nexa core database (NexaCoreDB) used by Nexa-Api, LeadSphere and NextHire.
/// </summary>
public class DbConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;
    private readonly IOptionsMonitor<SqlResilienceOptions> _options;
    private readonly ILogger<DbConnectionFactory> _logger;

    public DbConnectionFactory(IConfiguration configuration, IOptionsMonitor<SqlResilienceOptions>? options = null, ILogger<DbConnectionFactory>? logger = null)
    {
        _connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured");
        _options = options ?? new StaticOptions(new SqlResilienceOptions());
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<DbConnectionFactory>.Instance;
    }

    public SqlConnection CreateConnection() => new(_connectionString);

    public async Task<T> ReadAsync<T>(Func<SqlConnection, Task<T>> action, CancellationToken cancellationToken = default)
    {
        var o = _options.CurrentValue;
        var attempts = o.Enabled ? Math.Clamp(o.MaxAttempts, 1, 6) : 1;
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = CreateConnection();
            try
            {
                return await action(connection);
            }
            catch (Exception ex) when (attempt < attempts && !cancellationToken.IsCancellationRequested && SqlTransient.IsTransient(ex))
            {
                // A broken pooled connection must not be handed out again.
                SqlConnection.ClearPool(connection);
                var delay = Delay(attempt, o);
                _logger.LogWarning("Transient database failure ({Type}: {Message}); retry {Attempt}/{Max} in {DelayMs} ms.",
                    ex.GetType().Name, ex.Message.Length > 160 ? ex.Message[..160] : ex.Message, attempt, attempts - 1, (int)delay.TotalMilliseconds);
                await Task.Delay(delay, cancellationToken);
            }
            catch (Exception ex) when (cancellationToken.IsCancellationRequested && SqlTransient.IsTransient(ex))
            {
                throw new OperationCanceledException(cancellationToken);   // the caller gave up: report that, not the transient failure it caused
            }
            catch (Exception ex) when (attempt > 1 && SqlTransient.IsTransient(ex))
            {
                _logger.LogError(ex, "Database read failed after {Attempts} attempts.", attempt);
                throw;
            }
        }
    }

    internal static TimeSpan Delay(int attempt, SqlResilienceOptions o)
    {
        var exp = Math.Min(o.MaxDelayMilliseconds, o.BaseDelayMilliseconds * Math.Pow(2, attempt - 1));
        return TimeSpan.FromMilliseconds(exp / 2 + Random.Shared.NextDouble() * exp / 2);   // equal jitter: between half and the full step
    }

    private sealed class StaticOptions(SqlResilienceOptions value) : IOptionsMonitor<SqlResilienceOptions>
    {
        public SqlResilienceOptions CurrentValue => value;
        public SqlResilienceOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SqlResilienceOptions, string?> listener) => null;
    }
}
