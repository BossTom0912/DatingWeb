using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageRoles)]
[Route("api/admin/roles")]
public sealed class AdminRolesController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IAdminService _adminService;

    public AdminRolesController(ICurrentUserService currentUserService, IAdminService adminService)
    {
        _currentUserService = currentUserService;
        _adminService = adminService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<AdminRolesMatrixResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminRolesMatrixResponse>>> GetMatrix(CancellationToken cancellationToken)
    {
        var result = await _adminService.GetRolesMatrixAsync(cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<AdminRoleItemResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<AdminRoleItemResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminRoleItemResponse>>> Create(
        [FromBody] CreateCustomRoleRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminRoleItemResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.CreateCustomRoleAsync(adminUserId, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/permissions")]
    [ProducesResponseType(typeof(ApiResponse<AdminRoleItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AdminRoleItemResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminRoleItemResponse>>> UpdatePermissions(
        Guid id,
        [FromBody] UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<AdminRoleItemResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.UpdateRolePermissionsAsync(adminUserId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<bool>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _adminService.DeleteCustomRoleAsync(adminUserId, id, cancellationToken);
        return ToActionResult(result);
    }
}
