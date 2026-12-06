using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageUsers)]
[Route("api/admin/users")]
public sealed class AdminUsersController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IAdminService _adminService;

    public AdminUsersController(ICurrentUserService currentUserService, IAdminService adminService)
    {
        _currentUserService = currentUserService;
        _adminService = adminService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<AdminUserSummaryResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminUserSummaryResponse>>>> List(
        [FromQuery] AdminUserQuery query,
        CancellationToken cancellationToken)
    {
        var result = await _adminService.ListUsersAsync(query, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AdminUserDetailResponse>>> GetDetail(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await _adminService.GetUserDetailAsync(id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/lock")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminUserDetailResponse>>> Lock(
        Guid id,
        [FromBody] AdminUserReasonRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminUserDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.LockUserAsync(adminUserId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/unlock")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminUserDetailResponse>>> Unlock(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminUserDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.UnlockUserAsync(adminUserId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/force-logout")]
    [ProducesResponseType(typeof(ApiResponse<AdminForceLogoutResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminForceLogoutResponse>>> ForceLogout(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminForceLogoutResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.ForceLogoutUserAsync(adminUserId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminUserDetailResponse>>> SoftDelete(
        Guid id,
        [FromBody] AdminUserReasonRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminUserDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.SoftDeleteUserAsync(adminUserId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/force-regenerate-aura-id")]
    [ProducesResponseType(typeof(ApiResponse<AdminForceRegenerateAuraIdResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminForceRegenerateAuraIdResponse>>> ForceRegenerateAuraId(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminForceRegenerateAuraIdResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.ForceRegenerateAuraIdAsync(adminUserId, id, cancellationToken);
        return ToActionResult(result);
    }

    [Authorize(Policy = AuthPolicies.CanManageRoles)]
    [HttpPut("{id:guid}/roles")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminUserDetailResponse>>> UpdateRoles(
        Guid id,
        [FromBody] AdminUpdateUserRolesRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminUserDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.UpdateUserRolesAsync(adminUserId, id, request, cancellationToken);
        return ToActionResult(result);
    }
}
