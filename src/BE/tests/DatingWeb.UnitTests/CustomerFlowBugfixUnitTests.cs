using System.Net;
using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.CoupleInvitations;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.DatePlans;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.PiggyBank;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class CustomerFlowBugfixUnitTests
{
    private static DatingWebDbContext CreateDb(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeCoupleNotifier
    {
        public List<(IReadOnlyCollection<Guid> UserIds, string EventType, object? Payload)> Events { get; } = [];

        public Task NotifyUsersAsync(
            IEnumerable<Guid> userIds,
            string eventType,
            object? payload = null,
            CancellationToken cancellationToken = default)
        {
            Events.Add((userIds.ToArray(), eventType, payload));
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpFileStorageService : IFileStorageService
    {
        public Task<UploadedFileDto> UploadAsync(
            Stream contentStream,
            string originalFileName,
            string contentType,
            FilePurpose purpose,
            Guid ownerUserId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<FileDownloadResult?> GetContentAsync(
            Guid fileId,
            Guid currentUserId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ValidateFileOwnershipAndPurposeAsync(
            Guid fileId,
            FilePurpose expectedPurpose,
            Guid expectedOwnerUserId,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private static User CreateActiveUser(string email, string userName, DateTime now)
    {
        var user = User.Create(
            email,
            email.ToUpperInvariant(),
            userName,
            userName.ToUpperInvariant(),
            "hash",
            now);
        user.ConfirmEmail(now);
        return user;
    }

    private static async Task<(User UserA, User UserB, Couple Couple)> SeedActiveCoupleAsync(
        DatingWebDbContext db,
        DateOnly relationshipStartDate,
        DateTime now)
    {
        var userA = CreateActiveUser($"a_{Guid.NewGuid():N}@example.com", $"usera_{Guid.NewGuid():N}"[..16], now);
        var userB = CreateActiveUser($"b_{Guid.NewGuid():N}@example.com", $"userb_{Guid.NewGuid():N}"[..16], now);
        var profileA = UserProfile.Create(userA.Id, "Alice", $"AURA-{Guid.NewGuid():N}"[..11], now);
        var profileB = UserProfile.Create(userB.Id, "Bob", $"AURA-{Guid.NewGuid():N}"[..11], now);

        var couple = Couple.Create(relationshipStartDate, now);
        var memberA = CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now);
        var memberB = CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now);
        var setting = CoupleSetting.Create(couple.Id);

        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(profileA, profileB);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(memberA, memberB);
        db.CoupleSettings.Add(setting);
        await db.SaveChangesAsync();

        return (userA, userB, couple);
    }

    private static (DatePlanService DatePlanSvc, PiggyBankService PiggySvc) CreateDateAndPiggyServices(
        DatingWebDbContext db,
        FakeTimeProvider clock,
        PiggyBankOptions? piggyOptions = null)
    {
        var guard = new CoupleAccessGuard(db);
        var lockHelper = new TransactionLockHelper(db);
        var audit = new AuditWriter(db, clock);
        var mapper = new DbExceptionMapper();
        var paging = new PagingOptions();

        var piggyOpts = Options.Create(piggyOptions ?? new PiggyBankOptions());

        var dpSvc = new DatePlanService(
            db,
            guard,
            lockHelper,
            new NoOpFileStorageService(),
            audit,
            mapper,
            paging,
            Options.Create(new DatePlannerOptions { TimeZoneId = "Asia/Ho_Chi_Minh" }),
            clock,
            piggyBankOptions: piggyOpts);

        var piggySvc = new PiggyBankService(
            db,
            guard,
            lockHelper,
            new IdempotencyService(db, clock),
            audit,
            mapper,
            paging,
            piggyOpts,
            clock);

        return (dpSvc, piggySvc);
    }

    [Fact]
    public async Task CoupleInvitation_Send_ValidatesMessageAndActiveUsers_AndPersistsMessage()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var sender = CreateActiveUser("s@example.com", "sender_u", now);
        var activeReceiver = CreateActiveUser("r@example.com", "receiver_u", now);
        var lockedReceiver = CreateActiveUser("l@example.com", "locked_u", now);
        db.Entry(lockedReceiver).Property(u => u.Status).CurrentValue = UserStatus.Locked;
        var deletedReceiver = CreateActiveUser("d@example.com", "deleted_u", now);
        db.Entry(deletedReceiver).Property(u => u.IsDeleted).CurrentValue = true;

        db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
        db.Users.AddRange(sender, activeReceiver, lockedReceiver, deletedReceiver);
        db.UserProfiles.AddRange(
            UserProfile.Create(sender.Id, "Sender", "AURA-SEND01", now),
            UserProfile.Create(activeReceiver.Id, "Receiver", "AURA-RECV01", now),
            UserProfile.Create(lockedReceiver.Id, "Locked", "AURA-LOCK01", now),
            UserProfile.Create(deletedReceiver.Id, "Deleted", "AURA-DELE01", now));
        await db.SaveChangesAsync();

        var sut = new CoupleInvitationService(
            db,
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            new RecordingRealtimeNotifier());

        // Message > 200 trimmed chars -> 400 VALIDATION_MAX_LENGTH
        var tooLongMsg = await sut.SendAsync(
            sender.Id,
            new SendCoupleInvitationRequest("AURA-RECV01", new string('M', 201)),
            CancellationToken.None);
        Assert.False(tooLongMsg.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, tooLongMsg.Status);
        Assert.Equal(ErrorCodes.ValidationMaxLength, tooLongMsg.Error!.Code);

        // Locked or deleted receiver -> 404 PROFILE_AURA_ID_NOT_FOUND
        var lockedRes = await sut.SendAsync(sender.Id, new SendCoupleInvitationRequest("AURA-LOCK01", "Hi"), CancellationToken.None);
        Assert.Equal(ErrorCodes.ProfileAuraIdNotFound, lockedRes.Error!.Code);

        var deletedRes = await sut.SendAsync(sender.Id, new SendCoupleInvitationRequest("AURA-DELE01", "Hi"), CancellationToken.None);
        Assert.Equal(ErrorCodes.ProfileAuraIdNotFound, deletedRes.Error!.Code);

        // Valid message with whitespace padding is trimmed, persisted on entity, returned on DTO and Notification.DataJson
        var okRes = await sut.SendAsync(
            sender.Id,
            new SendCoupleInvitationRequest("AURA-RECV01", "   Be my partner!   "),
            CancellationToken.None);
        Assert.True(okRes.IsSuccess);
        Assert.Equal("Be my partner!", okRes.Value!.Message);

        var saved = await db.CoupleInvitations.SingleAsync(i => i.Id == okRes.Value.Id);
        Assert.Equal("Be my partner!", saved.Message);

        var notif = await db.Notifications.SingleAsync(n => n.UserId == activeReceiver.Id);
        Assert.NotNull(notif.DataJson);
        using var doc = JsonDocument.Parse(notif.DataJson!);
        Assert.Equal("Be my partner!", doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task CoupleInvitation_Accept_AutoCancelCompetingInvitation_NotifiesThirdPartySenderNotAcceptor()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var userA = CreateActiveUser("ua@example.com", "ua", now);
        var userB = CreateActiveUser("ub@example.com", "ub", now);
        var userC = CreateActiveUser("uc@example.com", "uc", now);
        var userD = CreateActiveUser("ud@example.com", "ud", now);
        db.Users.AddRange(userA, userB, userC, userD);
        db.UserProfiles.AddRange(
            UserProfile.Create(userA.Id, "Alice", "AURA-UA0001", now),
            UserProfile.Create(userB.Id, "Bob", "AURA-UB0001", now),
            UserProfile.Create(userC.Id, "Charlie", "AURA-UC0001", now),
            UserProfile.Create(userD.Id, "Diana", "AURA-UD0001", now));

        // userB -> userA (to be accepted by userA)
        var invBtoA = CoupleInvitation.Create(userB.Id, userA.Id, "AURA-UA0001", now.AddDays(7), now, "Pick me");
        // Competing incoming invitation userC -> userA (must notify waiting sender userC, NOT acceptor userA)
        var invCtoA = CoupleInvitation.Create(userC.Id, userA.Id, "AURA-UA0001", now.AddDays(7), now, "Or me");
        // Competing outgoing invitation userA -> userD (must notify waiting receiver userD, NOT acceptor userA)
        var invAtoD = CoupleInvitation.Create(userA.Id, userD.Id, "AURA-UD0001", now.AddDays(7), now, "Wait");
        db.CoupleInvitations.AddRange(invBtoA, invCtoA, invAtoD);
        await db.SaveChangesAsync();

        var notifier = new RecordingRealtimeNotifier();
        var sut = new CoupleInvitationService(
            db,
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            notifier);

        var acceptRes = await sut.AcceptAsync(
            userA.Id,
            invBtoA.Id,
            new AcceptCoupleInvitationRequest(new DateOnly(2026, 12, 5)),
            CancellationToken.None);
        Assert.True(acceptRes.IsSuccess);

        var cancelledCtoA = await db.CoupleInvitations.SingleAsync(i => i.Id == invCtoA.Id);
        var cancelledAtoD = await db.CoupleInvitations.SingleAsync(i => i.Id == invAtoD.Id);
        Assert.Equal(CoupleInvitationStatus.Cancelled, cancelledCtoA.Status);
        Assert.Equal(CoupleInvitationStatus.Cancelled, cancelledAtoD.Status);

        var notifications = await db.Notifications.ToListAsync();
        Assert.Contains(notifications, n => n.UserId == userC.Id);
        Assert.Contains(notifications, n => n.UserId == userD.Id);
        // Acceptor userA only receives partner-paired / accepted notifications if any, NEVER self-cancellation of invCtoA/invAtoD
        Assert.DoesNotContain(notifications, n =>
            n.UserId == userA.Id && n.Title.Contains("Cancelled", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CoupleService_GetByIdUsesDisconnectedAtForArchived_AndDisconnectionButtonsRespectExpiry()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2025, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var createdAt = clock.GetUtcNow().UtcDateTime;

        var (userA, userB, archivedCouple) = await SeedActiveCoupleAsync(db, new DateOnly(2025, 1, 1), createdAt);
        archivedCouple.Disconnect(new DateTime(2025, 1, 11, 12, 0, 0, DateTimeKind.Utc));
        db.Entry(archivedCouple).Property(c => c.Status).CurrentValue = CoupleStatus.Archived;

        var activePair = await SeedActiveCoupleAsync(db, new DateOnly(2026, 1, 1), createdAt);
        var reqCreatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var expiredReq = CoupleDisconnectionRequest.Create(
            activePair.Couple.Id,
            activePair.UserA.Id,
            "Need space after thoughtful reflection",
            reqCreatedAt,
            reqCreatedAt.AddHours(72),
            reqCreatedAt.AddDays(7));
        db.CoupleDisconnectionRequests.Add(expiredReq);
        await db.SaveChangesAsync();

        // Advance clock past 2026-12-08 so expiredReq.ExpiresAt == clock.UtcNow
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));

        var sut = new CoupleService(
            db,
            Options.Create(new CoupleDisconnectionOptions()),
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            new TransactionLockHelper(db));

        var detailRes = await sut.GetByIdAsync(userA.Id, archivedCouple.Id, CancellationToken.None);
        Assert.True(detailRes.IsSuccess);
        Assert.Equal("Archived", detailRes.Value!.Status);
        // 2025-01-01 to 2025-01-11 inclusive = 11 days, NOT ~700 days from 2026 clock!
        Assert.Equal(11, detailRes.Value.DaysTogether);

        var historyRes = await sut.GetHistoryAsync(userA.Id, 1, 20, CancellationToken.None);
        Assert.True(historyRes.IsSuccess);
        Assert.Equal(detailRes.Value.DaysTogether, historyRes.Value!.Items.Single().DaysTogether);

        var discListRes = await sut.GetDisconnectionRequestsAsync(activePair.UserA.Id, activePair.Couple.Id, 1, 20, CancellationToken.None);
        Assert.True(discListRes.IsSuccess);
        Assert.False(discListRes.Value!.Items.Single().CanWithdraw);
        Assert.False(discListRes.Value.Items.Single().CanEscalate);

        // Calling GetCurrentDisconnectionRequestAsync after ExpiresAt triggers inline expiry -> NotFound
        var discRes = await sut.GetCurrentDisconnectionRequestAsync(activePair.UserA.Id, CancellationToken.None);
        Assert.False(discRes.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, discRes.Error!.Code);

        // Before ExpiresAt (when PartnerRejected), CanWithdraw & CanEscalate are both true
        var activePair2 = await SeedActiveCoupleAsync(db, new DateOnly(2026, 1, 1), createdAt);
        var rejectedNotExpired = CoupleDisconnectionRequest.Create(
            activePair2.Couple.Id,
            activePair2.UserA.Id,
            "Need space after thoughtful reflection",
            reqCreatedAt,
            reqCreatedAt.AddHours(72),
            reqCreatedAt.AddDays(10));
        rejectedNotExpired.Respond(activePair2.UserB.Id, "Let us talk it through first", false, reqCreatedAt.AddHours(10));
        db.CoupleDisconnectionRequests.Add(rejectedNotExpired);
        await db.SaveChangesAsync();

        var activeDiscRes = await sut.GetCurrentDisconnectionRequestAsync(activePair2.UserA.Id, CancellationToken.None);
        Assert.True(activeDiscRes.IsSuccess);
        Assert.True(activeDiscRes.Value!.CanWithdraw);
        Assert.True(activeDiscRes.Value.CanEscalate);
    }

    [Fact]
    public async Task DatePlanAndPiggyBank_LoweringTargetOrBudgetBelowCurrentAmount_ReturnsConflict()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (userA, _, _) = await SeedActiveCoupleAsync(db, new DateOnly(2025, 1, 1), now);
        var (dpSvc, piggySvc) = CreateDateAndPiggyServices(db, clock);

        // 1. DatePlan with budget 1000 -> creates linked goal, contribute 600
        var planRes = await dpSvc.CreateAsync(
            userA.Id,
            new CreateDatePlanRequest(
                "Anniversary Trip",
                "Plan",
                now.AddDays(5),
                "Da Nang",
                1000m,
                "VND",
                null,
                "Planned"),
            CancellationToken.None);
        Assert.True(planRes.IsSuccess);
        var planId = planRes.Value!.Id;
        var linkedGoalId = planRes.Value.LinkedPiggyGoal!.GoalId;

        var goalDetail = (await piggySvc.GetGoalByIdAsync(userA.Id, linkedGoalId, CancellationToken.None)).Value!;
        var txRes = await piggySvc.CreateTransactionAsync(
            userA.Id,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Deposit", goalDetail.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(txRes.IsSuccess);

        // Attempt to lower BudgetAmount to 500 (< 600 CurrentAmount) -> 409 DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT
        var lowerBudget = await dpSvc.UpdateAsync(
            userA.Id,
            planId,
            new UpdateDatePlanRequest("Anniversary Trip", "Plan", now.AddDays(5), "Da Nang", 500m, "VND", null),
            CancellationToken.None);
        Assert.False(lowerBudget.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, lowerBudget.Status);
        Assert.Equal(ErrorCodes.DatePlanBudgetBelowPiggyCurrentAmount, lowerBudget.Error!.Code);

        // 2. Standalone PiggyBank goal Target = 1000, Current = 600 -> lower Target to 500 -> 409 PIGGY_TARGET_BELOW_CURRENT_AMOUNT
        var standalone = (await piggySvc.CreateGoalAsync(
            userA.Id,
            new CreatePiggyBankGoalRequest("Camera Fund", 1000m, "VND"),
            CancellationToken.None)).Value!;
        var standaloneDeposit = await piggySvc.CreateTransactionAsync(
            userA.Id,
            standalone.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Saved", standalone.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(standaloneDeposit.IsSuccess);

        var lowerTarget = await piggySvc.UpdateGoalAsync(
            userA.Id,
            standalone.Id,
            new UpdatePiggyBankGoalRequest("Camera Fund", 500m, "VND", null, standaloneDeposit.Value!.Result.RowVersion),
            CancellationToken.None);
        Assert.False(lowerTarget.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, lowerTarget.Status);
        Assert.Equal(ErrorCodes.PiggyTargetBelowCurrentAmount, lowerTarget.Error!.Code);

        // 3. Over-target rename with AllowOverTargetContribution=true keeps existing target/budget allowed on both Piggy & DatePlan
        var (permissiveDpSvc, permissivePiggySvc) = CreateDateAndPiggyServices(db, clock, new PiggyBankOptions
        {
            AllowOverTargetContribution = true
        });
        var overDeposit = await permissivePiggySvc.CreateTransactionAsync(
            userA.Id,
            standalone.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Bonus", standaloneDeposit.Value.Result.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(overDeposit.IsSuccess);
        Assert.Equal(1200m, overDeposit.Value!.Result.CurrentAmount);

        var renameOverTarget = await permissivePiggySvc.UpdateGoalAsync(
            userA.Id,
            standalone.Id,
            new UpdatePiggyBankGoalRequest("Pro Camera Fund", 1000m, "VND", null, overDeposit.Value.Result.RowVersion),
            CancellationToken.None);
        Assert.True(renameOverTarget.IsSuccess);

        // Over-target on linked DatePlan goal: CurrentAmount = 1200 > BudgetAmount = 1000
        var overPlanDeposit = await permissivePiggySvc.CreateTransactionAsync(
            userA.Id,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Over budget deposit", txRes.Value!.Result.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(overPlanDeposit.IsSuccess);
        Assert.Equal(1200m, overPlanDeposit.Value!.Result.CurrentAmount);
        Assert.Equal("Completed", overPlanDeposit.Value.Result.Status);

        // Editing DatePlan title while keeping BudgetAmount == linkedGoal.TargetAmount (1000 < 1200) succeeds!
        var renameOverTargetPlan = await permissiveDpSvc.UpdateAsync(
            userA.Id,
            planId,
            new UpdateDatePlanRequest("Anniversary Trip Deluxe", "Plan", now.AddDays(5), "Da Nang", 1000m, "VND", null),
            CancellationToken.None);
        Assert.True(renameOverTargetPlan.IsSuccess);
        Assert.Equal("Anniversary Trip Deluxe", renameOverTargetPlan.Value!.Title);
        Assert.Equal("Completed", renameOverTargetPlan.Value.LinkedPiggyGoal!.Status);

        // Lowering DatePlan BudgetAmount below existing TargetAmount (900 < 1200) is still rejected with 409!
        var lowerOverTargetPlan = await permissiveDpSvc.UpdateAsync(
            userA.Id,
            planId,
            new UpdateDatePlanRequest("Anniversary Trip Deluxe", "Plan", now.AddDays(5), "Da Nang", 900m, "VND", null),
            CancellationToken.None);
        Assert.False(lowerOverTargetPlan.IsSuccess);
        Assert.Equal(ErrorCodes.DatePlanBudgetBelowPiggyCurrentAmount, lowerOverTargetPlan.Error!.Code);
    }

    [Fact]
    public async Task DatePlan_CancelledThenArchived_PreservesCancelledAtAndAllowsRefundWithdrawal_UnlikeDoneThenArchived()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (userA, _, _) = await SeedActiveCoupleAsync(db, new DateOnly(2025, 1, 1), now);
        var (dpSvc, piggySvc) = CreateDateAndPiggyServices(db, clock); // AllowCompletedGoalTransaction = false

        // Plan 1: Planned -> Cancelled -> Archived (must preserve CancelledAt and allow refunds!)
        var plan1 = (await dpSvc.CreateAsync(
            userA.Id,
            new CreateDatePlanRequest("Cancelled Trip", null, now.AddDays(5), null, 500m, "VND", null, "Planned"),
            CancellationToken.None)).Value!;
        var goal1 = (await piggySvc.GetGoalByIdAsync(userA.Id, plan1.LinkedPiggyGoal!.GoalId, CancellationToken.None)).Value!;
        var fill1 = (await piggySvc.CreateTransactionAsync(
            userA.Id,
            goal1.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(500m, "Contribution", null, "Full", goal1.RowVersion),
            null,
            CancellationToken.None)).Value!;
        Assert.Equal("Completed", fill1.Result.Status);

        var cancelled = await dpSvc.TransitionStatusAsync(userA.Id, plan1.Id, new TransitionDatePlanStatusRequest("Cancelled"), CancellationToken.None);
        Assert.True(cancelled.IsSuccess);
        var archivedFromCancel = await dpSvc.TransitionStatusAsync(userA.Id, plan1.Id, new TransitionDatePlanStatusRequest("Archived"), CancellationToken.None);
        Assert.True(archivedFromCancel.IsSuccess);

        var plan1Entity = await db.DatePlans.AsNoTracking().SingleAsync(p => p.Id == plan1.Id);
        Assert.Equal(DatePlanStatus.Archived, plan1Entity.Status);
        Assert.NotNull(plan1Entity.CancelledAt);

        var goal1AfterArchive = (await piggySvc.GetGoalByIdAsync(userA.Id, goal1.Id, CancellationToken.None)).Value!;
        Assert.Equal("Archived", goal1AfterArchive.DatePlanStatus);
        Assert.NotNull(goal1AfterArchive.DatePlanCancelledAt);
        Assert.Equal(DateTimeKind.Utc, goal1AfterArchive.DatePlanCancelledAt!.Value.Kind);

        var withdrawRefund = await piggySvc.CreateTransactionAsync(
            userA.Id,
            goal1.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(200m, "Withdrawal", null, "Refund 1", fill1.Result.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(withdrawRefund.IsSuccess);
        Assert.Equal(300m, withdrawRefund.Value!.Result.CurrentAmount);

        var adjRefund = await piggySvc.CreateTransactionAsync(
            userA.Id,
            goal1.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(100m, "Adjustment", "Decrease", "Refund fee adjust", withdrawRefund.Value.Result.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(adjRefund.IsSuccess);
        Assert.Equal(200m, adjRefund.Value!.Result.CurrentAmount);

        // Plan 2: Planned -> Done -> Archived (CancelledAt == null -> refund blocked with 409 PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED)
        var plan2 = (await dpSvc.CreateAsync(
            userA.Id,
            new CreateDatePlanRequest("Done Trip", null, now.AddDays(5), null, 500m, "VND", null, "Planned"),
            CancellationToken.None)).Value!;
        var goal2 = (await piggySvc.GetGoalByIdAsync(userA.Id, plan2.LinkedPiggyGoal!.GoalId, CancellationToken.None)).Value!;
        var fill2 = (await piggySvc.CreateTransactionAsync(
            userA.Id,
            goal2.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(500m, "Contribution", null, "Full", goal2.RowVersion),
            null,
            CancellationToken.None)).Value!;

        Assert.True((await dpSvc.TransitionStatusAsync(userA.Id, plan2.Id, new TransitionDatePlanStatusRequest("Done"), CancellationToken.None)).IsSuccess);
        Assert.True((await dpSvc.TransitionStatusAsync(userA.Id, plan2.Id, new TransitionDatePlanStatusRequest("Archived"), CancellationToken.None)).IsSuccess);

        var plan2Entity = await db.DatePlans.AsNoTracking().SingleAsync(p => p.Id == plan2.Id);
        Assert.Null(plan2Entity.CancelledAt);

        var goal2AfterArchive = (await piggySvc.GetGoalByIdAsync(userA.Id, goal2.Id, CancellationToken.None)).Value!;
        Assert.Equal("Archived", goal2AfterArchive.DatePlanStatus);
        Assert.Null(goal2AfterArchive.DatePlanCancelledAt);

        var blockedWithdraw = await piggySvc.CreateTransactionAsync(
            userA.Id,
            goal2.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(100m, "Withdrawal", null, "Not allowed", fill2.Result.RowVersion),
            null,
            CancellationToken.None);
        Assert.False(blockedWithdraw.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, blockedWithdraw.Status);
        Assert.Equal(ErrorCodes.PiggyGoalCompletedTransactionBlocked, blockedWithdraw.Error!.Code);
    }

    [Fact]
    public async Task PagingOptions_AuditWriter_AndUtcDateTimeHelper_WorkCorrectly()
    {
        // 1. PagingOptions overflow guard
        Assert.False(PagingOptions.TryComputeSkipOffset(int.MaxValue, 20, 100, out var overflowOffset));
        Assert.Equal(0, overflowOffset);
        Assert.False(PagingOptions.TryComputeSkipOffset(int.MaxValue / 10 + 100, 20, int.MaxValue, out _));
        Assert.False(PagingOptions.TryComputeSkipOffset(6, 20, 100, out _));
        Assert.True(PagingOptions.TryComputeSkipOffset(3, 20, 100, out var validOffset));
        Assert.Equal(40, validOffset);

        // 2. UtcDateTimeHelper
        var unspecified = new DateTime(2026, 12, 5, 8, 30, 0, DateTimeKind.Unspecified);
        var normalized = UtcDateTimeHelper.NormalizeUtc(unspecified);
        Assert.Equal(DateTimeKind.Utc, normalized.Kind);
        Assert.Equal(unspecified.Ticks, normalized.Ticks);
        Assert.Null(UtcDateTimeHelper.NormalizeUtc((DateTime?)null));

        // 3. AuditWriter HTTP metadata fallback + explicit override precedence
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var httpContext = new DefaultHttpContext();
        var correlationGuid = Guid.NewGuid();
        httpContext.Request.Headers["X-Correlation-ID"] = correlationGuid.ToString();
        httpContext.Request.Method = "PUT";
        httpContext.Request.Path = "/api/me/profile";
        httpContext.Request.Headers.UserAgent = "DatingWebTestAgent/1.0";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.42");

        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var auditWriter = new AuditWriter(db, clock, accessor);

        auditWriter.Stage(Guid.NewGuid(), "Profile.Updated", "UserProfile", Guid.NewGuid());
        var explicitCorr = Guid.NewGuid();
        auditWriter.Stage(
            Guid.NewGuid(),
            "Manual.Action",
            "Couple",
            Guid.NewGuid(),
            correlationId: explicitCorr,
            requestPath: "/custom/path",
            httpMethod: "POST",
            ipAddress: "10.0.0.1",
            userAgent: "CustomAgent/2.0");

        await db.SaveChangesAsync();

        var logs = await db.AuditLogs.OrderBy(l => l.Action).ToListAsync();
        var manual = logs.Single(l => l.Action == "Manual.Action");
        var autoHttp = logs.Single(l => l.Action == "Profile.Updated");

        Assert.Equal(correlationGuid, autoHttp.CorrelationId);
        Assert.Equal("/api/me/profile", autoHttp.RequestPath);
        Assert.Equal("PUT", autoHttp.HttpMethod);
        Assert.Equal("203.0.113.42", autoHttp.IpAddress);
        Assert.Equal("DatingWebTestAgent/1.0", autoHttp.UserAgent);

        Assert.Equal(explicitCorr, manual.CorrelationId);
        Assert.Equal("/custom/path", manual.RequestPath);
        Assert.Equal("POST", manual.HttpMethod);
        Assert.Equal("10.0.0.1", manual.IpAddress);
        Assert.Equal("CustomAgent/2.0", manual.UserAgent);
    }
}
