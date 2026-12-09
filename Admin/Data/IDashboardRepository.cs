namespace NexaApi.Admin.Data;

public class DashboardCounts
{
    public int Organizations { get; set; }
    public int ActiveOrganizations { get; set; }
    public int SuspendedOrganizations { get; set; }
    public int Users { get; set; }
    public int DisabledUsers { get; set; }
    public int LockedUsers { get; set; }
    public int ActiveMemberships { get; set; }
    public int PendingInvites { get; set; }
    public int ActiveSessions { get; set; }
    public int NewOrganizations30d { get; set; }
    public int NewUsers30d { get; set; }
}

public interface IDashboardRepository
{
    Task<DashboardCounts> GetCountsAsync(CancellationToken cancellationToken = default);
}
