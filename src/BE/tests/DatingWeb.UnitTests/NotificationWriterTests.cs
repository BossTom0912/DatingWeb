using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class NotificationWriterTests
{
    [Fact]
    public async Task StageEventNotifications_DeduplicatesRecipientsInBatch()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(StageEventNotifications_DeduplicatesRecipientsInBatch));
        var fakeClock = new FakeTimeProvider();
        var writer = new NotificationWriter(dbContext, fakeClock);

        var eventId = Guid.NewGuid();
        var recipientA = Guid.NewGuid();

        var items = new[]
        {
            new NotificationDispatchItem(recipientA, 1, "Notice 1", "Message 1"),
            new NotificationDispatchItem(recipientA, 1, "Notice 2", "Duplicate Message")
        };

        await writer.StageEventNotificationsAsync(eventId, NotificationEventNames.InvitationSent, items);

        Assert.Single(dbContext.Notifications.Local);
        var staged = dbContext.Notifications.Local.First();
        Assert.Equal(recipientA, staged.UserId);
        Assert.Equal(eventId, staged.EventId);
    }

    [Fact]
    public async Task StageEventNotifications_RespectsOptOutSettings()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(StageEventNotifications_RespectsOptOutSettings));
        var fakeClock = new FakeTimeProvider();
        var writer = new NotificationWriter(dbContext, fakeClock);

        var userOptOutInvite = Guid.NewGuid();
        var userOptOutDisconnect = Guid.NewGuid();
        var userNormal = Guid.NewGuid();

        var setting1 = NotificationSetting.Create(userOptOutInvite);
        setting1.UpdateSettings(
            enableCoupleInvitations: false,
            enableCoupleDisconnection: true,
            enableAnniversaryReminder: true,
            enableDatePlanReminder: true,
            enablePiggyBankReminder: true,
            null,
            DateTime.UtcNow);

        var setting2 = NotificationSetting.Create(userOptOutDisconnect);
        setting2.UpdateSettings(
            enableCoupleInvitations: true,
            enableCoupleDisconnection: false,
            enableAnniversaryReminder: true,
            enableDatePlanReminder: true,
            enablePiggyBankReminder: true,
            null,
            DateTime.UtcNow);

        dbContext.NotificationSettings.AddRange(setting1, setting2);
        await dbContext.SaveChangesAsync();

        // 1. Dispatch Invitation event to userOptOutInvite and userNormal
        var inviteEventId = Guid.NewGuid();
        await writer.StageEventNotificationsAsync(
            inviteEventId,
            NotificationEventNames.InvitationSent,
            new[]
            {
                new NotificationDispatchItem(userOptOutInvite, 1, "Invite", "Invite msg"),
                new NotificationDispatchItem(userNormal, 1, "Invite", "Invite msg")
            });

        // userOptOutInvite should be skipped! Only userNormal staged
        Assert.Single(dbContext.Notifications.Local.Where(n => n.EventId == inviteEventId));
        Assert.Equal(userNormal, dbContext.Notifications.Local.First(n => n.EventId == inviteEventId).UserId);

        // 2. Dispatch Disconnect event to userOptOutDisconnect and userNormal
        var disconnectEventId = Guid.NewGuid();
        await writer.StageEventNotificationsAsync(
            disconnectEventId,
            NotificationEventNames.DisconnectRequested,
            new[]
            {
                new NotificationDispatchItem(userOptOutDisconnect, 2, "Disconnect", "Disconnect msg"),
                new NotificationDispatchItem(userNormal, 2, "Disconnect", "Disconnect msg")
            });

        // userOptOutDisconnect should be skipped!
        Assert.Single(dbContext.Notifications.Local.Where(n => n.EventId == disconnectEventId));
        Assert.Equal(userNormal, dbContext.Notifications.Local.First(n => n.EventId == disconnectEventId).UserId);
    }
}
