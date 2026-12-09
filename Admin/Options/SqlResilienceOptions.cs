namespace NexaApi.Admin.Options;

/// <summary>Section "SqlResilience": bounded retry of transient database failures (read paths; writes never retry once a command may have run).</summary>
public class SqlResilienceOptions
{
    public const string SectionName = "SqlResilience";

    public bool Enabled { get; set; } = true;
    /// <summary>Total attempts including the first one.</summary>
    public int MaxAttempts { get; set; } = 3;
    public int BaseDelayMilliseconds { get; set; } = 200;
    public int MaxDelayMilliseconds { get; set; } = 2000;
}
