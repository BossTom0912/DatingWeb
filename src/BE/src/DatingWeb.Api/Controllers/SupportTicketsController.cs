using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.SupportTickets;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.SupportTickets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanCreateSupportTicket)]
[Route("api/support-tickets")]
public sealed class SupportTicketsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly ISupportTicketService _supportTicketService;

    public SupportTicketsController(ICurrentUserService currentUserService, ISupportTicketService supportTicketService)
    {
        _currentUserService = currentUserService;
        _supportTicketService = supportTicketService;
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<SupportTicketDetailResponse>>> Create(
        [FromBody] CreateSupportTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.CreateAsync(userId, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("my")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<SupportTicketSummaryResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<SupportTicketSummaryResponse>>>> ListMy(
        [FromQuery] SupportTicketQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<SupportTicketSummaryResponse>>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.ListMyAsync(userId, query, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("my/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SupportTicketDetailResponse>>> GetMyById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.GetMyByIdAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("my/{id:guid}/messages")]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketMessageResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketMessageResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<SupportTicketMessageResponse>>> Reply(
        Guid id,
        [FromBody] ReplySupportTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketMessageResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.ReplyByUserAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("my/{id:guid}/close")]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SupportTicketDetailResponse>>> Close(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.CloseByUserAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }
}
