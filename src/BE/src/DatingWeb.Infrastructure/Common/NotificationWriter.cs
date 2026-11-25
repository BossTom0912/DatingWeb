using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Common;

public sealed class NotificationWriter : INotificationWriter
{
    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public NotificationWriter(DatingWebDbContext dbContext, TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    public async Task StageEventNotificationsAsync(
        Guid eventId,
        string eventName,
        IReadOnlyCollection<NotificationDispatchItem> items,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0) return;

        // Deduplicate recipients within the incoming batch
        var distinctItems = items
            .GroupBy(item => item.RecipientUserId)
            .Select(group => group.First())
            .ToList();

        var recipientUserIds = distinctItems.Select(item => item.RecipientUserId).ToList();

        var settings = await _dbContext.NotificationSettings
            .Where(setting => recipientUserIds.Contains(setting.UserId))
            .ToDictionaryAsync(setting => setting.UserId, cancellationToken);

        var existingEventRecipients = await _dbContext.Notifications
            .Where(n => n.EventId == eventId && recipientUserIds.Contains(n.UserId))
            .Select(n => n.UserId)
            .ToListAsync(cancellationToken);

        var existingSet = new HashSet<Guid>(existingEventRecipients);
        foreach (var local in _dbContext.Notifications.Local.Where(n => n.EventId == eventId))
        {
            existingSet.Add(local.UserId);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var item in distinctItems)
        {
            if (existingSet.Contains(item.RecipientUserId))
            {
                continue; // Deduplicate: already notified for this event
            }

            // Check notification settings
            if (eventName.StartsWith("Invitation.", StringComparison.OrdinalIgnoreCase))
            {
                if (settings.TryGetValue(item.RecipientUserId, out var userSetting) && !userSetting.EnableCoupleInvitations)
                {
                    continue; // Recipient opted out of couple invitation notifications
                }
            }
            else if (eventName.StartsWith("Disconnect.", StringComparison.OrdinalIgnoreCase))
            {
                if (settings.TryGetValue(item.RecipientUserId, out var userSetting) && !userSetting.EnableCoupleDisconnection)
                {
                    continue; // Recipient opted out of couple disconnection notifications
                }
            }

            var notification = Notification.Create(
                item.RecipientUserId,
                item.Type,
                item.Title,
                item.Message,
                item.DataJson,
                eventId,
                now);

            _dbContext.Notifications.Add(notification);
            existingSet.Add(item.RecipientUserId);
        }
    }

    public void StageSingle(
        Guid recipientUserId,
        byte type,
        string title,
        string message,
        string? dataJson = null,
        Guid? eventId = null)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var notification = Notification.Create(
            recipientUserId,
            type,
            title,
            message,
            dataJson,
            eventId,
            now);

        _dbContext.Notifications.Add(notification);
    }
}
