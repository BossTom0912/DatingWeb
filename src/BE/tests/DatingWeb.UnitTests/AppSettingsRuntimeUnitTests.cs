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
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class AppSettingsRuntimeUnitTests
{
    private static DatingWebDbContext CreateDb(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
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

    private static User CreateActiveUser(string prefix, DateTime now)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{suffix}@example.com";
        var userName = $"{prefix}_{suffix}";
        var user = User.Create(email, email.ToUpperInvariant(), userName, userName.ToUpperInvariant(), "hash", now);
        user.ConfirmEmail(now);
        return user;
    }

    private static async Task<(User UserA, User UserB, Couple Couple)> SeedActiveCoupleAsync(
        DatingWebDbContext db,
        DateTime now)
    {
        var userA = CreateActiveUser("a", now);
        var userB = CreateActiveUser("b", now);
        var profileA = UserProfile.Create(userA.Id, "Alice", $"AURA-{Guid.NewGuid():N}"[..11], now);
        var profileB = UserProfile.Create(userB.Id, "Bob", $"AURA-{Guid.NewGuid():N}"[..11], now);

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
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

    private static async Task UpsertSettingAsync(
        DatingWebDbContext db,
        AppSettingReader reader,
        string key,
        string value,
        string valueType,
        string groupName)
    {
        var existing = await db.AppSettings.SingleOrDefaultAsync(s => s.Key == key);
        if (existing is null)
        {
            db.AppSettings.Add(AppSetting.Create(key, value, valueType, groupName));
        }
        else
        {
            existing.UpdateValue(value, null, Guid.Empty, DateTime.UtcNow);
        }

        await db.SaveChangesAsync();
        reader.InvalidateKey(key);
    }

    [Fact]
    public async Task CoupleInvitationService_SendAsync_UsesAppSettingReader_AndFallsBackWhenMissingOrInvalid()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new AppSettingReader(db, cache);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var sender = CreateActiveUser("inv_s", now);
        var receiver1 = CreateActiveUser("inv_r1", now);
        var receiver2 = CreateActiveUser("inv_r2", now);
        var receiver3 = CreateActiveUser("inv_r3", now);
        db.Users.AddRange(sender, receiver1, receiver2, receiver3);
        db.UserProfiles.AddRange(
            UserProfile.Create(sender.Id, "Sender", "AURA-INVS01", now),
            UserProfile.Create(receiver1.Id, "Receiver1", "AURA-INVR01", now),
            UserProfile.Create(receiver2.Id, "Receiver2", "AURA-INVR02", now),
            UserProfile.Create(receiver3.Id, "Receiver3", "AURA-INVR03", now));
        await db.SaveChangesAsync();

        var sut = new CoupleInvitationService(
            db,
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            appSettingReader: reader);

        // 1. Missing key in DB -> falls back to default 7 days
        var missingRes = await sut.SendAsync(sender.Id, new SendCoupleInvitationRequest("AURA-INVR01", "Missing key"), CancellationToken.None);
        Assert.True(missingRes.IsSuccess);
        Assert.Equal(now.AddDays(7), missingRes.Value!.ExpiresAt);

        // 2. Valid DB setting 12 days -> uses 12 days
        await UpsertSettingAsync(db, reader, AppSettingKeys.InvitationExpiryDays, "12", "Int32", "Invitation");
        var customRes = await sut.SendAsync(sender.Id, new SendCoupleInvitationRequest("AURA-INVR02", "Custom 12d"), CancellationToken.None);
        Assert.True(customRes.IsSuccess);
        Assert.Equal(now.AddDays(12), customRes.Value!.ExpiresAt);

        // 3. Invalid / unparseable DB setting -> falls back to default 7 days
        await UpsertSettingAsync(db, reader, AppSettingKeys.InvitationExpiryDays, "not-an-int", "Int32", "Invitation");
        var invalidRes = await sut.SendAsync(sender.Id, new SendCoupleInvitationRequest("AURA-INVR03", "Invalid val"), CancellationToken.None);
        Assert.True(invalidRes.IsSuccess);
        Assert.Equal(now.AddDays(7), invalidRes.Value!.ExpiresAt);
    }

    [Fact]
    public async Task CoupleService_And_ExpiryProcessor_UseAppSettingReader_AndFormatDynamicExpiryDays()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new AppSettingReader(db, cache);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var (userA, userB, couple) = await SeedActiveCoupleAsync(db, now);
        var options = Options.Create(new CoupleDisconnectionOptions
        {
            MinReasonLength = 10,
            MaxReasonLength = 1000,
            PartnerResponseHours = 72,
            RequestExpiryDays = 7,
            AdminRejectCooldownDays = 7
        });

        await UpsertSettingAsync(db, reader, AppSettingKeys.CoupleDisconnectionPartnerResponseHours, "24", "Int32", "CoupleDisconnection");
        await UpsertSettingAsync(db, reader, AppSettingKeys.CoupleDisconnectionRequestExpiryDays, "10", "Int32", "CoupleDisconnection");
        await UpsertSettingAsync(db, reader, AppSettingKeys.CoupleDisconnectionAdminRejectCooldownDays, "3", "Int32", "CoupleDisconnection");

        var notiWriter = new NotificationWriter(db, clock);
        var auditWriter = new AuditWriter(db, clock);
        var lockHelper = new TransactionLockHelper(db);

        var coupleSvc = new CoupleService(
            db,
            options,
            clock,
            notiWriter,
            auditWriter,
            lockHelper,
            appSettingReader: reader);

        var processor = new CoupleDisconnectionExpiryProcessor(
            db,
            clock,
            notiWriter,
            auditWriter,
            lockHelper,
            NullLogger<CoupleDisconnectionExpiryProcessor>.Instance,
            disconnectionOptions: options,
            appSettingReader: reader);

        // 1. Create uses PartnerResponseHours=24 and RequestExpiryDays=10 (ignoring options 72h / 7d)
        var createRes = await coupleSvc.CreateDisconnectionRequestAsync(
            userA.Id,
            new CreateCoupleDisconnectionRequest("We need time to reflect carefully."),
            CancellationToken.None);
        Assert.True(createRes.IsSuccess);
        Assert.Equal(now.AddHours(24), createRes.Value!.PartnerDeadlineAt);
        Assert.Equal(now.AddDays(10), createRes.Value.ExpiresAt);

        // 2. Inline expiry formats notification with actual configured 10 days
        clock.Advance(TimeSpan.FromDays(10));
        var currentAfterExpiry = await coupleSvc.GetCurrentDisconnectionRequestAsync(userA.Id, CancellationToken.None);
        Assert.False(currentAfterExpiry.IsSuccess);
        var inlineExpiryNotif = await db.Notifications
            .Where(n => n.Title == "Couple cancellation request expired")
            .OrderByDescending(n => n.CreatedAt)
            .FirstOrDefaultAsync();
        Assert.NotNull(inlineExpiryNotif);
        Assert.Contains("after 10 days without response or escalation.", inlineExpiryNotif.Message);

        // 3. Background expiry processor formats notification with updated RequestExpiryDays=1 ("1 day")
        await UpsertSettingAsync(db, reader, AppSettingKeys.CoupleDisconnectionRequestExpiryDays, "1", "Int32", "CoupleDisconnection");
        var expiredReq = CoupleDisconnectionRequest.Create(
            couple.Id,
            userA.Id,
            "Another valid reason for testing expiry processor.",
            clock.GetUtcNow().UtcDateTime.AddDays(-2),
            clock.GetUtcNow().UtcDateTime.AddDays(-1),
            clock.GetUtcNow().UtcDateTime.AddDays(-1));
        db.CoupleDisconnectionRequests.Add(expiredReq);
        await db.SaveChangesAsync();

        var processedCount = await processor.ProcessExpiredRequestsAsync();
        Assert.Equal(1, processedCount);
        var procNotif = await db.Notifications
            .Where(n => n.Title == "Couple cancellation request expired" && n.DataJson != null && n.DataJson.Contains(expiredReq.Id.ToString()))
            .FirstOrDefaultAsync();
        Assert.NotNull(procNotif);
        Assert.Contains("after 1 day without response or escalation.", procNotif.Message);

        // 4. Admin reject uses AdminRejectCooldownDays=3 (ignoring options 7d)
        var escalatedReq = CoupleDisconnectionRequest.Create(
            couple.Id,
            userA.Id,
            "Escalated request to test dynamic admin cooldown.",
            clock.GetUtcNow().UtcDateTime,
            clock.GetUtcNow().UtcDateTime.AddHours(24),
            clock.GetUtcNow().UtcDateTime.AddDays(5));
        escalatedReq.Respond(userB.Id, "Disagree with disconnecting right now.", false, clock.GetUtcNow().UtcDateTime.AddHours(1));
        escalatedReq.EscalateToAdmin();
        db.CoupleDisconnectionRequests.Add(escalatedReq);
        await db.SaveChangesAsync();

        var adminId = Guid.NewGuid();
        var adminRejectRes = await coupleSvc.ReviewDisconnectionRequestByAdminAsync(
            adminId,
            escalatedReq.Id,
            new ReviewCoupleDisconnectionRequestByAdmin(false, "Please try couple counseling first."),
            CancellationToken.None);
        Assert.True(adminRejectRes.IsSuccess);

        // Blocked at +2 days
        clock.Advance(TimeSpan.FromDays(2));
        var blockedRes = await coupleSvc.CreateDisconnectionRequestAsync(
            userA.Id,
            new CreateCoupleDisconnectionRequest("Trying again during 3 day cooldown."),
            CancellationToken.None);
        Assert.False(blockedRes.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionCooldownActive, blockedRes.Error!.Code);

        // Allowed at +3 days (even though options fallback is 7 days)
        clock.Advance(TimeSpan.FromDays(1));
        var allowedRes = await coupleSvc.CreateDisconnectionRequestAsync(
            userA.Id,
            new CreateCoupleDisconnectionRequest("Cooldown of 3 days has now elapsed."),
            CancellationToken.None);
        Assert.True(allowedRes.IsSuccess);
    }

    [Fact]
    public async Task CoupleService_PartnerDeadlineFallback_UsesAppSettingReaderPartnerResponseHours()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new AppSettingReader(db, cache);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var (userA, _, couple) = await SeedActiveCoupleAsync(db, now);
        var options = Options.Create(new CoupleDisconnectionOptions { PartnerResponseHours = 72 });
        await UpsertSettingAsync(db, reader, AppSettingKeys.CoupleDisconnectionPartnerResponseHours, "12", "Int32", "CoupleDisconnection");

        var legacyReq = CoupleDisconnectionRequest.Create(
            couple.Id,
            userA.Id,
            "Legacy request without PartnerDeadlineAt.",
            now.AddHours(-13),
            now.AddHours(59),
            now.AddDays(5));
        db.CoupleDisconnectionRequests.Add(legacyReq);
        db.Entry(legacyReq).Property(r => r.PartnerDeadlineAt).CurrentValue = null;
        await db.SaveChangesAsync();

        var sut = new CoupleService(
            db,
            options,
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            new TransactionLockHelper(db),
            appSettingReader: reader);

        var current = await sut.GetCurrentDisconnectionRequestAsync(userA.Id, CancellationToken.None);
        Assert.True(current.IsSuccess);
        Assert.True(current.Value!.CanEscalate);

        var escalateRes = await sut.EscalateDisconnectionRequestAsync(userA.Id, legacyReq.Id, CancellationToken.None);
        Assert.True(escalateRes.IsSuccess);
        Assert.Equal("PendingAdminReview", escalateRes.Value!.Status);
    }

    [Fact]
    public async Task PiggyBankService_DbBoolOverridesOptions_AndRespectsCompletedGoalTransactionSetting()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new AppSettingReader(db, cache);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var (userA, _, _) = await SeedActiveCoupleAsync(db, now);

        // Configure IOptions<PiggyBankOptions> with BOTH true, so we prove DB "false" overrides IOptions "true"
        var options = Options.Create(new PiggyBankOptions
        {
            AllowOverTargetContribution = true,
            AllowCompletedGoalTransaction = true
        });

        var sut = new PiggyBankService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            options,
            clock,
            appSettingReader: reader);

        var goal = (await sut.CreateGoalAsync(
            userA.Id,
            new CreatePiggyBankGoalRequest("Vacation Fund", 100m, "VND"),
            CancellationToken.None)).Value!;

        // 1. DB AllowOverTargetContribution = "false" MUST override _options.AllowOverTargetContribution = true
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "false", "Boolean", "PiggyBank");
        var blockedOver = await sut.CreateTransactionAsync(
            userA.Id,
            goal.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(120m, "Contribution", null, "Over target", goal.RowVersion),
            null,
            CancellationToken.None);
        Assert.False(blockedOver.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyAmountExceedsTarget, blockedOver.Error!.Code);

        // 2. DB AllowOverTargetContribution = "true" -> succeeds and goal becomes Completed with 120 > 100
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "true", "Boolean", "PiggyBank");
        var allowedOver = await sut.CreateTransactionAsync(
            userA.Id,
            goal.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(120m, "Contribution", null, "Over target allowed", goal.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(allowedOver.IsSuccess);
        Assert.Equal("Completed", allowedOver.Value!.Result.Status);
        Assert.Equal(120m, allowedOver.Value.Result.CurrentAmount);

        // 3. UpdateGoalAsync keeping same target (100 < 120): DB "false" overrides _options "true" -> Conflict
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "false", "Boolean", "PiggyBank");
        var blockedRename = await sut.UpdateGoalAsync(
            userA.Id,
            goal.Id,
            new UpdatePiggyBankGoalRequest("Summer Vacation", 100m, "VND", null, allowedOver.Value.Result.RowVersion),
            CancellationToken.None);
        Assert.False(blockedRename.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyTargetBelowCurrentAmount, blockedRename.Error!.Code);

        // DB "true" -> UpdateGoalAsync succeeds
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "true", "Boolean", "PiggyBank");
        var allowedRename = await sut.UpdateGoalAsync(
            userA.Id,
            goal.Id,
            new UpdatePiggyBankGoalRequest("Summer Vacation", 100m, "VND", null, allowedOver.Value.Result.RowVersion),
            CancellationToken.None);
        Assert.True(allowedRename.IsSuccess);

        // 4. DB AllowCompletedGoalTransaction = "false" overrides _options.AllowCompletedGoalTransaction = true -> Conflict
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowCompletedGoalTransaction, "false", "Boolean", "PiggyBank");
        var blockedCompletedTx = await sut.CreateTransactionAsync(
            userA.Id,
            goal.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(10m, "Contribution", null, "Extra", allowedRename.Value!.RowVersion),
            null,
            CancellationToken.None);
        Assert.False(blockedCompletedTx.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyGoalCompletedTransactionBlocked, blockedCompletedTx.Error!.Code);

        // 5. DB AllowCompletedGoalTransaction = "true" -> succeeds
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowCompletedGoalTransaction, "true", "Boolean", "PiggyBank");
        var allowedCompletedTx = await sut.CreateTransactionAsync(
            userA.Id,
            goal.Id,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(10m, "Contribution", null, "Extra allowed", allowedRename.Value.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(allowedCompletedTx.IsSuccess);
        Assert.Equal(130m, allowedCompletedTx.Value!.Result.CurrentAmount);
    }

    [Fact]
    public async Task DatePlanService_UpdateAsync_UsesAppSettingReaderForAllowOverTargetContribution()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new AppSettingReader(db, cache);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var (userA, _, _) = await SeedActiveCoupleAsync(db, now);
        var guard = new CoupleAccessGuard(db);
        var lockHelper = new TransactionLockHelper(db);
        var audit = new AuditWriter(db, clock);
        var mapper = new DbExceptionMapper();
        var paging = new PagingOptions();

        // IOptions has true so we verify DB false overrides it
        var piggyOptions = Options.Create(new PiggyBankOptions { AllowOverTargetContribution = true });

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
            piggyBankOptions: piggyOptions,
            appSettingReader: reader);

        var piggySvc = new PiggyBankService(
            db,
            guard,
            lockHelper,
            new IdempotencyService(db, clock),
            audit,
            mapper,
            paging,
            piggyOptions,
            clock,
            appSettingReader: reader);

        var planRes = await dpSvc.CreateAsync(
            userA.Id,
            new CreateDatePlanRequest("Dinner Date", "Plan", now.AddDays(3), "HCMC", 500m, "VND", null, "Planned"),
            CancellationToken.None);
        Assert.True(planRes.IsSuccess);
        var planId = planRes.Value!.Id;
        var goalId = planRes.Value.LinkedPiggyGoal!.GoalId;
        var goal = (await piggySvc.GetGoalByIdAsync(userA.Id, goalId, CancellationToken.None)).Value!;

        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "true", "Boolean", "PiggyBank");
        var overRes = await piggySvc.CreateTransactionAsync(
            userA.Id,
            goalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Over budget", goal.RowVersion),
            null,
            CancellationToken.None);
        Assert.True(overRes.IsSuccess);

        // DB "false" overrides IOptions "true" -> updating DatePlan with same budget 500 (< 600) fails
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "false", "Boolean", "PiggyBank");
        var blockedUpdate = await dpSvc.UpdateAsync(
            userA.Id,
            planId,
            new UpdateDatePlanRequest("Dinner Date Renamed", "Plan", now.AddDays(3), "HCMC", 500m, "VND", null),
            CancellationToken.None);
        Assert.False(blockedUpdate.IsSuccess);
        Assert.Equal(ErrorCodes.DatePlanBudgetBelowPiggyCurrentAmount, blockedUpdate.Error!.Code);

        // DB "true" -> updating DatePlan with same budget 500 succeeds
        await UpsertSettingAsync(db, reader, AppSettingKeys.PiggyBankAllowOverTargetContribution, "true", "Boolean", "PiggyBank");
        var allowedUpdate = await dpSvc.UpdateAsync(
            userA.Id,
            planId,
            new UpdateDatePlanRequest("Dinner Date Renamed", "Plan", now.AddDays(3), "HCMC", 500m, "VND", null),
            CancellationToken.None);
        Assert.True(allowedUpdate.IsSuccess);
        Assert.Equal("Dinner Date Renamed", allowedUpdate.Value!.Title);
    }
}
