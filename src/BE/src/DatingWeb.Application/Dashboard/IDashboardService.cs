using DatingWeb.Application.Common;
using DatingWeb.Contracts.Dashboard;

namespace DatingWeb.Application.Dashboard;

public interface IDashboardService
{
    Task<ApplicationResult<DashboardResponse>> GetDashboardAsync(
        Guid userId,
        CancellationToken cancellationToken);
}
