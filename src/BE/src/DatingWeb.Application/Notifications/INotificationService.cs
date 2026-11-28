using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Notifications;

namespace DatingWeb.Application.Notifications;

public interface INotificationService
{
    Task<ApplicationResult<PagedResult<NotificationResponse>>> ListAsync(
        Guid userId,
        NotificationQuery query,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationResponse>> MarkAsReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<MarkAllNotificationsReadResponse>> MarkAllAsReadAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationSettingsResponse>> GetSettingsAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationSettingsResponse>> UpdateSettingsAsync(
        Guid userId,
        UpdateNotificationSettingsRequest request,
        CancellationToken cancellationToken);
}
