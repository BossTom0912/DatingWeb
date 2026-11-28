using DatingWeb.Api.Controllers;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.Dashboard;
using DatingWeb.Application.Files;
using DatingWeb.Application.Notifications;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Dashboard;
using DatingWeb.Contracts.Notifications;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Dashboard;
using DatingWeb.Infrastructure.Notifications;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class DashboardAndNotificationUnitTests
{
    private static DatingWebDbContext CreateInMemoryDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private sealed class StubCurrentUserService(Guid? userId) : ICurrentUserService
    {
        public bool IsAuthenticated => userId.HasValue;
        public Guid? UserId => userId;
        public string? Email => null;
        public string? UserName => null;
        public IReadOnlyCollection<string> Roles => Array.Empty<string>();
        public IReadOnlyCollection<string> Permissions => Array.Empty<string>();
    }

    private static (User userA, User userB) SeedTwoUsers(DatingWebDbContext db, DateTime now)
    {
        var userA = User.Create("a@example.com", "A@EXAMPLE.COM", "usera", "USERA", "hash", now);
        var userB = User.Create("b@example.com", "B@EXAMPLE.COM", "userb", "USERB", "hash", now);
        var profileA = UserProfile.Create(userA.Id, "Alice", "AURA-AAAA", now);
        var profileB = UserProfile.Create(userB.Id, "Bob", "AURA-BBBB", now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(profileA, profileB);
        return (userA, userB);
    }

    private static Couple SeedActiveCouple(
        DatingWebDbContext db,
        Guid userA,
        Guid userB,
        DateOnly relationshipStartDate,
        DateTime now)
    {
        var couple = Couple.Create(relationshipStartDate, now);
        var memberA = CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, now);
        var memberB = CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(memberA, memberB);
        return couple;
    }

    private static DashboardService CreateDashboardService(
        DatingWebDbContext db,
        TimeProvider timeProvider,
        DashboardOptions? options = null)
    {
        return new DashboardService(
            db,
            DaysTogetherCalculator.Instance,
            Options.Create(options ?? new DashboardOptions()),
            timeProvider);
    }

    private static NotificationService CreateNotificationService(
        DatingWebDbContext db,
        TimeProvider timeProvider)
    {
        return new NotificationService(
            db,
            new AuditWriter(db, timeProvider),
            new DbExceptionMapper(),
            new PagingOptions(),
            timeProvider);
    }

    [Fact]
    public void DaysTogetherCalculator_HandlesSameDayNextUtcDayAndFutureStartDate()
    {
        var startDate = new DateOnly(2026, 11, 28);

        var sameDayBeforeMidnight = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 23, 59, 59, TimeSpan.Zero));
        Assert.Equal(1, DaysTogetherCalculator.Calculate(startDate, sameDayBeforeMidnight));

        sameDayBeforeMidnight.Advance(TimeSpan.FromSeconds(2)); // 2026-11-29 00:00:01Z
        Assert.Equal(2, DaysTogetherCalculator.Calculate(startDate, sameDayBeforeMidnight));

        var beforeStart = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, DaysTogetherCalculator.Calculate(startDate, beforeStart));
    }

    [Fact]
    public async Task GetDashboard_NoActiveCouple_ReturnsDefaultEmptyD08Contract()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var (userA, userB) = SeedTwoUsers(db, now);
        var oldCouple = Couple.Create(new DateOnly(2025, 1, 1), now.AddDays(-100));
        oldCouple.Disconnect(now.AddDays(-5));
        var oldMemberA = CoupleMember.Create(oldCouple.Id, userA.Id, CoupleMemberRole.Owner, now.AddDays(-100));
        oldMemberA.Leave(now.AddDays(-5));
        db.Couples.Add(oldCouple);
        db.CoupleMembers.Add(oldMemberA);
        db.Memories.Add(Memory.Create(oldCouple.Id, "Old mem", null, null, null, new DateOnly(2025, 5, 1), MemoryType.Visited, null, MemoryVisibility.CoupleOnly, userA.Id, now.AddDays(-20)));
        db.FoodItems.Add(FoodItem.Create(oldCouple.Id, "Old food", null, null, userA.Id, now.AddDays(-20)));
        db.DatePlans.Add(DatePlan.Create(oldCouple.Id, "Old plan", null, now.AddDays(1), null, null, null, null, DatePlanStatus.Planned, userA.Id, now.AddDays(-20)));
        db.PiggyBankGoals.Add(PiggyBankGoal.Create(oldCouple.Id, "Old goal", 100m, "VND", null, userA.Id, now.AddDays(-20)));
        db.CoupleMilestones.Add(CoupleMilestone.Create(oldCouple.Id, "Old milestone", new DateOnly(2026, 12, 5), null, now.AddDays(-20)));
        await db.SaveChangesAsync();

        var service = CreateDashboardService(db, clock);
        var result = await service.GetDashboardAsync(userA.Id, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var data = result.Value!;
        Assert.False(data.HasActiveCouple);
        Assert.Null(data.Couple);
        Assert.Null(data.Partner);
        Assert.Equal(0, data.DaysTogether);
        Assert.Equal(0, data.Summaries.MemoriesCount);
        Assert.Equal(0, data.Summaries.DatePlansCount);
        Assert.Equal(0, data.Summaries.FoodItemsCount);
        Assert.Equal(0, data.Summaries.ActivePiggyGoalsCount);
        Assert.Empty(data.UpcomingMilestones);
    }

    [Fact]
    public async Task GetDashboard_ActiveCoupleCounts_IsolatesPrivateSoftDeletedArchivedInactiveAndOldCouple()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 23, 50, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var (userA, userB) = SeedTwoUsers(db, now);
        var userC = User.Create("c@example.com", "C@EXAMPLE.COM", "userc", "USERC", "hash", now);
        db.Users.Add(userC);

        // Old disconnected couple between A & C
        var oldCouple = Couple.Create(new DateOnly(2024, 1, 1), now.AddYears(-1));
        oldCouple.Disconnect(now.AddMonths(-2));
        var oldMemberA = CoupleMember.Create(oldCouple.Id, userA.Id, CoupleMemberRole.Owner, now.AddYears(-1));
        oldMemberA.Leave(now.AddMonths(-2));
        db.Couples.Add(oldCouple);
        db.CoupleMembers.Add(oldMemberA);
        db.Memories.Add(Memory.Create(oldCouple.Id, "Old A", null, null, null, new DateOnly(2024, 2, 1), MemoryType.Visited, null, MemoryVisibility.CoupleOnly, userA.Id, now));

        // Active couple A & B started 2026-11-28 (same UTC day => daysTogether = 1)
        var activeCouple = SeedActiveCouple(db, userA.Id, userB.Id, new DateOnly(2026, 11, 28), now);

        // Partner B avatar file
        var avatarFile = UploadedFile.Create(
            Guid.NewGuid(),
            userB.Id,
            "avatar.png",
            "b.png",
            "image/png",
            123,
            "Local",
            "avatars/b.png",
            (byte)FilePurpose.Avatar,
            "sha",
            null,
            now);
        db.Files.Add(avatarFile);
        var profileB = db.UserProfiles.Local.Single(p => p.UserId == userB.Id);
        profileB.UpdateProfile("Bobby", null, null, avatarFile.Id, null, now);

        // Memories:
        var mShared = Memory.Create(activeCouple.Id, "Shared", null, null, null, new DateOnly(2026, 11, 28), MemoryType.Visited, null, MemoryVisibility.CoupleOnly, userB.Id, now);
        var mPrivateA = Memory.Create(activeCouple.Id, "Private A", null, null, null, new DateOnly(2026, 11, 28), MemoryType.Wishlist, null, MemoryVisibility.Private, userA.Id, now);
        var mPrivateB = Memory.Create(activeCouple.Id, "Private B", null, null, null, new DateOnly(2026, 11, 28), MemoryType.Wishlist, null, MemoryVisibility.Private, userB.Id, now);
        var mDeleted = Memory.Create(activeCouple.Id, "Deleted", null, null, null, new DateOnly(2026, 11, 28), MemoryType.Wishlist, null, MemoryVisibility.CoupleOnly, userA.Id, now);
        mDeleted.SoftDelete(userA.Id, now);
        db.Memories.AddRange(mShared, mPrivateA, mPrivateB, mDeleted);

        // DatePlans: Draft counted; Archived excluded
        var pDraft = DatePlan.Create(activeCouple.Id, "Draft", null, now.AddDays(3), null, null, null, null, DatePlanStatus.Draft, userA.Id, now);
        var pArchived = DatePlan.Create(activeCouple.Id, "Archived", null, now.AddDays(4), null, null, null, null, DatePlanStatus.Planned, userB.Id, now);
        pArchived.TransitionStatus(DatePlanStatus.Archived, userB.Id, now);
        db.DatePlans.AddRange(pDraft, pArchived);

        // FoodItems: 1 active counted, 1 inactive excluded, 1 deleted excluded
        var fActive = FoodItem.Create(activeCouple.Id, "Pho", null, null, userA.Id, now);
        var fInactive = FoodItem.Create(activeCouple.Id, "Bun Cha", null, null, userA.Id, now);
        fInactive.Update("Bun Cha", null, null, false, now);
        var fDeleted = FoodItem.Create(activeCouple.Id, "Pizza", null, null, userA.Id, now);
        fDeleted.SoftDelete(now);
        db.FoodItems.AddRange(fActive, fInactive, fDeleted);

        // PiggyBankGoals: 1 Active counted, 1 Completed excluded, 1 Archived excluded
        var gActive = PiggyBankGoal.Create(activeCouple.Id, "Trip", 1000m, "VND", null, userA.Id, now);
        var gCompleted = PiggyBankGoal.Create(activeCouple.Id, "Done", 100m, "VND", null, userA.Id, now);
        gCompleted.ApplyTransaction(100m, false, false, now);
        var gArchived = PiggyBankGoal.Create(activeCouple.Id, "Old", 100m, "VND", null, userA.Id, now);
        gArchived.Archive(now);
        db.PiggyBankGoals.AddRange(gActive, gCompleted, gArchived);

        await db.SaveChangesAsync();

        var service = CreateDashboardService(db, clock);

        // Alice sees Shared + Private A (2 memories), 1 date plan, 1 food, 1 active piggy
        var aliceRes = await service.GetDashboardAsync(userA.Id, CancellationToken.None);
        Assert.True(aliceRes.IsSuccess);
        var aliceData = aliceRes.Value!;
        Assert.True(aliceData.HasActiveCouple);
        Assert.Equal(activeCouple.Id, aliceData.Couple!.Id);
        Assert.Equal(1, aliceData.DaysTogether);
        Assert.Equal(userB.Id, aliceData.Partner!.UserId);
        Assert.Equal("Bobby", aliceData.Partner.DisplayName);
        Assert.Equal($"/api/files/{avatarFile.Id}/content", aliceData.Partner.AvatarUrl);
        Assert.Equal(2, aliceData.Summaries.MemoriesCount);
        Assert.Equal(1, aliceData.Summaries.DatePlansCount);
        Assert.Equal(1, aliceData.Summaries.FoodItemsCount);
        Assert.Equal(1, aliceData.Summaries.ActivePiggyGoalsCount);

        // Bob sees Shared + Private B (2 memories), NOT Private A
        var bobRes = await service.GetDashboardAsync(userB.Id, CancellationToken.None);
        Assert.True(bobRes.IsSuccess);
        Assert.Equal(2, bobRes.Value!.Summaries.MemoriesCount);
        Assert.Equal("Alice", bobRes.Value.Partner!.DisplayName);
        Assert.Null(bobRes.Value.Partner.AvatarUrl);

        // Advance past UTC midnight -> daysTogether becomes 2
        clock.Advance(TimeSpan.FromMinutes(15));
        var aliceNextDay = await service.GetDashboardAsync(userA.Id, CancellationToken.None);
        Assert.Equal(2, aliceNextDay.Value!.DaysTogether);
        Assert.Equal(2, aliceNextDay.Value.Couple!.DaysTogether);
    }

    [Fact]
    public async Task GetDashboard_UpcomingMilestones_FiltersWindowCompletedPastAndCapsAtMaxSorted()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);

        var (userA, userB) = SeedTwoUsers(db, now);
        var couple = SeedActiveCouple(db, userA.Id, userB.Id, new DateOnly(2026, 1, 1), now);

        var past = CoupleMilestone.Create(couple.Id, "Past", today.AddDays(-1), null, now);
        var completed = CoupleMilestone.Create(couple.Id, "Completed", today.AddDays(5), null, now);
        completed.MarkCompleted(now);
        var outside = CoupleMilestone.Create(couple.Id, "Outside 91d", today.AddDays(91), null, now);

        var d0 = CoupleMilestone.Create(couple.Id, "Today", today, null, now);
        var d10 = CoupleMilestone.Create(couple.Id, "Day 10", today.AddDays(10), null, now);
        var d20A = CoupleMilestone.Create(couple.Id, "Day 20 A", today.AddDays(20), null, now);
        var d20B = CoupleMilestone.Create(couple.Id, "Day 20 B", today.AddDays(20), null, now);
        var d45 = CoupleMilestone.Create(couple.Id, "Day 45", today.AddDays(45), null, now);
        var d90 = CoupleMilestone.Create(couple.Id, "Day 90 Boundary", today.AddDays(90), null, now);

        db.CoupleMilestones.AddRange(past, completed, outside, d90, d20B, d0, d45, d20A, d10);
        await db.SaveChangesAsync();

        var service = CreateDashboardService(db, clock);
        var result = await service.GetDashboardAsync(userA.Id, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var milestones = result.Value!.UpcomingMilestones;
        Assert.Equal(5, milestones.Count);
        Assert.Equal(d0.Id, milestones[0].Id);
        Assert.Equal(0, milestones[0].DaysUntil);
        Assert.Equal(d10.Id, milestones[1].Id);

        var expectedDay20 = new[] { d20A, d20B }.OrderBy(m => m.Id).Select(m => m.Id).ToArray();
        Assert.Equal(expectedDay20[0], milestones[2].Id);
        Assert.Equal(expectedDay20[1], milestones[3].Id);
        Assert.Equal(d45.Id, milestones[4].Id);

        // Verify 90-day boundary is inclusive when max cap allows all remaining milestones
        var highCapService = CreateDashboardService(db, clock, new DashboardOptions
        {
            UpcomingMilestoneWindowDays = 90,
            MaxUpcomingMilestones = 10
        });
        var highCapResult = await highCapService.GetDashboardAsync(userA.Id, CancellationToken.None);
        Assert.Equal(6, highCapResult.Value!.UpcomingMilestones.Count);
        Assert.Contains(highCapResult.Value.UpcomingMilestones, m => m.Id == d90.Id && m.DaysUntil == 90);
        Assert.DoesNotContain(highCapResult.Value.UpcomingMilestones, m => m.Id == outside.Id);
    }

    [Fact]
    public async Task Notifications_List_FiltersPaginationSortingAndIsolation()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (userA, userB) = SeedTwoUsers(db, now);

        var n1 = Notification.Create(userA.Id, 1, "A1", "M1", null, Guid.NewGuid(), now.AddMinutes(-30));
        var n2 = Notification.Create(userA.Id, 1, "A2", "M2", null, Guid.NewGuid(), now.AddMinutes(-20));
        n2.MarkAsRead(now.AddMinutes(-15));
        var n3 = Notification.Create(userA.Id, 1, "A3", "M3", null, Guid.NewGuid(), now.AddMinutes(-10));
        var nOther = Notification.Create(userB.Id, 1, "B1", "MB", null, Guid.NewGuid(), now.AddMinutes(-5));

        db.Notifications.AddRange(n1, n2, n3, nOther);
        await db.SaveChangesAsync();

        var service = CreateNotificationService(db, clock);

        var badPage = await service.ListAsync(userA.Id, new NotificationQuery { PageNumber = 0, PageSize = 20 }, CancellationToken.None);
        Assert.Equal(ApplicationResultStatus.ValidationError, badPage.Status);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, badPage.Error!.Code);

        var badSize = await service.ListAsync(userA.Id, new NotificationQuery { PageNumber = 1, PageSize = 101 }, CancellationToken.None);
        Assert.Equal(ApplicationResultStatus.ValidationError, badSize.Status);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, badSize.Error!.Code);

        var allPage1 = await service.ListAsync(userA.Id, new NotificationQuery { PageNumber = 1, PageSize = 2 }, CancellationToken.None);
        Assert.True(allPage1.IsSuccess);
        Assert.Equal(3, allPage1.Value!.TotalItems);
        Assert.Equal(2, allPage1.Value.TotalPages);
        Assert.True(allPage1.Value.HasNextPage);
        Assert.Equal(new[] { n3.Id, n2.Id }, allPage1.Value.Items.Select(i => i.Id).ToArray());

        var unreadOnly = await service.ListAsync(userA.Id, new NotificationQuery { IsRead = false }, CancellationToken.None);
        Assert.True(unreadOnly.IsSuccess);
        Assert.Equal(2, unreadOnly.Value!.TotalItems);
        Assert.Equal(new[] { n3.Id, n1.Id }, unreadOnly.Value.Items.Select(i => i.Id).ToArray());

        var readOnly = await service.ListAsync(userA.Id, new NotificationQuery { IsRead = true }, CancellationToken.None);
        Assert.True(readOnly.IsSuccess);
        Assert.Equal(1, readOnly.Value!.TotalItems);
        Assert.Equal(n2.Id, readOnly.Value.Items.Single().Id);
        Assert.True(readOnly.Value.Items.Single().IsRead);
    }

    [Fact]
    public async Task Notifications_MarkAsRead_EnforcesOwnershipAndPreservesInitialReadAt()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
        var (userA, userB) = SeedTwoUsers(db, clock.GetUtcNow().UtcDateTime);

        var notification = Notification.Create(userA.Id, 1, "Invite", "Msg", null, Guid.NewGuid(), clock.GetUtcNow().UtcDateTime);
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();

        var service = CreateNotificationService(db, clock);

        var notFound = await service.MarkAsReadAsync(userA.Id, Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(ApplicationResultStatus.NotFound, notFound.Status);
        Assert.Equal(ErrorCodes.NotificationNotFound, notFound.Error!.Code);

        var notOwner = await service.MarkAsReadAsync(userB.Id, notification.Id, CancellationToken.None);
        Assert.Equal(ApplicationResultStatus.Forbidden, notOwner.Status);
        Assert.Equal(ErrorCodes.NotificationNotOwner, notOwner.Error!.Code);

        var firstReadTime = clock.GetUtcNow().UtcDateTime;
        var firstRead = await service.MarkAsReadAsync(userA.Id, notification.Id, CancellationToken.None);
        Assert.True(firstRead.IsSuccess);
        Assert.True(firstRead.Value!.IsRead);
        Assert.Equal(firstReadTime, firstRead.Value.ReadAt);

        clock.Advance(TimeSpan.FromHours(2));
        var secondRead = await service.MarkAsReadAsync(userA.Id, notification.Id, CancellationToken.None);
        Assert.True(secondRead.IsSuccess);
        Assert.Equal(firstReadTime, secondRead.Value!.ReadAt);
    }

    [Fact]
    public async Task Notifications_MarkAllAsRead_OnlyMarksExistingOwnUnreadBeforeSnapshot()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (userA, userB) = SeedTwoUsers(db, now);

        var n1Unread = Notification.Create(userA.Id, 1, "N1", "M1", null, Guid.NewGuid(), now.AddMinutes(-10));
        var n2AlreadyRead = Notification.Create(userA.Id, 1, "N2", "M2", null, Guid.NewGuid(), now.AddMinutes(-20));
        var earlierReadAt = now.AddMinutes(-5);
        n2AlreadyRead.MarkAsRead(earlierReadAt);
        var n3Future = Notification.Create(userA.Id, 1, "N3", "M3", null, Guid.NewGuid(), now.AddSeconds(1));
        var nOtherUser = Notification.Create(userB.Id, 1, "NB", "MB", null, Guid.NewGuid(), now.AddMinutes(-10));

        db.Notifications.AddRange(n1Unread, n2AlreadyRead, n3Future, nOtherUser);
        await db.SaveChangesAsync();

        var service = CreateNotificationService(db, clock);
        var result = await service.MarkAllAsReadAsync(userA.Id, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.UpdatedCount);
        Assert.Equal(now, (await db.Notifications.FindAsync(n1Unread.Id))!.ReadAt);
        Assert.Equal(earlierReadAt, (await db.Notifications.FindAsync(n2AlreadyRead.Id))!.ReadAt);
        Assert.Null((await db.Notifications.FindAsync(n3Future.Id))!.ReadAt);
        Assert.Null((await db.Notifications.FindAsync(nOtherUser.Id))!.ReadAt);
    }

    [Fact]
    public async Task Notifications_SettingsUpdate_ValidatesRequiredFlagsAndWritesAudit()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
        var (userA, _) = SeedTwoUsers(db, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();

        var service = CreateNotificationService(db, clock);

        var initialGet = await service.GetSettingsAsync(userA.Id, CancellationToken.None);
        Assert.True(initialGet.IsSuccess);
        Assert.True(initialGet.Value!.EnableCoupleInvitations);
        Assert.Null(initialGet.Value.ReminderTime);

        var invalid = await service.UpdateSettingsAsync(
            userA.Id,
            new UpdateNotificationSettingsRequest(null, true, true, true, true, null),
            CancellationToken.None);
        Assert.Equal(ApplicationResultStatus.ValidationError, invalid.Status);
        Assert.Equal(ErrorCodes.ValidationRequired, invalid.Error!.Code);

        var updated = await service.UpdateSettingsAsync(
            userA.Id,
            new UpdateNotificationSettingsRequest(false, true, false, true, false, new TimeOnly(9, 30, 0)),
            CancellationToken.None);
        Assert.True(updated.IsSuccess);
        Assert.False(updated.Value!.EnableCoupleInvitations);
        Assert.Equal(new TimeOnly(9, 30, 0), updated.Value.ReminderTime);
        Assert.Equal(1, await db.AuditLogs.CountAsync());
    }

    [Fact]
    public async Task Controllers_ReturnUnauthorized_WhenUserIdIsMissing()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider();
        var dashCtrl = new DashboardController(new StubCurrentUserService(null), CreateDashboardService(db, clock));
        var notifCtrl = new NotificationsController(new StubCurrentUserService(null), CreateNotificationService(db, clock));

        var dashResp = await dashCtrl.Get(CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(dashResp.Result);

        var listResp = await notifCtrl.List(new NotificationQuery(), CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(listResp.Result);

        var readResp = await notifCtrl.MarkAsRead(Guid.NewGuid(), CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(readResp.Result);

        var readAllResp = await notifCtrl.MarkAllAsRead(CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(readAllResp.Result);
    }

    [Fact]
    public async Task DashboardAndCurrentCouple_ShareExactUtcDaysTogetherAcrossMidnight()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 23, 59, 59, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (userA, userB) = SeedTwoUsers(db, now);
        SeedActiveCouple(db, userA.Id, userB.Id, new DateOnly(2026, 11, 28), now);
        await db.SaveChangesAsync();

        var dashboardService = CreateDashboardService(db, clock);
        var coupleService = new CoupleService(
            db,
            Options.Create(new CoupleDisconnectionOptions()),
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            new TransactionLockHelper(db));

        var dashBefore = await dashboardService.GetDashboardAsync(userA.Id, CancellationToken.None);
        var currentBefore = await coupleService.GetCurrentAsync(userA.Id, CancellationToken.None);
        Assert.Equal(1, dashBefore.Value!.DaysTogether);
        Assert.Equal(currentBefore.Value!.DaysTogether, dashBefore.Value.DaysTogether);

        clock.Advance(TimeSpan.FromSeconds(2)); // 2026-11-29 00:00:01Z

        var dashAfter = await dashboardService.GetDashboardAsync(userA.Id, CancellationToken.None);
        var currentAfter = await coupleService.GetCurrentAsync(userA.Id, CancellationToken.None);
        Assert.Equal(2, dashAfter.Value!.DaysTogether);
        Assert.Equal(currentAfter.Value!.DaysTogether, dashAfter.Value.DaysTogether);
    }
}
