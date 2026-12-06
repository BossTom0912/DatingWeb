using DatingWeb.Application.Admin;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageUsers)]
[Route("api/admin/overview")]
public sealed class AdminDashboardController : ApiControllerBase
{
    private readonly IAdminService _adminService;

    public AdminDashboardController(IAdminService adminService)
    {
        _adminService = adminService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<AdminOverviewResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminOverviewResponse>>> GetOverview(CancellationToken cancellationToken)
    {
        var result = await _adminService.GetOverviewAsync(cancellationToken);
        return ToActionResult(result);
    }
}
