using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace NexaApi.Admin.Data;

/// <summary>Which database failures are worth a bounded retry. Permanent failures (constraint, syntax, permission, authentication) are never transient.</summary>
public static class SqlTransient
{
    // Network / transport, Azure SQL reconfiguration and throttling, deadlock victim, timeout.
    private static readonly HashSet<int> Numbers = new()
    {
        -2,       // command timeout
        20, 64, 233, 10053, 10054, 10060, 10928, 10929, 11001,
        121,      // semaphore timeout
        1205,     // deadlock victim
        4060,     // cannot open database (failover window)
        4221,     // login to read-secondary failed
        40197, 40501, 40613, 49918, 49919, 49920,
    };

    public static bool IsTransient(Exception ex)
    {
        switch (ex)
        {
            case SqlException sql:
                return sql.Errors.Cast<SqlError>().Any(e => Numbers.Contains(e.Number))
                    || Numbers.Contains(sql.Number)
                    || sql.Message.Contains("transport-level error", StringComparison.OrdinalIgnoreCase)
                    || (sql.InnerException is not null && IsTransient(sql.InnerException));
            case IOException or SocketException:
                return true;
            case TimeoutException:
                return true;
            case InvalidOperationException ioe when ioe.Message.Contains("Connection must be valid and open", StringComparison.OrdinalIgnoreCase)
                                                    || ioe.Message.Contains("timeout period elapsed prior to obtaining a connection from the pool", StringComparison.OrdinalIgnoreCase):
                return true;
            default:
                return false;
        }
    }
}
