using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.Notifications;

public sealed class NotificationQuery : PagedQuery
{
    public bool? IsRead { get; init; }
}

public sealed record NotificationResponse(
    Guid Id,
    byte Type,
    string Title,
    string Message,
    string? DataJson,
    Guid? EventId,
    bool IsRead,
    DateTime? ReadAt,
    DateTime CreatedAt);

public sealed record MarkAllNotificationsReadResponse(
    int UpdatedCount);

public sealed record NotificationSettingsResponse(
    bool EnableCoupleInvitations,
    bool EnableCoupleDisconnection,
    bool EnableAnniversaryReminder,
    bool EnableDatePlanReminder,
    bool EnablePiggyBankReminder,
    TimeOnly? ReminderTime,
    DateTime? UpdatedAt);

public sealed record UpdateNotificationSettingsRequest(
    bool? EnableCoupleInvitations,
    bool? EnableCoupleDisconnection,
    bool? EnableAnniversaryReminder,
    bool? EnableDatePlanReminder,
    bool? EnablePiggyBankReminder,
    TimeOnly? ReminderTime = null);
