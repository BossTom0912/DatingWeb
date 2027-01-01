using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Dashboard;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanUseUserApp)]
[Route("api/dashboard")]
public sealed class DashboardController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IDashboardService _dashboardService;

    public DashboardController(
        ICurrentUserService currentUserService,
        IDashboardService dashboardService)
    {
        _currentUserService = currentUserService;
        _dashboardService = dashboardService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<DashboardResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DashboardResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<DashboardResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<DashboardResponse>>> Get(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DashboardResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _dashboardService.GetDashboardAsync(userId, cancellationToken));
    }
}
