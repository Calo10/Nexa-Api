using NexaApi.Admin.DTOs.Dashboard;

namespace NexaApi.Admin.Services;

public interface IDashboardService
{
    Task<DashboardDto> GetAsync(CancellationToken cancellationToken = default);
}
