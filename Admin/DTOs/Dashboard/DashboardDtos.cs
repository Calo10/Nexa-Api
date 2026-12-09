using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Audit;

namespace NexaApi.Admin.DTOs.Dashboard;

public record ProductUsageDto(string Key, string Name, string? Color, bool IsConfigured, int LicensedOrganizations);

public record PlanUsageDto(Guid PlanId, string PlanKey, string? ProductKey, string PlanName, int Organizations, int PriceCents, string Interval, string Currency);

public record RecentOrganizationDto(Guid Id, string Name, string Status, DateTimeOffset CreatedAt);

public record DashboardDto(
    DashboardCounts Counts,
    long MonthlyRecurringRevenueCents,
    string Currency,
    Dictionary<string, int> SubscriptionsByStatus,
    List<ProductUsageDto> Products,
    List<PlanUsageDto> Plans,
    List<RecentOrganizationDto> RecentOrganizations,
    List<AuditEntryDto> RecentActivity);
