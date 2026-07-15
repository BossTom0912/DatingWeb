using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Couples;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]
[Route("api/couples")]
public sealed class CouplesController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly ICoupleService _coupleService;

    public CouplesController(
        ICurrentUserService currentUserService,
        ICoupleService coupleService)
    {
        _currentUserService = currentUserService;
        _coupleService = coupleService;
    }

    [HttpGet("current")]
    [ProducesResponseType(typeof(ApiResponse<CurrentCoupleResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CurrentCoupleResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<CurrentCoupleResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CurrentCoupleResponse>>> GetCurrent(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CurrentCoupleResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.GetCurrentAsync(userId, cancellationToken));
    }

    [HttpGet("current/disconnection-request")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<CoupleDisconnectionRequestResponse>>> GetCurrentDisconnectionRequest(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleDisconnectionRequestResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.GetCurrentDisconnectionRequestAsync(userId, cancellationToken));
    }

    [HttpPost("current/disconnection-requests")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CoupleDisconnectionRequestResponse>>> CreateDisconnectionRequest(
        [FromBody] CreateCoupleDisconnectionRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleDisconnectionRequestResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.CreateDisconnectionRequestAsync(userId, request, cancellationToken));
    }

    [HttpPost("current/disconnection-requests/{requestId:guid}/respond")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CoupleDisconnectionRequestResponse>>> RespondToDisconnectionRequest(
        Guid requestId,
        [FromBody] RespondToCoupleDisconnectionRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleDisconnectionRequestResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.RespondToDisconnectionRequestAsync(userId, requestId, request, cancellationToken));
    }

    [HttpPost("current/disconnection-requests/{requestId:guid}/escalate")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CoupleDisconnectionRequestResponse>>> EscalateDisconnectionRequest(
        Guid requestId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleDisconnectionRequestResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.EscalateDisconnectionRequestAsync(userId, requestId, cancellationToken));
    }
}
