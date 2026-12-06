using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Couples;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageUsers)]
[Route("api/admin/couple-disconnection-requests")]
public sealed class AdminCoupleDisconnectionRequestsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly ICoupleService _coupleService;
    private readonly IAdminService _adminService;

    public AdminCoupleDisconnectionRequestsController(
        ICurrentUserService currentUserService,
        ICoupleService coupleService,
        IAdminService adminService)
    {
        _currentUserService = currentUserService;
        _coupleService = coupleService;
        _adminService = adminService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<AdminDisconnectionRequestItemResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminDisconnectionRequestItemResponse>>>> List(
        [FromQuery] AdminDisconnectionQuery query,
        CancellationToken cancellationToken)
    {
        return ToActionResult(await _adminService.ListDisconnectionRequestsAsync(query, cancellationToken));
    }

    [HttpGet("pending")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CoupleDisconnectionRequestResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CoupleDisconnectionRequestResponse>>>> GetPending(CancellationToken cancellationToken)
    {
        return ToActionResult(await _coupleService.GetPendingAdminDisconnectionRequestsAsync(cancellationToken));
    }

    [HttpPost("{requestId:guid}/decision")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CoupleDisconnectionRequestResponse>>> Decide(
        Guid requestId,
        [FromBody] ReviewCoupleDisconnectionRequestByAdmin request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return UnauthorizedFailure<CoupleDisconnectionRequestResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.ReviewDisconnectionRequestByAdminAsync(adminUserId, requestId, request, cancellationToken));
    }
}
