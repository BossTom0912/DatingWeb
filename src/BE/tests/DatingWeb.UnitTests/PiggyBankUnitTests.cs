using System.Text;
using System.Text.Json;
using DatingWeb.Api.Controllers;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.DatePlans;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.PiggyBank;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class PiggyBankUnitTests
{
    private static DatingWebDbContext CreateInMemoryDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private static PiggyBankService CreateService(
        DatingWebDbContext db,
        FakeTimeProvider clock,
        PiggyBankOptions? options = null)
    {
        return new PiggyBankService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new IdempotencyService(db, clock),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(options ?? new PiggyBankOptions()),
            clock);
    }

    private static async Task<(Guid UserA, Guid UserB, Guid CoupleId)> SeedActiveCoupleAsync(
        DatingWebDbContext db,
        DateTime now)
    {
        var userA = User.Create("a@example.com", "A@EXAMPLE.COM", "user_a", "USER_A", "hash", now);
        var userB = User.Create("b@example.com", "B@EXAMPLE.COM", "user_b", "USER_B", "hash", now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(
            UserProfile.Create(userA.Id, "Alice", "AURAA1", now),
            UserProfile.Create(userB.Id, "Bob", "AURAB2", now));

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));
        db.CoupleSettings.Add(CoupleSetting.Create(couple.Id));

        await db.SaveChangesAsync();
        return (userA.Id, userB.Id, couple.Id);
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

    private sealed class StubBodyDetectionFeature(bool canHaveBody) : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody { get; } = canHaveBody;
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
    }

    [Fact]
    public void DomainLedgerMath_ReconcilesSignedDeltasAcrossAllTransactionTypes()
    {
        var goalId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc);

        var t1 = PiggyBankTransaction.Create(goalId, userId, 1000.50m, PiggyBankTransactionType.Contribution, null, "Initial deposit", now, now);
        var t2 = PiggyBankTransaction.Create(goalId, userId, 200.25m, PiggyBankTransactionType.Withdrawal, null, "Coffee", now, now);
        var t3 = PiggyBankTransaction.Create(goalId, userId, 150.75m, PiggyBankTransactionType.Adjustment, PiggyBankAdjustmentDirection.Increase, "Bonus reconciliation", now, now);
        var t4 = PiggyBankTransaction.Create(goalId, userId, 50.50m, PiggyBankTransactionType.Adjustment, PiggyBankAdjustmentDirection.Decrease, "Rounding fix", now, now);

        Assert.Equal(1000.50m, t1.Amount);
        Assert.Equal(1000.50m, t1.GetSignedDelta());
        Assert.Equal(200.25m, t2.Amount);
        Assert.Equal(-200.25m, t2.GetSignedDelta());
        Assert.Equal(150.75m, t3.Amount);
        Assert.Equal(150.75m, t3.GetSignedDelta());
        Assert.Equal(50.50m, t4.Amount);
        Assert.Equal(-50.50m, t4.GetSignedDelta());

        // 1000.50 - 200.25 + 150.75 - 50.50 = 900.50
        Assert.Equal(900.50m, PiggyBankTransaction.ReconcileBalance([t1, t2, t3, t4]));

        Assert.Throws<InvalidOperationException>(() =>
            PiggyBankTransaction.Create(goalId, userId, 0m, PiggyBankTransactionType.Contribution, null, null, now, now));
        Assert.Throws<InvalidOperationException>(() =>
            PiggyBankTransaction.Create(goalId, userId, -10m, PiggyBankTransactionType.Withdrawal, null, null, now, now));
        Assert.Throws<InvalidOperationException>(() =>
            PiggyBankTransaction.Create(goalId, userId, 10m, PiggyBankTransactionType.Contribution, PiggyBankAdjustmentDirection.Increase, null, now, now));
        Assert.Throws<InvalidOperationException>(() =>
            PiggyBankTransaction.Create(goalId, userId, 10m, PiggyBankTransactionType.Adjustment, null, "Reason", now, now));
        Assert.Throws<InvalidOperationException>(() =>
            PiggyBankTransaction.Create(goalId, userId, 10m, PiggyBankTransactionType.Adjustment, PiggyBankAdjustmentDirection.Increase, "   ", now, now));
    }

    [Fact]
    public void DomainGoal_StatusTransitionsAndOptions_EnforceRulesStrictly()
    {
        var coupleId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc);

        var goal = PiggyBankGoal.Create(coupleId, "Japan Trip", 1000m, "USD", null, userId, now);
        Assert.Equal(0m, goal.CurrentAmount);
        Assert.Equal(PiggyBankGoalStatus.Active, goal.Status);

        // Over-target blocked by default
        Assert.Throws<InvalidOperationException>(() =>
            goal.ApplyTransaction(1200m, allowCompletedGoalTransaction: false, allowOverTargetContribution: false, now));

        // Exact target -> Completed
        goal.ApplyTransaction(1000m, allowCompletedGoalTransaction: false, allowOverTargetContribution: false, now);
        Assert.Equal(1000m, goal.CurrentAmount);
        Assert.Equal(PiggyBankGoalStatus.Completed, goal.Status);

        // Completed blocked when option is false
        Assert.Throws<InvalidOperationException>(() =>
            goal.ApplyTransaction(-100m, allowCompletedGoalTransaction: false, allowOverTargetContribution: false, now));

        // Completed allows withdrawal when option is true and preserves Completed status
        goal.ApplyTransaction(-400m, allowCompletedGoalTransaction: true, allowOverTargetContribution: false, now);
        Assert.Equal(600m, goal.CurrentAmount);
        Assert.Equal(PiggyBankGoalStatus.Completed, goal.Status);

        // Over-target allowed when option is true
        goal.ApplyTransaction(500m, allowCompletedGoalTransaction: true, allowOverTargetContribution: true, now);
        Assert.Equal(1100m, goal.CurrentAmount);
        Assert.Equal(PiggyBankGoalStatus.Completed, goal.Status);

        // Archive blocks all further mutations
        goal.Archive(now);
        Assert.Equal(PiggyBankGoalStatus.Archived, goal.Status);
        Assert.Throws<InvalidOperationException>(() =>
            goal.ApplyTransaction(10m, allowCompletedGoalTransaction: true, allowOverTargetContribution: true, now));
    }

    [Fact]
    public async Task ValidationAndOptions_DefaultAndEnabledOptions_EnforcedInService()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedActiveCoupleAsync(db, clock.GetUtcNow().UtcDateTime);

        var defaultSvc = CreateService(db, clock);

        // Invalid goal inputs
        Assert.Equal(ErrorCodes.ValidationRequired,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("   ", 100m, "VND"))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationMaxLength,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest(new string('A', 201), 100m, "VND"))).Error?.Code);
        Assert.Equal(ErrorCodes.PiggyAmountInvalid,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("Goal", 0m, "VND"))).Error?.Code);
        Assert.Equal(ErrorCodes.PiggyAmountInvalid,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("Goal", -50m, "VND"))).Error?.Code);
        Assert.Equal(ErrorCodes.PiggyAmountInvalid,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("Goal", 10.123m, "VND"))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("Goal", 100m, "vnd"))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat,
            (await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("Goal", 100m, "US"))).Error?.Code);

        // Create valid goal (Target = 1000)
        var created = await defaultSvc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("  Wedding Fund  ", 1000m, "USD", new DateOnly(2027, 6, 1)));
        Assert.True(created.IsSuccess);
        var goal = created.Value!;
        Assert.Equal("Wedding Fund", goal.Name);
        Assert.Equal(0m, goal.CurrentAmount);
        Assert.False(string.IsNullOrWhiteSpace(goal.RowVersion));

        // Invalid Base64 expectedRowVersion vs missing expectedRowVersion
        Assert.Equal(ErrorCodes.ValidationRequired,
            (await defaultSvc.UpdateGoalAsync(userA, goal.Id, new UpdatePiggyBankGoalRequest("Wedding", 1000m, "USD", null, "  "))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat,
            (await defaultSvc.UpdateGoalAsync(userA, goal.Id, new UpdatePiggyBankGoalRequest("Wedding", 1000m, "USD", null, "not-valid-base64!"))).Error?.Code);

        // Can change currency while 0 transactions exist
        var updatedCurrency = await defaultSvc.UpdateGoalAsync(userA, goal.Id, new UpdatePiggyBankGoalRequest("Wedding Fund", 1000m, "EUR", null, goal.RowVersion));
        Assert.True(updatedCurrency.IsSuccess);
        Assert.Equal("EUR", updatedCurrency.Value!.CurrencyCode);
        var v2 = updatedCurrency.Value.RowVersion;
        Assert.NotEqual(goal.RowVersion, v2);

        // Stale rowVersion rejected without retry
        var staleUpdate = await defaultSvc.UpdateGoalAsync(userA, goal.Id, new UpdatePiggyBankGoalRequest("Stale", 1000m, "EUR", null, goal.RowVersion));
        Assert.Equal(ApplicationResultStatus.Conflict, staleUpdate.Status);
        Assert.Equal(ErrorCodes.PiggyGoalConcurrencyConflict, staleUpdate.Error?.Code);

        // Transaction validation checks
        Assert.Equal(ErrorCodes.ValidationRequired,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, null, new CreatePiggyBankTransactionRequest(100m, "Contribution", null, null, v2))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, "not-uuid", new CreatePiggyBankTransactionRequest(100m, "Contribution", null, null, v2))).Error?.Code);
        Assert.Equal(ErrorCodes.PiggyAmountInvalid,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(), new CreatePiggyBankTransactionRequest(0m, "Contribution", null, null, v2))).Error?.Code);
        Assert.Equal(ErrorCodes.PiggyAmountInvalid,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(), new CreatePiggyBankTransactionRequest(-1m, "Withdrawal", null, null, v2))).Error?.Code);
        Assert.Equal(ErrorCodes.PiggyTransactionTypeInvalid,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(), new CreatePiggyBankTransactionRequest(10m, "Transfer", null, null, v2))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(), new CreatePiggyBankTransactionRequest(10m, "Contribution", "Increase", null, v2))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationRequired,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(), new CreatePiggyBankTransactionRequest(10m, "Adjustment", null, "Reason", v2))).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationRequired,
            (await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(), new CreatePiggyBankTransactionRequest(10m, "Adjustment", "Increase", "   ", v2))).Error?.Code);

        // Contribution of 800 -> Active, CurrentAmount = 800
        var tx1 = await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(800m, "Contribution", null, "First deposit", v2));
        Assert.True(tx1.IsSuccess);
        var v3 = tx1.Value!.Result.RowVersion;

        // Currency is now locked!
        var lockedCurrencyUpdate = await defaultSvc.UpdateGoalAsync(userA, goal.Id,
            new UpdatePiggyBankGoalRequest("Wedding Fund", 1000m, "USD", null, v3));
        Assert.Equal(ApplicationResultStatus.Conflict, lockedCurrencyUpdate.Status);
        Assert.Equal(ErrorCodes.PiggyGoalCurrencyLocked, lockedCurrencyUpdate.Error?.Code);

        // Same currency update is permitted
        var sameCurrencyUpdate = await defaultSvc.UpdateGoalAsync(userA, goal.Id,
            new UpdatePiggyBankGoalRequest("Wedding Fund Updated", 1000m, "EUR", null, v3));
        Assert.True(sameCurrencyUpdate.IsSuccess);
        var v4 = sameCurrencyUpdate.Value!.RowVersion;

        // Default AllowOverTargetContribution=false blocks 800 + 300 > 1000 for both Contribution & Adjustment Increase
        var overContrib = await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(300m, "Contribution", null, "Too much", v4));
        Assert.Equal(ErrorCodes.PiggyAmountExceedsTarget, overContrib.Error?.Code);

        var overAdj = await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(300m, "Adjustment", "Increase", "Too much adj", v4));
        Assert.Equal(ErrorCodes.PiggyAmountExceedsTarget, overAdj.Error?.Code);

        // Enabled AllowOverTargetContribution=true and AllowCompletedGoalTransaction=true
        var permissiveSvc = CreateService(db, clock, new PiggyBankOptions
        {
            AllowOverTargetContribution = true,
            AllowCompletedGoalTransaction = true
        });

        // 800 + 300 = 1100 -> Completed
        var overAllowed = await permissiveSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(300m, "Adjustment", "Increase", "Over target allowed", v4));
        Assert.True(overAllowed.IsSuccess);
        Assert.Equal(1100m, overAllowed.Value!.Result.CurrentAmount);
        Assert.Equal("Completed", overAllowed.Value.Result.Status);
        var v5 = overAllowed.Value.Result.RowVersion;

        // Default service blocks Completed goal transactions
        var completedBlocked = await defaultSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(100m, "Withdrawal", null, "Blocked by default", v5));
        Assert.Equal(ErrorCodes.PiggyGoalCompletedTransactionBlocked, completedBlocked.Error?.Code);

        // Permissive service allows withdrawal below target AND keeps Completed status!
        var withdrawOnCompleted = await permissiveSvc.CreateTransactionAsync(userA, goal.Id, Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(500m, "Withdrawal", null, "Withdraw below target", v5));
        Assert.True(withdrawOnCompleted.IsSuccess);
        Assert.Equal(600m, withdrawOnCompleted.Value!.Result.CurrentAmount);
        Assert.Equal("Completed", withdrawOnCompleted.Value.Result.Status);
    }

    [Fact]
    public async Task Controller_CreateTransaction_HandlesRawJsonInvalidDecimalAndReplayHeader()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedActiveCoupleAsync(db, clock.GetUtcNow().UtcDateTime);
        var svc = CreateService(db, clock);

        var created = await svc.CreateGoalAsync(userA, new CreatePiggyBankGoalRequest("Goal", 1000m, "VND"));
        var goal = created.Value!;

        var controller = new PiggyBankController(new StubCurrentUserService(userA), svc);

        // 1. Invalid decimal string in JSON -> 400 PIGGY_AMOUNT_INVALID
        var badDecimalBytes = Encoding.UTF8.GetBytes("""{"amount":"not-a-decimal","type":"Contribution","expectedRowVersion":"AAAA"}""");
        var ctx1 = new DefaultHttpContext();
        ctx1.Request.ContentType = "application/json";
        ctx1.Request.Body = new NonSeekableStream(badDecimalBytes);
        ctx1.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        ctx1.Request.Headers["Idempotency-Key"] = Guid.NewGuid().ToString();
        controller.ControllerContext = new ControllerContext { HttpContext = ctx1 };

        var badDecimalResult = await controller.CreateTransaction(goal.Id, CancellationToken.None);
        var badObj = Assert.IsType<ObjectResult>(badDecimalResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badObj.StatusCode);
        var badEnvelope = Assert.IsType<ApiResponse<PiggyBankTransactionResultResponse>>(badObj.Value);
        Assert.Equal(ErrorCodes.PiggyAmountInvalid, badEnvelope.Errors.Single().Code);

        // 2. Multiple Idempotency-Key headers -> 400 VALIDATION_INVALID_FORMAT
        var ctx2 = new DefaultHttpContext();
        ctx2.Request.Headers.Append("Idempotency-Key", Guid.NewGuid().ToString());
        ctx2.Request.Headers.Append("Idempotency-Key", Guid.NewGuid().ToString());
        controller.ControllerContext = new ControllerContext { HttpContext = ctx2 };

        var multiKeyResult = await controller.CreateTransaction(goal.Id, CancellationToken.None);
        var multiKeyObj = Assert.IsType<ObjectResult>(multiKeyResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, multiKeyObj.StatusCode);

        // 3. Valid create + replay sets X-Cache-Lookup: HIT-IDEMPOTENT and status 201
        var key = Guid.NewGuid().ToString();
        var payloadJson = JsonSerializer.Serialize(new
        {
            amount = 250m,
            type = "Contribution",
            note = "Test",
            expectedRowVersion = goal.RowVersion
        });

        var ctx3 = new DefaultHttpContext();
        ctx3.Request.ContentType = "application/json";
        ctx3.Request.Body = new NonSeekableStream(Encoding.UTF8.GetBytes(payloadJson));
        ctx3.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        ctx3.Request.Headers["Idempotency-Key"] = key;
        controller.ControllerContext = new ControllerContext { HttpContext = ctx3 };

        var createActionResult = await controller.CreateTransaction(goal.Id, CancellationToken.None);
        var createdObj = Assert.IsType<ObjectResult>(createActionResult.Result);
        Assert.Equal(StatusCodes.Status201Created, createdObj.StatusCode);

        var ctx4 = new DefaultHttpContext();
        ctx4.Request.ContentType = "application/json";
        ctx4.Request.Body = new NonSeekableStream(Encoding.UTF8.GetBytes(payloadJson));
        ctx4.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        ctx4.Request.Headers["Idempotency-Key"] = key;
        controller.ControllerContext = new ControllerContext { HttpContext = ctx4 };

        var replayActionResult = await controller.CreateTransaction(goal.Id, CancellationToken.None);
        var contentResult = Assert.IsType<ContentResult>(replayActionResult.Result);
        Assert.Equal(StatusCodes.Status201Created, contentResult.StatusCode);
        Assert.Equal("HIT-IDEMPOTENT", ctx4.Response.Headers["X-Cache-Lookup"].ToString());
    }

    private sealed class StubFileStorageService : IFileStorageService
    {
        public Task<UploadedFileDto> UploadAsync(Stream contentStream, string originalFileName, string contentType, FilePurpose purpose, Guid ownerUserId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<FileDownloadResult?> GetContentAsync(Guid fileId, Guid currentUserId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ValidateFileOwnershipAndPurposeAsync(Guid fileId, FilePurpose expectedPurpose, Guid expectedOwnerUserId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class CapturingRealtimeNotifier : IRealtimeCoupleNotifier
    {
        public List<(Guid[] UserIds, string EventType, object? Payload)> SentEvents { get; } = new();

        public Task NotifyUsersAsync(IEnumerable<Guid> userIds, string eventType, object? payload = null, CancellationToken cancellationToken = default)
        {
            SentEvents.Add((userIds.Distinct().ToArray(), eventType, payload));
            return Task.CompletedTask;
        }
    }

    private static (DatePlanService DatePlanService, PiggyBankService PiggyService, CapturingRealtimeNotifier Realtime) CreateIntegratedServices(
        DatingWebDbContext db,
        FakeTimeProvider clock)
    {
        var realtime = new CapturingRealtimeNotifier();
        var guard = new CoupleAccessGuard(db);
        var locks = new TransactionLockHelper(db);
        var audit = new AuditWriter(db, clock);
        var mapper = new DbExceptionMapper();
        var paging = new PagingOptions();

        var dpSvc = new DatePlanService(
            db,
            guard,
            locks,
            new StubFileStorageService(),
            audit,
            mapper,
            paging,
            Options.Create(new DatePlannerOptions()),
            clock,
            realtime);

        var piggySvc = new PiggyBankService(
            db,
            guard,
            locks,
            new IdempotencyService(db, clock),
            audit,
            mapper,
            paging,
            Options.Create(new PiggyBankOptions()),
            clock,
            realtime);

        return (dpSvc, piggySvc, realtime);
    }

    [Fact]
    public async Task DatePlanSync_AndStandaloneGoals_EnforceLifecycleReopenCurrencyAndCancelledWithdrawRules()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var (userA, userB, _) = await SeedActiveCoupleAsync(db, clock.GetUtcNow().UtcDateTime);
        var (dpSvc, piggySvc, realtime) = CreateIntegratedServices(db, clock);

        // 1. Standalone custom Piggy Bank goal (no Date Plan needed)
        var standaloneRes = await piggySvc.CreateGoalAsync(
            userA,
            new CreatePiggyBankGoalRequest("Quỹ du lịch riêng", 2_000_000m, "VND", new DateOnly(2027, 1, 1)),
            CancellationToken.None);
        Assert.True(standaloneRes.IsSuccess);
        Assert.Null(standaloneRes.Value!.DatePlanId);
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.PiggyBankChanged && e.UserIds.Contains(userB));

        // 2. Date Plan without budget -> does NOT create an empty Piggy Bank goal
        realtime.SentEvents.Clear();
        var noBudgetRes = await dpSvc.CreateAsync(
            userA,
            new CreateDatePlanRequest("Cà phê cuối tuần", PlannedAt: clock.GetUtcNow().UtcDateTime.AddDays(3)),
            CancellationToken.None);
        Assert.True(noBudgetRes.IsSuccess);
        Assert.Null(noBudgetRes.Value!.LinkedPiggyGoal);

        // 3. Date Plan "Đà Lạt" with BudgetAmount + multiple Locations -> auto-creates synchronized Piggy Bank goal
        realtime.SentEvents.Clear();
        var daLatPlannedAt = new DateTime(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);
        var createPlanRes = await dpSvc.CreateAsync(
            userA,
            new CreateDatePlanRequest(
                Title: "Đà Lạt",
                Description: "Chuyến đi 3 ngày",
                PlannedAt: daLatPlannedAt,
                LocationName: "Chợ Đà Lạt",
                BudgetAmount: 5_000_000m,
                CurrencyCode: "VND",
                Status: "Planned",
                Locations: ["Chợ Đà Lạt", "Hồ Xuân Hương"]),
            CancellationToken.None);
        Assert.True(createPlanRes.IsSuccess);
        var daLatPlan = createPlanRes.Value!;
        Assert.NotNull(daLatPlan.LinkedPiggyGoal);
        Assert.Equal(["Chợ Đà Lạt", "Hồ Xuân Hương"], daLatPlan.Locations);
        Assert.Equal(5_000_000m, daLatPlan.LinkedPiggyGoal!.TargetAmount);
        Assert.Equal("VND", daLatPlan.LinkedPiggyGoal.CurrencyCode);
        Assert.Equal("Active", daLatPlan.LinkedPiggyGoal.Status);
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.DatePlanChanged);
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.PiggyBankChanged);

        var linkedGoalId = daLatPlan.LinkedPiggyGoal.GoalId;
        var goalDetailRes = await piggySvc.GetGoalByIdAsync(userB, linkedGoalId, CancellationToken.None);
        Assert.True(goalDetailRes.IsSuccess);
        Assert.Equal(daLatPlan.Id, goalDetailRes.Value!.DatePlanId);
        Assert.Equal("Đà Lạt", goalDetailRes.Value.DatePlanTitle);
        Assert.Equal("Planned", goalDetailRes.Value.DatePlanStatus);

        // 4. Direct PUT / Archive on active-linked goal is blocked (Single Source of Truth on DatePlan)
        var directEditBlocked = await piggySvc.UpdateGoalAsync(
            userA,
            linkedGoalId,
            new UpdatePiggyBankGoalRequest("Đổi trực tiếp", 999m, "VND", null, goalDetailRes.Value.RowVersion),
            CancellationToken.None);
        Assert.False(directEditBlocked.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyGoalLinkedToActiveDatePlan, directEditBlocked.Error?.Code);

        var directArchiveBlocked = await piggySvc.ArchiveGoalAsync(userA, linkedGoalId, new ArchivePiggyBankGoalRequest(goalDetailRes.Value.RowVersion), CancellationToken.None);
        Assert.False(directArchiveBlocked.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyGoalLinkedToActiveDatePlan, directArchiveBlocked.Error?.Code);

        // 5. Normal ledger mechanics work -> reaching 5,000,000 completes the linked goal
        var tx1 = await piggySvc.CreateTransactionAsync(
            userB,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(5_000_000m, "Contribution", null, "Đóng đủ quỹ Đà Lạt", goalDetailRes.Value.RowVersion));
        Assert.True(tx1.IsSuccess);
        Assert.Equal("Completed", tx1.Value!.Result.Status);

        var planAfterComplete = await dpSvc.GetByIdAsync(userA, daLatPlan.Id, CancellationToken.None);
        Assert.Equal("Completed", planAfterComplete.Value!.LinkedPiggyGoal!.Status);

        // 6. Changing CurrencyCode OR clearing budget on DatePlan with existing transactions returns 409 conflict
        var currencyLockFail = await dpSvc.UpdateAsync(
            userA,
            daLatPlan.Id,
            new UpdateDatePlanRequest(
                Title: "Đà Lạt",
                PlannedAt: daLatPlannedAt,
                BudgetAmount: 5_000_000m,
                CurrencyCode: "USD"),
            CancellationToken.None);
        Assert.False(currencyLockFail.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyGoalCurrencyLocked, currencyLockFail.Error?.Code);

        var clearBudgetWithTxFail = await dpSvc.UpdateAsync(
            userA,
            daLatPlan.Id,
            new UpdateDatePlanRequest(
                Title: "Đà Lạt",
                PlannedAt: daLatPlannedAt,
                BudgetAmount: null,
                CurrencyCode: null),
            CancellationToken.None);
        Assert.False(clearBudgetWithTxFail.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyGoalHasTransactions, clearBudgetWithTxFail.Error?.Code);

        // 7. Raising budget reopens Completed goal -> Active cleanly!
        var raiseBudgetRes = await dpSvc.UpdateAsync(
            userA,
            daLatPlan.Id,
            new UpdateDatePlanRequest(
                Title: "Đà Lạt Mùa Hoa",
                PlannedAt: daLatPlannedAt.AddDays(1),
                BudgetAmount: 7_500_000m,
                CurrencyCode: "VND"),
            CancellationToken.None);
        Assert.True(raiseBudgetRes.IsSuccess);
        Assert.Equal("Active", raiseBudgetRes.Value!.LinkedPiggyGoal!.Status);
        Assert.Equal(7_500_000m, raiseBudgetRes.Value.LinkedPiggyGoal.TargetAmount);

        var reopenedGoal = await piggySvc.GetGoalByIdAsync(userA, linkedGoalId, CancellationToken.None);
        Assert.Equal("Đà Lạt Mùa Hoa", reopenedGoal.Value!.Name);
        Assert.Equal("Active", reopenedGoal.Value.Status);

        // Top up remaining 2,500,000 to hit Completed again, then Cancel the Date Plan
        var tx2 = await piggySvc.CreateTransactionAsync(
            userA,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(2_500_000m, "Contribution", null, "Bổ sung", reopenedGoal.Value.RowVersion));
        Assert.True(tx2.IsSuccess);
        Assert.Equal("Completed", tx2.Value!.Result.Status);

        var cancelPlanRes = await dpSvc.TransitionStatusAsync(
            userA,
            daLatPlan.Id,
            new TransitionDatePlanStatusRequest("Cancelled"),
            CancellationToken.None);
        Assert.True(cancelPlanRes.IsSuccess);

        // 8. When linked DatePlan is Cancelled, Withdrawal / Decrease is allowed on Completed goal, while Contribution remains blocked
        var goalForWithdraw = (await piggySvc.GetGoalByIdAsync(userA, linkedGoalId, CancellationToken.None)).Value!;
        var contribBlocked = await piggySvc.CreateTransactionAsync(
            userA,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(100_000m, "Contribution", null, "Cấm nạp", goalForWithdraw.RowVersion));
        Assert.False(contribBlocked.IsSuccess);
        Assert.Equal(ErrorCodes.PiggyGoalCompletedTransactionBlocked, contribBlocked.Error?.Code);

        var withdrawAfterCancel = await piggySvc.CreateTransactionAsync(
            userA,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(1_000_000m, "Withdrawal", null, "Hoàn quỹ vì hủy kèo", goalForWithdraw.RowVersion));
        Assert.True(withdrawAfterCancel.IsSuccess);
        Assert.Equal(6_500_000m, withdrawAfterCancel.Value!.Result.CurrentAmount);

        var decreaseAfterCancel = await piggySvc.CreateTransactionAsync(
            userB,
            linkedGoalId,
            Guid.NewGuid().ToString(),
            new CreatePiggyBankTransactionRequest(500_000m, "Adjustment", "Decrease", "Điều chỉnh giảm", withdrawAfterCancel.Value.Result.RowVersion));
        Assert.True(decreaseAfterCancel.IsSuccess);
        Assert.Equal(6_000_000m, decreaseAfterCancel.Value!.Result.CurrentAmount);

        // 9. Clearing budget on an unused linked goal (0 transactions) archives that goal cleanly
        var unusedPlanRes = await dpSvc.CreateAsync(
            userA,
            new CreateDatePlanRequest("Hẹn tối", PlannedAt: clock.GetUtcNow().UtcDateTime.AddDays(5), BudgetAmount: 1_000_000m, CurrencyCode: "VND"),
            CancellationToken.None);
        Assert.True(unusedPlanRes.IsSuccess);
        var unusedGoalId = unusedPlanRes.Value!.LinkedPiggyGoal!.GoalId;

        var clearUnusedRes = await dpSvc.UpdateAsync(
            userA,
            unusedPlanRes.Value.Id,
            new UpdateDatePlanRequest("Hẹn tối", PlannedAt: clock.GetUtcNow().UtcDateTime.AddDays(5), BudgetAmount: null, CurrencyCode: null),
            CancellationToken.None);
        Assert.True(clearUnusedRes.IsSuccess);
        Assert.Null(clearUnusedRes.Value!.LinkedPiggyGoal);

        var archivedUnusedGoal = await piggySvc.GetGoalByIdAsync(userA, unusedGoalId, CancellationToken.None);
        Assert.Equal("Archived", archivedUnusedGoal.Value!.Status);
    }
}
