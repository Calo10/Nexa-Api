using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using NexaApi.Admin.Data;
using NexaApi.Admin.Options;
using Xunit;

public class SqlRetryTests
{
    static SqlException Sql(int number, string msg = "boom")
    {
        var err = (SqlError)typeof(SqlError).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .First(c => c.GetParameters().Length == 8).Invoke(new object?[] { number, (byte)0, (byte)20, "srv", msg, "proc", 1, null });
        var col = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), true)!;
        typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(col, new object[] { err });
        return (SqlException)typeof(SqlException).GetMethod("CreateException", BindingFlags.Static | BindingFlags.NonPublic,
            new[] { typeof(SqlErrorCollection), typeof(string) })!.Invoke(null, new object[] { col, "12.0" })!;
    }

    static DbConnectionFactory Factory(int attempts = 3, bool enabled = true)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = "Server=127.0.0.1,1;Database=x;User Id=a;Password=b;Connect Timeout=1" }).Build();
        var o = new SqlResilienceOptions { MaxAttempts = attempts, BaseDelayMilliseconds = 1, MaxDelayMilliseconds = 4, Enabled = enabled };
        return new DbConnectionFactory(cfg, new Mon(o));
    }
    sealed class Mon(SqlResilienceOptions v) : IOptionsMonitor<SqlResilienceOptions>
    { public SqlResilienceOptions CurrentValue => v; public SqlResilienceOptions Get(string? n) => v; public IDisposable? OnChange(Action<SqlResilienceOptions, string?> l) => null; }

    [Fact] public async Task TransientReadRecovers()
    {
        var n = 0;
        var r = await Factory().ReadAsync(_ => Task.FromResult(++n < 3 ? throw Sql(40613) : 42));
        Assert.Equal(42, r); Assert.Equal(3, n);
    }
    [Fact] public async Task PermanentFailureIsNotRetried()
    {
        var n = 0;
        await Assert.ThrowsAsync<SqlException>(() => Factory().ReadAsync<int>(_ => { n++; throw Sql(547); }));   // constraint
        Assert.Equal(1, n);
    }
    [Theory] [InlineData(102)] [InlineData(18456)] [InlineData(229)] [InlineData(2627)]
    public async Task SyntaxAuthPermissionDuplicateAreNeverTransient(int number)
    {
        var n = 0;
        await Assert.ThrowsAsync<SqlException>(() => Factory().ReadAsync<int>(_ => { n++; throw Sql(number); }));
        Assert.Equal(1, n);
    }
    [Fact] public async Task ExhaustionThrowsTheOriginalErrorAfterBoundedAttempts()
    {
        var n = 0;
        var ex = await Assert.ThrowsAsync<SqlException>(() => Factory(3).ReadAsync<int>(_ => { n++; throw Sql(1205); }));
        Assert.Equal(3, n); Assert.Equal(1205, ex.Number);
    }
    [Fact] public async Task CancellationStopsRetrying()
    {
        using var cts = new CancellationTokenSource(); var n = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Factory(5).ReadAsync<int>(_ => { n++; cts.Cancel(); throw Sql(40501); }, cts.Token));
        Assert.Equal(1, n);
    }
    [Fact] public async Task DisabledMeansSingleAttempt()
    {
        var n = 0;
        await Assert.ThrowsAsync<SqlException>(() => Factory(5, false).ReadAsync<int>(_ => { n++; throw Sql(40613); }));
        Assert.Equal(1, n);
    }
    [Fact] public async Task NonSqlErrorsAreNotRetried()
    {
        var n = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Factory().ReadAsync<int>(_ => { n++; throw new InvalidOperationException("logic"); }));
        Assert.Equal(1, n);
    }
    [Fact] public async Task EachAttemptUsesAFreshConnection()
    {
        var seen = new List<SqlConnection>(); var n = 0;
        await Factory().ReadAsync(c => { seen.Add(c); return Task.FromResult(++n < 3 ? throw Sql(10054) : 1); });
        Assert.Equal(3, seen.Distinct().Count());
    }
    [Fact] public void WritesNeverUseReadAsync()
    {
        // Structural guard: no repository method that writes goes through ReadAsync (a retry could duplicate the write).
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../Admin/Data"));
        var write = new System.Text.RegularExpressions.Regex(@"\b(INSERT|UPDATE|DELETE|MERGE)\b");
        Assert.True(Directory.Exists(root), $"admin data folder not found: {root}");
        var files = Directory.GetFiles(root, "*Repository.cs"); Assert.NotEmpty(files);
        foreach (var f in files)
            foreach (var m in System.Text.RegularExpressions.Regex.Split(File.ReadAllText(f), @"\n    public ").Skip(1))
                if (m.Contains("ReadAsync(")) Assert.False(write.IsMatch(m), $"{Path.GetFileName(f)}: a writing method uses ReadAsync: {m.Split('(')[0]}");
    }
}
