using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Notifications;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanReadOwnNotifications)]
[Route("api/notifications")]
public sealed class NotificationsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly INotificationService _notificationService;

    public NotificationsController(
        ICurrentUserService currentUserService,
        INotificationService notificationService)
    {
        _currentUserService = currentUserService;
        _notificationService = notificationService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<NotificationResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<NotificationResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<NotificationResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<NotificationResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationResponse>>>> List(
        [FromQuery] NotificationQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<NotificationResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _notificationService.ListAsync(userId, query, cancellationToken));
    }

    [HttpPost("{id:guid}/read")]
    [ProducesResponseType(typeof(ApiResponse<NotificationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<NotificationResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<NotificationResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<NotificationResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<NotificationResponse>>> MarkAsRead(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<NotificationResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _notificationService.MarkAsReadAsync(userId, id, cancellationToken));
    }

    [HttpPost("read-all")]
    [ProducesResponseType(typeof(ApiResponse<MarkAllNotificationsReadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<MarkAllNotificationsReadResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<MarkAllNotificationsReadResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<MarkAllNotificationsReadResponse>>> MarkAllAsRead(
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<MarkAllNotificationsReadResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _notificationService.MarkAllAsReadAsync(userId, cancellationToken));
    }
}
