namespace DatingWeb.Application.Common;

/// <summary>
/// Event type names pushed over the real-time couple sync channel.
/// </summary>
public static class RealtimeCoupleEvents
{
    public const string CoupleStateChanged = "CoupleStateChanged";
    public const string InvitationChanged = "InvitationChanged";
    public const string DisconnectionChanged = "DisconnectionChanged";
    public const string NotificationChanged = "NotificationChanged";
    public const string HeroBackgroundChanged = "HeroBackgroundChanged";
    public const string DatePlanChanged = "DatePlanChanged";
    public const string PiggyBankChanged = "PiggyBankChanged";
    public const string SessionRevoked = "SessionRevoked";
    public const string ReportUpdated = "ReportUpdated";
    public const string SupportTicketUpdated = "SupportTicketUpdated";
    public const string ContentModerated = "ContentModerated";
    public const string AdminQueueChanged = "AdminQueueChanged";
}

/// <summary>
/// Pushes lightweight real-time sync signals to connected users after database transactions commit.
/// </summary>
public interface IRealtimeCoupleNotifier
{
    Task NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Helper extensions for dispatching multiple real-time event signals without duplicating null guards.
/// </summary>
public static class RealtimeCoupleNotifierExtensions
{
    public static async Task NotifyEventsAsync(
        this IRealtimeCoupleNotifier? notifier,
        IEnumerable<Guid> userIds,
        IReadOnlyCollection<string> eventTypes,
        object? payload = null,
        CancellationToken cancellationToken = default)
    {
        if (notifier is null || eventTypes.Count == 0)
        {
            return;
        }

        var targets = userIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        foreach (var eventType in eventTypes)
        {
            await notifier.NotifyUsersAsync(targets, eventType, payload, cancellationToken);
        }
    }
}
