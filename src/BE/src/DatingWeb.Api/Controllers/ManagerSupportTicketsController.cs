using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.SupportTickets;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.SupportTickets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageSupportTickets)]
[Route("api/manager/support-tickets")]
public sealed class ManagerSupportTicketsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly ISupportTicketService _supportTicketService;

    public ManagerSupportTicketsController(
        ICurrentUserService currentUserService,
        ISupportTicketService supportTicketService)
    {
        _currentUserService = currentUserService;
        _supportTicketService = supportTicketService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<SupportTicketSummaryResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<SupportTicketSummaryResponse>>>> List(
        [FromQuery] SupportTicketQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<SupportTicketSummaryResponse>>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.ListForManagerAsync(userId, query, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SupportTicketDetailResponse>>> GetDetail(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.GetDetailForManagerAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/assign")]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<SupportTicketDetailResponse>>> Assign(
        Guid id,
        [FromBody] AssignSupportTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.AssignAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/messages")]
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

        var result = await _supportTicketService.ReplyByManagerAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPatch("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SupportTicketDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<SupportTicketDetailResponse>>> Update(
        Guid id,
        [FromBody] UpdateSupportTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<SupportTicketDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _supportTicketService.UpdateByManagerAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }
}
