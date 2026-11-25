namespace DatingWeb.Application.Common;

public static class NotificationEventNames
{
    public const string InvitationSent = "Invitation.Sent";
    public const string InvitationCancelled = "Invitation.Cancelled";
    public const string InvitationAccepted = "Invitation.Accepted";
    public const string InvitationRejected = "Invitation.Rejected";
    public const string InvitationExpired = "Invitation.Expired";
    public const string DisconnectRequested = "Disconnect.Requested";
    public const string DisconnectEscalated = "Disconnect.Escalated";
    public const string DisconnectWithdrawn = "Disconnect.Withdrawn";
    public const string DisconnectPartnerResponded = "Disconnect.PartnerResponded";
    public const string DisconnectAdminDecided = "Disconnect.AdminDecided";
    public const string DisconnectExpired = "Disconnect.Expired";
}

public sealed record NotificationDispatchItem(
    Guid RecipientUserId,
    byte Type,
    string Title,
    string Message,
    string? DataJson = null);

public interface INotificationWriter
{
    Task StageEventNotificationsAsync(
        Guid eventId,
        string eventName,
        IReadOnlyCollection<NotificationDispatchItem> items,
        CancellationToken cancellationToken = default);

    void StageSingle(
        Guid recipientUserId,
        byte type,
        string title,
        string message,
        string? dataJson = null,
        Guid? eventId = null);
}
