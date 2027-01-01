using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.CoupleInvitations;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]
[Route("api/couple-invitations")]
public sealed class CoupleInvitationsController : ApiControllerBase
{
    public const string CoupleInvitationsRateLimitPolicy = RateLimitingPolicies.CoupleInvitations;

    private readonly ICurrentUserService _currentUserService;
    private readonly ICoupleInvitationService _coupleInvitationService;

    public CoupleInvitationsController(
        ICurrentUserService currentUserService,
        ICoupleInvitationService coupleInvitationService)
    {
        _currentUserService = currentUserService;
        _coupleInvitationService = coupleInvitationService;
    }

    [EnableRateLimiting(CoupleInvitationsRateLimitPolicy)]
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<CoupleInvitationSummaryResponse>>> Send(
        [FromBody] SendCoupleInvitationRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleInvitationSummaryResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleInvitationService.SendAsync(userId, request, cancellationToken));
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleInvitationSummaryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleInvitationSummaryResponse>>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<PagedResult<CoupleInvitationSummaryResponse>>>> List(
        [FromQuery] CoupleInvitationQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<CoupleInvitationSummaryResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleInvitationService.ListAsync(userId, query, cancellationToken));
    }

    [HttpPost("{id:guid}/accept")]
    [ProducesResponseType(typeof(ApiResponse<CoupleSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleSummaryResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<CoupleSummaryResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CoupleSummaryResponse>>> Accept(
        Guid id,
        [FromBody] AcceptCoupleInvitationRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleSummaryResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleInvitationService.AcceptAsync(userId, id, request, cancellationToken));
    }

    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CoupleInvitationSummaryResponse>>> Reject(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleInvitationSummaryResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleInvitationService.RejectAsync(userId, id, cancellationToken));
    }

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<CoupleInvitationSummaryResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CoupleInvitationSummaryResponse>>> Cancel(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleInvitationSummaryResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleInvitationService.CancelAsync(userId, id, cancellationToken));
    }
}
