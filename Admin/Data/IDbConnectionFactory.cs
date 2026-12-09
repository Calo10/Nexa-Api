using Microsoft.Data.SqlClient;

namespace NexaApi.Admin.Data;

public interface IDbConnectionFactory
{
    SqlConnection CreateConnection();

    /// <summary>
    /// Runs a read-only database action on a fresh connection. Transient failures (transport, throttling, failover, deadlock victim, timeout) are
    /// retried a bounded number of times with exponential backoff and jitter on a new connection; permanent failures and cancellation are not.
    /// The action must not write: it can be executed more than once.
    /// </summary>
    Task<T> ReadAsync<T>(Func<SqlConnection, Task<T>> action, CancellationToken cancellationToken = default);
}
