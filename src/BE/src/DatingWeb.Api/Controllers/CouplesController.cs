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

    [HttpGet("history")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleHistorySummaryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleHistorySummaryResponse>>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<PagedResult<CoupleHistorySummaryResponse>>>> GetHistory(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<CoupleHistorySummaryResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.GetHistoryAsync(userId, pageNumber, pageSize, cancellationToken));
    }

    [HttpGet("{coupleId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CoupleDetailResponse>>> GetById(
        Guid coupleId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.GetByIdAsync(userId, coupleId, cancellationToken));
    }

    [HttpGet("{coupleId:guid}/disconnection-requests")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleDisconnectionRequestResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleDisconnectionRequestResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CoupleDisconnectionRequestResponse>>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<PagedResult<CoupleDisconnectionRequestResponse>>>> GetDisconnectionRequests(
        Guid coupleId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<CoupleDisconnectionRequestResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.GetDisconnectionRequestsAsync(userId, coupleId, pageNumber, pageSize, cancellationToken));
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

    [HttpPost("current/disconnection-requests/{requestId:guid}/withdraw")]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<CoupleDisconnectionRequestResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CoupleDisconnectionRequestResponse>>> WithdrawDisconnectionRequest(
        Guid requestId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleDisconnectionRequestResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.WithdrawDisconnectionRequestAsync(userId, requestId, cancellationToken));
    }

    [HttpPost("current/hero-background")]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<CoupleHeroBackgroundStateResponse>>> SetHeroBackground(
        [FromBody] SetCoupleHeroBackgroundRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleHeroBackgroundStateResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.SetHeroBackgroundAsync(userId, request, cancellationToken));
    }

    [HttpPost("current/hero-background/sync-requests/{requestId:guid}/respond")]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CoupleHeroBackgroundStateResponse>>> RespondToHeroBackgroundSync(
        Guid requestId,
        [FromBody] RespondCoupleHeroBackgroundSyncRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleHeroBackgroundStateResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.RespondToHeroBackgroundSyncAsync(userId, requestId, request, cancellationToken));
    }

    [HttpDelete("current/hero-background")]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CoupleHeroBackgroundStateResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<CoupleHeroBackgroundStateResponse>>> ClearHeroBackground(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CoupleHeroBackgroundStateResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.ClearHeroBackgroundAsync(userId, cancellationToken));
    }
}
