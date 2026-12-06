using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Manager;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Manager;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanViewManagerDashboard)]
[Route("api/manager/dashboard")]
public sealed class ManagerDashboardController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IManagerContentService _managerContentService;

    public ManagerDashboardController(
        ICurrentUserService currentUserService,
        IManagerContentService managerContentService)
    {
        _currentUserService = currentUserService;
        _managerContentService = managerContentService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<ManagerDashboardResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ManagerDashboardResponse>>> GetDashboard(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerDashboardResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _managerContentService.GetDashboardAsync(userId, cancellationToken);
        return ToActionResult(result);
    }
}
