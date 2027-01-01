using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Application.Food;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Contracts.Food;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.CoupleInvitations;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.DatePlans;
using DatingWeb.Infrastructure.Food;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.PiggyBank;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class CoreServicesHardeningUnitTests
{
    private static DatingWebDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, exception, formatter(state, exception)));
        }
    }

    private sealed class ThrowingTransactionLockHelper(Exception exceptionToThrow) : ITransactionLockHelper
    {
        public Task AcquireCoupleLockAsync(Guid coupleId, CancellationToken cancellationToken = default)
            => Task.FromException(exceptionToThrow);

        public Task<ApplicationResult<TResult>> ExecuteWithCoupleLockAsync<TResult>(
            Guid coupleId,
            Func<CancellationToken, Task<ApplicationResult<TResult>>> action,
            CancellationToken cancellationToken = default)
            => Task.FromException<ApplicationResult<TResult>>(exceptionToThrow);
    }

    private sealed class StubFileStorageService : IFileStorageService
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

    private sealed class StubRandomizer : IFoodRouletteRandomizer
    {
        public int NextIndex(int candidateCount) => 0;
    }

    private sealed class StubRealtimeNotifier : IRealtimeCoupleNotifier
    {
        public Task NotifyUsersAsync(
            IEnumerable<Guid> userIds,
            string eventType,
            object? payload = null,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class ThrowingAuditWriter(Exception exceptionToThrow) : IAuditWriter
    {
        public void Stage(
            Guid? actorUserId,
            string action,
            string entityName,
            Guid? entityId,
            string? oldValueJson = null,
            string? newValueJson = null,
            Guid? eventId = null,
            Guid? correlationId = null,
            string? requestPath = null,
            string? httpMethod = null,
            string? ipAddress = null,
            string? userAgent = null)
        {
            throw exceptionToThrow;
        }
    }

    private static async Task<(User UserA, User UserB, Couple Couple)> SeedActiveCoupleAsync(
        DatingWebDbContext db,
        DateTime now,
        string prefix = "hardening")
    {
        var userA = User.Create($"{prefix}_a@example.com", $"{prefix}_A@EXAMPLE.COM", $"{prefix}_a", $"{prefix}_A", "hash", now);
        var userB = User.Create($"{prefix}_b@example.com", $"{prefix}_B@EXAMPLE.COM", $"{prefix}_b", $"{prefix}_B", "hash", now);
        var couple = Couple.Create(DateOnly.FromDateTime(now.AddDays(-30)), now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(
            UserProfile.Create(userA.Id, "Alice", $"A_{prefix[..3].ToUpperInvariant()}1", now),
            UserProfile.Create(userB.Id, "Bob", $"B_{prefix[..3].ToUpperInvariant()}2", now));
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));
        db.CoupleSettings.Add(CoupleSetting.Create(couple.Id));
        await db.SaveChangesAsync();
        return (userA, userB, couple);
    }

    [Fact]
    public async Task CoreServices_OperationCanceledException_IsPropagatedAndNotSwallowed()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        await using var db = CreateInMemoryDbContext();
        var (userA, userB, couple) = await SeedActiveCoupleAsync(db, now, "oce");

        var throwingLock = new ThrowingTransactionLockHelper(new OperationCanceledException("Caller canceled"));

        var coupleService = new CoupleService(
            db,
            Options.Create(new CoupleDisconnectionOptions()),
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            throwingLock,
            new StubRealtimeNotifier(),
            new StubFileStorageService(),
            new DbExceptionMapper());

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            coupleService.ClearHeroBackgroundAsync(userA.Id, CancellationToken.None));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            coupleService.CreateDisconnectionRequestAsync(
                userA.Id,
                new CreateCoupleDisconnectionRequest("We want to disconnect cleanly."),
                CancellationToken.None));

        var datePlanService = new DatePlanService(
            db,
            new CoupleAccessGuard(db),
            throwingLock,
            new StubFileStorageService(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new DatePlannerOptions()),
            clock);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            datePlanService.CreateAsync(
                userA.Id,
                new CreateDatePlanRequest("Dinner", null, now.AddDays(1)),
                CancellationToken.None));

        var foodService = new FoodService(
            db,
            new CoupleAccessGuard(db),
            throwingLock,
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new StubRandomizer(),
            new PagingOptions(),
            clock);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            foodService.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Pho"), CancellationToken.None));

        var piggyService = new PiggyBankService(
            db,
            new CoupleAccessGuard(db),
            throwingLock,
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new PiggyBankOptions()),
            clock);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            piggyService.CreateGoalAsync(userA.Id, new CreatePiggyBankGoalRequest("Trip", 1000m, "VND"), CancellationToken.None));

        // CoupleInvitationService.AcceptAsync must propagate OperationCanceledException rather than mapping it to INVITATION_ACCEPT_CONCURRENCY_CONFLICT.
        var sender = User.Create("oce_inv_s@example.com", "OCE_INV_S@EXAMPLE.COM", "oce_inv_s", "OCE_INV_S", "hash", now);
        var receiver = User.Create("oce_inv_r@example.com", "OCE_INV_R@EXAMPLE.COM", "oce_inv_r", "OCE_INV_R", "hash", now);
        db.Users.AddRange(sender, receiver);
        db.UserProfiles.AddRange(
            UserProfile.Create(sender.Id, "Sender", "OCE_INV_S1", now),
            UserProfile.Create(receiver.Id, "Receiver", "OCE_INV_R2", now));
        var invitation = CoupleInvitation.Create(sender.Id, receiver.Id, "OCE_INV_R2", now.AddDays(7), now);
        db.CoupleInvitations.Add(invitation);
        await db.SaveChangesAsync();

        var invitationService = new CoupleInvitationService(
            db,
            clock,
            new NotificationWriter(db, clock),
            new ThrowingAuditWriter(new OperationCanceledException("Canceled during accept")),
            new StubRealtimeNotifier());

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            invitationService.AcceptAsync(receiver.Id, invitation.Id, new AcceptCoupleInvitationRequest(null), CancellationToken.None));

        // CoupleDisconnectionExpiryProcessor must also propagate OperationCanceledException rather than swallowing it.
        var expiredReq = CoupleDisconnectionRequest.Create(
            couple.Id,
            userA.Id,
            "Expired disconnection request for cancellation test.",
            now.AddDays(-10),
            now.AddDays(-7),
            now.AddHours(-1));
        db.CoupleDisconnectionRequests.Add(expiredReq);
        await db.SaveChangesAsync();

        var expiryProcessor = new CoupleDisconnectionExpiryProcessor(
            db,
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            throwingLock,
            new CapturingLogger<CoupleDisconnectionExpiryProcessor>(),
            new StubRealtimeNotifier(),
            Options.Create(new CoupleDisconnectionOptions()));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            expiryProcessor.ProcessExpiredRequestsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CoreServices_DbUpdateConcurrencyException_MapsAggregateSpecificConcurrencyErrorCodes()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        await using var db = CreateInMemoryDbContext();
        var (userA, _, _) = await SeedActiveCoupleAsync(db, now, "conc");

        var concurrencyLock = new ThrowingTransactionLockHelper(new DbUpdateConcurrencyException("stale rowversion"));

        var coupleService = new CoupleService(
            db,
            Options.Create(new CoupleDisconnectionOptions()),
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            concurrencyLock,
            new StubRealtimeNotifier(),
            new StubFileStorageService(),
            new DbExceptionMapper());

        var coupleResult = await coupleService.ClearHeroBackgroundAsync(userA.Id, CancellationToken.None);
        Assert.False(coupleResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, coupleResult.Status);
        Assert.Equal(ErrorCodes.CoupleConcurrencyConflict, coupleResult.Error?.Code);

        var datePlanService = new DatePlanService(
            db,
            new CoupleAccessGuard(db),
            concurrencyLock,
            new StubFileStorageService(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new DatePlannerOptions()),
            clock);

        var datePlanResult = await datePlanService.CreateAsync(
            userA.Id,
            new CreateDatePlanRequest("Picnic", null, now.AddDays(1)),
            CancellationToken.None);
        Assert.False(datePlanResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, datePlanResult.Status);
        Assert.Equal(ErrorCodes.DatePlanConcurrencyConflict, datePlanResult.Error?.Code);

        var foodService = new FoodService(
            db,
            new CoupleAccessGuard(db),
            concurrencyLock,
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new StubRandomizer(),
            new PagingOptions(),
            clock);

        var foodResult = await foodService.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Bun Cha"), CancellationToken.None);
        Assert.False(foodResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, foodResult.Status);
        Assert.Equal(ErrorCodes.FoodItemConcurrencyConflict, foodResult.Error?.Code);

        var piggyService = new PiggyBankService(
            db,
            new CoupleAccessGuard(db),
            concurrencyLock,
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new PiggyBankOptions()),
            clock);

        var piggyResult = await piggyService.CreateGoalAsync(userA.Id, new CreatePiggyBankGoalRequest("Trip", 5000m, "VND"), CancellationToken.None);
        Assert.False(piggyResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, piggyResult.Status);
        Assert.Equal(ErrorCodes.PiggyGoalConcurrencyConflict, piggyResult.Error?.Code);
    }

    [Fact]
    public async Task CoreServices_UnexpectedException_LogsViaILoggerWithoutExposingDetailsToClient()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        await using var db = CreateInMemoryDbContext();
        var (userA, _, _) = await SeedActiveCoupleAsync(db, now, "log");

        var unexpectedLock = new ThrowingTransactionLockHelper(new InvalidOperationException("Internal secret=xyz connection failure"));
        var foodLogger = new CapturingLogger<FoodService>();
        var foodService = new FoodService(
            db,
            new CoupleAccessGuard(db),
            unexpectedLock,
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new StubRandomizer(),
            new PagingOptions(),
            clock,
            foodLogger);

        var result = await foodService.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Banh Mi"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.InternalServerError, result.Status);
        Assert.Equal(ErrorCodes.CommonUnexpectedError, result.Error?.Code);
        Assert.DoesNotContain("secret=xyz", result.Error?.Message ?? string.Empty);

        var errorEntry = Assert.Single(foodLogger.Entries, e => e.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(errorEntry.Exception);
        Assert.DoesNotContain("Banh Mi", errorEntry.Message);
    }

    [Fact]
    public async Task ListEndpoints_EnforceSafeMaxResultBounds_WithoutBreakingNoPagingCallers()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        await using var db = CreateInMemoryDbContext();
        var (userA, _, couple) = await SeedActiveCoupleAsync(db, now, "bounds");

        for (var i = 0; i < 205; i++)
        {
            db.FoodItems.Add(FoodItem.Create(couple.Id, $"Food {i:D3}", null, null, userA.Id, now.AddMinutes(i)));
            db.PiggyBankGoals.Add(PiggyBankGoal.Create(couple.Id, $"Goal {i:D3}", 1000m, "VND", null, userA.Id, now.AddMinutes(i)));
        }

        var plan = DatePlan.Create(couple.Id, "Diary Plan", null, now.AddDays(1), null, null, null, null, DatePlanStatus.Planned, userA.Id, now);
        db.DatePlans.Add(plan);
        for (var i = 0; i < 205; i++)
        {
            db.DatePlanDiaryNotes.Add(DatePlanDiaryNote.Create(plan.Id, userA.Id, $"Note {i:D3}", null, DiaryVisibility.CoupleOnly, now.AddMinutes(i)));
        }

        for (var i = 0; i < 205; i++)
        {
            var c = Couple.Create(DateOnly.FromDateTime(now.AddDays(-10)), now.AddMinutes(i));
            var u1 = User.Create($"pend_{i}_a@example.com", $"PEND_{i}_A@EXAMPLE.COM", $"pend_{i}_a", $"PEND_{i}_A", "hash", now);
            var u2 = User.Create($"pend_{i}_b@example.com", $"PEND_{i}_B@EXAMPLE.COM", $"pend_{i}_b", $"PEND_{i}_B", "hash", now);
            db.Users.AddRange(u1, u2);
            db.UserProfiles.AddRange(
                UserProfile.Create(u1.Id, $"P{i}A", $"PA{i:D3}", now),
                UserProfile.Create(u2.Id, $"P{i}B", $"PB{i:D3}", now));
            db.Couples.Add(c);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(c.Id, u1.Id, CoupleMemberRole.Owner, now),
                CoupleMember.Create(c.Id, u2.Id, CoupleMemberRole.Partner, now));
            var req = CoupleDisconnectionRequest.Create(c.Id, u1.Id, $"Reason for disconnecting {i:D3}", now.AddMinutes(i));
            req.Respond(u2.Id, "Decline", approve: false, now.AddMinutes(i + 1));
            req.EscalateToAdmin();
            db.CoupleDisconnectionRequests.Add(req);
        }

        await db.SaveChangesAsync();

        var foodService = new FoodService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new StubRandomizer(),
            new PagingOptions(),
            clock);
        var foodItems = await foodService.ListItemsAsync(userA.Id, new FoodItemQuery(), CancellationToken.None);
        Assert.True(foodItems.IsSuccess);
        Assert.Equal(200, foodItems.Value!.Count);

        var piggyService = new PiggyBankService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new PiggyBankOptions()),
            clock);
        var piggyGoals = await piggyService.ListGoalsAsync(userA.Id, new PiggyBankGoalQuery(), CancellationToken.None);
        Assert.True(piggyGoals.IsSuccess);
        Assert.Equal(200, piggyGoals.Value!.Count);

        var datePlanService = new DatePlanService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new StubFileStorageService(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new DatePlannerOptions()),
            clock);
        var diaryNotes = await datePlanService.ListDiaryNotesAsync(userA.Id, plan.Id, CancellationToken.None);
        Assert.True(diaryNotes.IsSuccess);
        Assert.Equal(200, diaryNotes.Value!.Count);

        var coupleService = new CoupleService(
            db,
            Options.Create(new CoupleDisconnectionOptions()),
            clock,
            new NotificationWriter(db, clock),
            new AuditWriter(db, clock),
            new TransactionLockHelper(db),
            new StubRealtimeNotifier(),
            new StubFileStorageService(),
            new DbExceptionMapper());
        var pendingAdmin = await coupleService.GetPendingAdminDisconnectionRequestsAsync(CancellationToken.None);
        Assert.True(pendingAdmin.IsSuccess);
        Assert.Equal(200, pendingAdmin.Value!.Count);
    }
}
