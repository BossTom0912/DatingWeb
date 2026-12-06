using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageSystemSettings)]
[Route("api/admin/settings")]
public sealed class AdminSettingsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IAdminService _adminService;

    public AdminSettingsController(ICurrentUserService currentUserService, IAdminService adminService)
    {
        _currentUserService = currentUserService;
        _adminService = adminService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AdminAppSettingResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AdminAppSettingResponse>>>> List(CancellationToken cancellationToken)
    {
        var result = await _adminService.ListSettingsAsync(cancellationToken);
        return ToActionResult(result);
    }

    [HttpPut("{key}")]
    [ProducesResponseType(typeof(ApiResponse<AdminAppSettingResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AdminAppSettingResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<AdminAppSettingResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AdminAppSettingResponse>>> Update(
        string key,
        [FromBody] UpdateAppSettingRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminAppSettingResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.UpdateSettingAsync(adminUserId, key, request, cancellationToken);
        return ToActionResult(result);
    }
}
