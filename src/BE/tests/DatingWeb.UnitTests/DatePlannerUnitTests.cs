using System.Text;
using System.Text.Json;
using DatingWeb.Api.Controllers;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.DatePlans;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class DatePlannerUnitTests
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

    private sealed class TestDoubleFileStorageService : IFileStorageService
    {
        public int ValidateCalls { get; private set; }
        public Guid? LastValidatedFileId { get; private set; }
        public FilePurpose? LastValidatedPurpose { get; private set; }
        public Guid? LastValidatedOwnerId { get; private set; }
        public FileOperationException? ExceptionToThrow { get; set; }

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
        {
            ValidateCalls++;
            LastValidatedFileId = fileId;
            LastValidatedPurpose = expectedPurpose;
            LastValidatedOwnerId = expectedOwnerUserId;

            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class CapturingDatePlanService : IDatePlanService
    {
        public CompleteDatePlanChecklistItemRequest? CapturedCompleteRequest { get; private set; }
        public int CompleteCalls { get; private set; }

        public Task<ApplicationResult<PagedResult<DatePlanSummaryResponse>>> ListAsync(Guid userId, DatePlanQuery query, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDetailResponse>> GetByIdAsync(Guid userId, Guid datePlanId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDetailResponse>> CreateAsync(Guid userId, CreateDatePlanRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDetailResponse>> UpdateAsync(Guid userId, Guid datePlanId, UpdateDatePlanRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDetailResponse>> TransitionStatusAsync(Guid userId, Guid datePlanId, TransitionDatePlanStatusRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanActivityResponse>> AddActivityAsync(Guid userId, Guid datePlanId, CreateDatePlanActivityRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanActivityResponse>> UpdateActivityAsync(Guid userId, Guid datePlanId, Guid activityId, UpdateDatePlanActivityRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<bool>> DeleteActivityAsync(Guid userId, Guid datePlanId, Guid activityId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanChecklistItemResponse>> AddChecklistItemAsync(Guid userId, Guid datePlanId, CreateDatePlanChecklistItemRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanChecklistItemResponse>> UpdateChecklistItemAsync(Guid userId, Guid datePlanId, Guid itemId, UpdateDatePlanChecklistItemRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<bool>> DeleteChecklistItemAsync(Guid userId, Guid datePlanId, Guid itemId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<DatePlanChecklistItemResponse>> CompleteChecklistItemAsync(
            Guid userId,
            Guid datePlanId,
            Guid itemId,
            CompleteDatePlanChecklistItemRequest? request,
            CancellationToken cancellationToken = default)
        {
            CompleteCalls++;
            CapturedCompleteRequest = request;
            return Task.FromResult(ApplicationResult<DatePlanChecklistItemResponse>.Success(
                new DatePlanChecklistItemResponse(itemId, datePlanId, "Test", request?.IsCompleted ?? true, DateTime.UtcNow, 0, 100)));
        }

        public Task<ApplicationResult<IReadOnlyList<DatePlanDiaryNoteResponse>>> ListDiaryNotesAsync(Guid userId, Guid datePlanId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDiaryNoteResponse>> GetDiaryNoteByIdAsync(Guid userId, Guid datePlanId, Guid noteId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDiaryNoteResponse>> CreateDiaryNoteAsync(Guid userId, Guid datePlanId, CreateDatePlanDiaryNoteRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<DatePlanDiaryNoteResponse>> UpdateDiaryNoteAsync(Guid userId, Guid datePlanId, Guid noteId, UpdateDatePlanDiaryNoteRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ApplicationResult<bool>> DeleteDiaryNoteAsync(Guid userId, Guid datePlanId, Guid noteId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static DatePlanService CreateService(
        DatingWebDbContext db,
        FakeTimeProvider clock,
        IFileStorageService? fileStorage = null)
    {
        return new DatePlanService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            fileStorage ?? new TestDoubleFileStorageService(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new DatePlannerOptions { TimeZoneId = "Asia/Ho_Chi_Minh" }),
            clock);
    }

    private static async Task<(Guid UserAId, Guid UserBId, Guid CoupleId)> SeedCoupleAsync(
        DatingWebDbContext db,
        bool allowPartnerEditDatePlan = true)
    {
        var userA = User.Create("a@example.com", "A@EXAMPLE.COM", "user_a", "USER_A", "hash", DateTime.UtcNow);
        var userB = User.Create("b@example.com", "B@EXAMPLE.COM", "user_b", "USER_B", "hash", DateTime.UtcNow);
        var couple = Couple.Create(new DateOnly(2025, 1, 1), DateTime.UtcNow);
        var memberA = CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, DateTime.UtcNow);
        var memberB = CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, DateTime.UtcNow);
        var setting = CoupleSetting.Create(couple.Id);
        if (!allowPartnerEditDatePlan)
        {
            typeof(CoupleSetting).GetProperty(nameof(CoupleSetting.AllowPartnerEditDatePlan))!
                .SetValue(setting, false);
        }

        db.Users.AddRange(userA, userB);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(memberA, memberB);
        db.CoupleSettings.Add(setting);
        await db.SaveChangesAsync();

        return (userA.Id, userB.Id, couple.Id);
    }

    [Theory]
    [InlineData(DatePlanStatus.Draft, DatePlanStatus.Planned, true)]
    [InlineData(DatePlanStatus.Draft, DatePlanStatus.Cancelled, true)]
    [InlineData(DatePlanStatus.Draft, DatePlanStatus.Archived, true)]
    [InlineData(DatePlanStatus.Draft, DatePlanStatus.Done, false)]
    [InlineData(DatePlanStatus.Draft, DatePlanStatus.Draft, false)]
    [InlineData(DatePlanStatus.Planned, DatePlanStatus.Done, true)]
    [InlineData(DatePlanStatus.Planned, DatePlanStatus.Cancelled, true)]
    [InlineData(DatePlanStatus.Planned, DatePlanStatus.Archived, true)]
    [InlineData(DatePlanStatus.Planned, DatePlanStatus.Draft, false)]
    [InlineData(DatePlanStatus.Done, DatePlanStatus.Archived, true)]
    [InlineData(DatePlanStatus.Done, DatePlanStatus.Planned, false)]
    [InlineData(DatePlanStatus.Done, DatePlanStatus.Cancelled, false)]
    [InlineData(DatePlanStatus.Cancelled, DatePlanStatus.Archived, true)]
    [InlineData(DatePlanStatus.Cancelled, DatePlanStatus.Done, false)]
    [InlineData(DatePlanStatus.Cancelled, DatePlanStatus.Planned, false)]
    [InlineData(DatePlanStatus.Archived, DatePlanStatus.Draft, false)]
    [InlineData(DatePlanStatus.Archived, DatePlanStatus.Planned, false)]
    [InlineData(DatePlanStatus.Archived, DatePlanStatus.Done, false)]
    [InlineData(DatePlanStatus.Archived, DatePlanStatus.Cancelled, false)]
    [InlineData(DatePlanStatus.Archived, DatePlanStatus.Archived, false)]
    public void DatePlan_StateMachine_MatchesApprovedD05Matrix(
        DatePlanStatus from,
        DatePlanStatus to,
        bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, DatePlan.CanTransitionTo(from, to));
    }

    [Fact]
    public void DatePlannerOptions_ResolvesAsiaHoChiMinh_AndRejectsInvalidTimeZone()
    {
        var validOptions = new DatePlannerOptions { TimeZoneId = "Asia/Ho_Chi_Minh" };
        Assert.True(validOptions.TryResolveTimeZone(out var tz));
        Assert.NotNull(tz);

        var invalidOptions = new DatePlannerOptions { TimeZoneId = "Invalid/NonExistent_Zone" };
        Assert.False(invalidOptions.TryResolveTimeZone(out _));
    }

    [Fact]
    public void PlannedAtJsonConverter_NormalizesOffsetAndUtcWithoutHostTimezoneShift_AndRejectsNonIsoFormats()
    {
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        // CreateDatePlanRequest & UpdateDatePlanRequest accept offset, Z, fractional Z, and offsetless ISO datetime (assumed UTC)
        var req1 = JsonSerializer.Deserialize<CreateDatePlanRequest>(
            """{"title":"Dinner","plannedAt":"2026-12-25T23:30:00+07:00"}""",
            jsonOptions)!;
        Assert.NotNull(req1.PlannedAt);
        Assert.Equal(DateTimeKind.Utc, req1.PlannedAt!.Value.Kind);
        Assert.Equal(new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc), req1.PlannedAt.Value);

        var req2 = JsonSerializer.Deserialize<CreateDatePlanRequest>(
            """{"title":"Dinner","plannedAt":"2026-12-25T16:30:00"}""",
            jsonOptions)!;
        Assert.Equal(DateTimeKind.Utc, req2.PlannedAt!.Value.Kind);
        Assert.Equal(new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc), req2.PlannedAt.Value);

        var reqZ = JsonSerializer.Deserialize<UpdateDatePlanRequest>(
            """{"title":"Dinner","plannedAt":"2026-12-25T16:30:00.250Z"}""",
            jsonOptions)!;
        Assert.Equal(DateTimeKind.Utc, reqZ.PlannedAt!.Value.Kind);
        Assert.Equal(new DateTime(2026, 12, 25, 16, 30, 0, 250, DateTimeKind.Utc), reqZ.PlannedAt.Value);

        // Reject time-only, slash dates, date-only, space separators, invalid calendar dates, and garbage on both Create & Update DTOs
        var invalidValues = new[]
        {
            "12:30:00",
            "01/02/2026",
            "2026-12-25",
            "2026-12-25 16:30:00",
            "2026-12-25T16:30:00.",
            "2026-02-30T10:00:00Z",
            "not-a-date"
        };

        foreach (var bad in invalidValues)
        {
            var payload = JsonSerializer.Serialize(new { title = "Dinner", plannedAt = bad });
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateDatePlanRequest>(payload, jsonOptions));
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateDatePlanRequest>(payload, jsonOptions));
        }
    }

    [Fact]
    public async Task CreateAndUpdate_BudgetValidation_EnforcesBothPresentOrBothNullAndValidValues()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);
        var plannedAt = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        // Unpaired budgetAmount or currencyCode -> 422
        var onlyAmount = await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, 100m, null));
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, onlyAmount.Status);

        var onlyCurrency = await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, null, "VND"));
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, onlyCurrency.Status);

        // Non-positive or >2 decimal places or lowercase/bad currency -> 422
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity,
            (await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, 0m, "VND"))).Status);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity,
            (await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, -50m, "VND"))).Status);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity,
            (await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, 10.123m, "VND"))).Status);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity,
            (await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, 100m, "vnd"))).Status);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity,
            (await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, 100m, "US"))).Status);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity,
            (await svc.CreateAsync(userA, new CreateDatePlanRequest("T", null, plannedAt, null, 100m, "123"))).Status);

        // Valid budget round-trip & null budget round-trip
        var okBudget = await svc.CreateAsync(userA, new CreateDatePlanRequest("With Budget", null, plannedAt, null, 350000.25m, "VND"));
        Assert.True(okBudget.IsSuccess);
        Assert.Equal(350000.25m, okBudget.Value!.BudgetAmount);
        Assert.Equal("VND", okBudget.Value.CurrencyCode);

        var okNull = await svc.CreateAsync(userA, new CreateDatePlanRequest("No Budget", null, plannedAt, null, null, null));
        Assert.True(okNull.IsSuccess);
        Assert.Null(okNull.Value!.BudgetAmount);
        Assert.Null(okNull.Value.CurrencyCode);
    }

    [Fact]
    public async Task ActivityValidation_RejectsStartAtEndAtOvernightAndNonHhMmSsFormats()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);

        var plan = (await svc.CreateAsync(userA, new CreateDatePlanRequest(
            "Movie Night", null, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc)))).Value!;

        // Deprecated startAt / endAt MUST be explicitly rejected, NEVER silently truncated
        var withStartAt = await svc.AddActivityAsync(userA, plan.Id,
            new CreateDatePlanActivityRequest("Dinner", "18:00:00", "19:00:00", StartAt: "2026-12-01T18:00:00Z"));
        Assert.Equal(ApplicationResultStatus.ValidationError, withStartAt.Status);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat, withStartAt.Error?.Code);

        var withEndAt = await svc.AddActivityAsync(userA, plan.Id,
            new CreateDatePlanActivityRequest("Dinner", "18:00:00", "19:00:00", EndAt: "2026-12-01T19:00:00Z"));
        Assert.Equal(ApplicationResultStatus.ValidationError, withEndAt.Status);

        // Non-HH:mm:ss formats rejected
        Assert.Equal(ApplicationResultStatus.ValidationError,
            (await svc.AddActivityAsync(userA, plan.Id, new CreateDatePlanActivityRequest("Dinner", "18:00"))).Status);
        Assert.Equal(ApplicationResultStatus.ValidationError,
            (await svc.AddActivityAsync(userA, plan.Id, new CreateDatePlanActivityRequest("Dinner", "25:00:00"))).Status);
        Assert.Equal(ApplicationResultStatus.ValidationError,
            (await svc.AddActivityAsync(userA, plan.Id, new CreateDatePlanActivityRequest("Dinner", "18:00:00", "24:00:00"))).Status);

        // Overnight activity (endTime < startTime) rejected
        var overnight = await svc.AddActivityAsync(userA, plan.Id,
            new CreateDatePlanActivityRequest("Late Walk", "22:00:00", "01:30:00"));
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, overnight.Status);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, overnight.Error?.Code);

        // Valid equal start/end and valid range accepted
        var sameTime = await svc.AddActivityAsync(userA, plan.Id,
            new CreateDatePlanActivityRequest("Toast", "23:59:59", "23:59:59"));
        Assert.True(sameTime.IsSuccess);
        Assert.Equal("23:59:59", sameTime.Value!.StartTime);
        Assert.Equal("23:59:59", sameTime.Value.EndTime);
    }

    [Fact]
    public async Task ChecklistTitleMappingAndProgressRounding_WorkAsSpecified()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);

        var plan = (await svc.CreateAsync(userA, new CreateDatePlanRequest(
            "Checklist Plan", null, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc)))).Value!;
        Assert.Equal(0, plan.ProgressPercent);

        // Conflicting title vs text rejected
        var conflict = await svc.AddChecklistItemAsync(userA, plan.Id,
            new CreateDatePlanChecklistItemRequest(Title: "Buy flowers", Text: "Buy tickets"));
        Assert.Equal(ApplicationResultStatus.ValidationError, conflict.Status);

        // Create via title & text alias, mapped to DatePlanChecklistItem.Text
        var i1 = (await svc.AddChecklistItemAsync(userA, plan.Id, new CreateDatePlanChecklistItemRequest(Title: "Buy tickets"))).Value!;
        var i2 = (await svc.AddChecklistItemAsync(userA, plan.Id, new CreateDatePlanChecklistItemRequest(Text: "Book table"))).Value!;
        var i3 = (await svc.AddChecklistItemAsync(userA, plan.Id, new CreateDatePlanChecklistItemRequest(Title: "Charge camera"))).Value!;

        var persisted1 = await db.DatePlanChecklistItems.AsNoTracking().SingleAsync(i => i.Id == i1.Id);
        Assert.Equal("Buy tickets", persisted1.Text);

        // 1/3 -> 33%, 2/3 -> 67%, 3/3 -> 100%
        var c1 = (await svc.CompleteChecklistItemAsync(userA, plan.Id, i1.Id, new CompleteDatePlanChecklistItemRequest(true))).Value!;
        Assert.Equal((byte)33, c1.ProgressPercent);

        var c2 = (await svc.CompleteChecklistItemAsync(userA, plan.Id, i2.Id, null)).Value!; // toggle false -> true
        Assert.True(c2.IsCompleted);
        Assert.Equal((byte)67, c2.ProgressPercent);

        var c3 = (await svc.CompleteChecklistItemAsync(userA, plan.Id, i3.Id, new CompleteDatePlanChecklistItemRequest(true))).Value!;
        Assert.Equal((byte)100, c3.ProgressPercent);

        // Delete all items -> progress resets to 0
        Assert.True((await svc.DeleteChecklistItemAsync(userA, plan.Id, i1.Id)).IsSuccess);
        Assert.True((await svc.DeleteChecklistItemAsync(userA, plan.Id, i2.Id)).IsSuccess);
        Assert.True((await svc.DeleteChecklistItemAsync(userA, plan.Id, i3.Id)).IsSuccess);

        var detailAfterEmpty = (await svc.GetByIdAsync(userA, plan.Id)).Value!;
        Assert.Equal((byte)0, detailAfterEmpty.ProgressPercent);
    }

    [Fact]
    public async Task CoverFileAdapter_ValidatesOnlyOnNewOrChangedCover_AndPropagatesFileErrors()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        var (userA, userB, _) = await SeedCoupleAsync(db);
        var fileStub = new TestDoubleFileStorageService();
        var svc = CreateService(db, clock, fileStub);

        var cover1Id = Guid.NewGuid();
        var cover2Id = Guid.NewGuid();
        var plannedAt = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        var created = await svc.CreateAsync(userA, new CreateDatePlanRequest(
            "Picnic", null, plannedAt, null, null, null, cover1Id));
        Assert.True(created.IsSuccess);
        Assert.Equal(1, fileStub.ValidateCalls);
        Assert.Equal(cover1Id, fileStub.LastValidatedFileId);
        Assert.Equal(FilePurpose.DatePlanCover, fileStub.LastValidatedPurpose);
        Assert.Equal(userA, fileStub.LastValidatedOwnerId);

        // Partner B edits title/description keeping the SAME cover1Id -> does NOT re-check unattached ownership
        var updatedSameCover = await svc.UpdateAsync(userB, created.Value!.Id, new UpdateDatePlanRequest(
            "Picnic Updated", "Updated", plannedAt, null, null, null, cover1Id));
        Assert.True(updatedSameCover.IsSuccess);
        Assert.Equal(1, fileStub.ValidateCalls);

        // Changing to cover2Id triggers validation; simulated FileOperationException propagates cleanly
        fileStub.ExceptionToThrow = new FileOperationException(
            ApplicationResultStatus.UnprocessableEntity,
            ErrorCodes.FileAttachInvalidProvenance,
            "Cover belongs to another user.");

        var failedSwap = await svc.UpdateAsync(userB, created.Value.Id, new UpdateDatePlanRequest(
            "Picnic Swap", "Updated", plannedAt, null, null, null, cover2Id));
        Assert.False(failedSwap.IsSuccess);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, failedSwap.Status);
        Assert.Equal(ErrorCodes.FileAttachInvalidProvenance, failedSwap.Error?.Code);
    }

    [Fact]
    public async Task DatePlansController_CompleteChecklistItem_UsesBodyDetectionFeatureForHttp2UnknownLengthBody()
    {
        var userId = Guid.NewGuid();
        var planId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var fakeService = new CapturingDatePlanService();
        var controller = new DatePlansController(new StubCurrentUserService(userId), fakeService);

        // 1. Unknown Content-Length + no Transfer-Encoding + CanHaveBody = true -> reads explicit false
        var ctx1 = new DefaultHttpContext();
        ctx1.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        ctx1.Request.Protocol = "HTTP/2";
        ctx1.Request.ContentType = "application/json";
        ctx1.Request.Body = new NonSeekableStream(Encoding.UTF8.GetBytes("{\"isCompleted\":false}"));
        controller.ControllerContext = new ControllerContext { HttpContext = ctx1 };

        var r1 = await controller.CompleteChecklistItem(planId, itemId, CancellationToken.None);
        Assert.IsType<OkObjectResult>(r1.Result);
        Assert.NotNull(fakeService.CapturedCompleteRequest);
        Assert.False(fakeService.CapturedCompleteRequest!.IsCompleted);

        // 2. Malformed JSON with CanHaveBody = true -> 400 without calling service
        var callsBefore = fakeService.CompleteCalls;
        var ctx2 = new DefaultHttpContext();
        ctx2.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        ctx2.Request.ContentType = "application/json";
        ctx2.Request.Body = new NonSeekableStream(Encoding.UTF8.GetBytes("{invalid"));
        controller.ControllerContext = new ControllerContext { HttpContext = ctx2 };

        var r2 = await controller.CompleteChecklistItem(planId, itemId, CancellationToken.None);
        var badObj = Assert.IsType<ObjectResult>(r2.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badObj.StatusCode);
        Assert.Equal(callsBefore, fakeService.CompleteCalls);

        // 3. CanHaveBody = false -> passes null request (toggle)
        var ctx3 = new DefaultHttpContext();
        ctx3.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(false));
        controller.ControllerContext = new ControllerContext { HttpContext = ctx3 };

        var r3 = await controller.CompleteChecklistItem(planId, itemId, CancellationToken.None);
        Assert.IsType<OkObjectResult>(r3.Result);
        Assert.Null(fakeService.CapturedCompleteRequest);
    }

    [Fact]
    public async Task ListAsync_LocalTimezoneFilterWindow_AndDateOnlyExtremeBounds_WorkWithoutOverflow()
    {
        var tz = new DatePlannerOptions { TimeZoneId = "Asia/Ho_Chi_Minh" }.ResolveTimeZone();
        var utcPlan = new DateTime(2026, 12, 25, 17, 30, 0, DateTimeKind.Utc); // 2026-12-26 00:30:00 +07:00
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcPlan, tz));
        Assert.Equal(new DateOnly(2026, 12, 26), localDate);

        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);

        await svc.CreateAsync(userA, new CreateDatePlanRequest("Dec 25 Plan", null, new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc)));
        await svc.CreateAsync(userA, new CreateDatePlanRequest("Dec 26 Plan", null, utcPlan));

        var maxDateRes = await svc.ListAsync(userA, new DatePlanQuery { ToDate = DateOnly.MaxValue });
        Assert.True(maxDateRes.IsSuccess);
        Assert.Equal(2, maxDateRes.Value!.TotalItems);

        var minToMaxRes = await svc.ListAsync(userA, new DatePlanQuery { FromDate = DateOnly.MinValue, ToDate = DateOnly.MaxValue });
        Assert.True(minToMaxRes.IsSuccess);
        Assert.Equal(2, minToMaxRes.Value!.TotalItems);

        var dec25Only = await svc.ListAsync(userA, new DatePlanQuery { FromDate = new DateOnly(2026, 12, 25), ToDate = new DateOnly(2026, 12, 25) });
        Assert.True(dec25Only.IsSuccess);
        Assert.Equal(1, dec25Only.Value!.TotalItems);
        Assert.Equal("Dec 25 Plan", dec25Only.Value.Items.Single().Title);
    }

    [Fact]
    public async Task AuditSnapshots_IncludeDescriptionOnlyEditsForPlanAndActivity_WhileRedactingPrivateDiaryContent()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);
        var plannedAt = new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc);

        var plan = (await svc.CreateAsync(userA, new CreateDatePlanRequest(
            "Night Out",
            "Old plan description",
            plannedAt,
            "District 1",
            Status: "Planned"))).Value!;

        var updPlan = await svc.UpdateAsync(userA, plan.Id, new UpdateDatePlanRequest(
            "Night Out",
            "New plan description",
            plannedAt,
            "District 1"));
        Assert.True(updPlan.IsSuccess);
        Assert.Equal("New plan description", updPlan.Value!.Description);

        var planAudit = await db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityName == "DatePlan" && a.EntityId == plan.Id && a.Action == "DatePlan.Updated");
        Assert.Contains("Old plan description", planAudit.OldValueJson);
        Assert.Contains("New plan description", planAudit.NewValueJson);
        Assert.NotEqual(planAudit.OldValueJson, planAudit.NewValueJson);

        var activity = (await svc.AddActivityAsync(userA, plan.Id, new CreateDatePlanActivityRequest(
            "Dinner",
            "18:30:00",
            "20:00:00",
            "Old activity description",
            "Bistro",
            1))).Value!;

        var updAct = await svc.UpdateActivityAsync(userA, plan.Id, activity.Id, new UpdateDatePlanActivityRequest(
            "Dinner",
            "18:30:00",
            "20:00:00",
            "New activity description",
            "Bistro",
            1));
        Assert.True(updAct.IsSuccess);
        Assert.Equal("New activity description", updAct.Value!.Description);

        var actAudit = await db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityName == "DatePlanActivity" && a.EntityId == activity.Id && a.Action == "DatePlanActivity.Updated");
        Assert.Contains("Old activity description", actAudit.OldValueJson);
        Assert.Contains("New activity description", actAudit.NewValueJson);
        Assert.NotEqual(actAudit.OldValueJson, actAudit.NewValueJson);

        Assert.True((await svc.TransitionStatusAsync(userA, plan.Id, new TransitionDatePlanStatusRequest("Done"))).IsSuccess);
        var privDiary = (await svc.CreateDiaryNoteAsync(userA, plan.Id,
            new CreateDatePlanDiaryNoteRequest("SECRET_UNIT_PRIVATE_DIARY_TEXT", "Calm", "Private"))).Value!;

        var diaryAudit = await db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityName == "DatePlanDiaryNote" && a.EntityId == privDiary.Id && a.Action == "DatePlanDiaryNote.Created");
        Assert.DoesNotContain("SECRET_UNIT_PRIVATE_DIARY_TEXT", diaryAudit.NewValueJson ?? string.Empty);
    }

    [Fact]
    public async Task DatePlan_MultiLocation_CreateUpdateSearchAndLegacyFallback_WorkAtomically()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);
        var plannedAt = new DateTime(2026, 12, 20, 11, 30, 0, DateTimeKind.Utc);

        var created = await svc.CreateAsync(userA, new CreateDatePlanRequest(
            Title: "Đà Lạt",
            Description: "Lộ trình 3 điểm",
            PlannedAt: plannedAt,
            LocationName: null,
            Locations: ["  Chợ Đà Lạt  ", "Đồi Chè Cầu Đất", "   ", "Quảng Trường Lâm Viên"],
            BudgetAmount: 3500000m,
            CurrencyCode: "VND",
            Status: "Planned"));

        Assert.True(created.IsSuccess);
        Assert.Equal("Chợ Đà Lạt", created.Value!.LocationName);
        Assert.Equal(["Chợ Đà Lạt", "Đồi Chè Cầu Đất", "Quảng Trường Lâm Viên"], created.Value.Locations);

        // Search must match secondary locations stored in DatePlanLocations
        var secondarySearch = await svc.ListAsync(userA, new DatePlanQuery { Search = "Cầu Đất" });
        Assert.True(secondarySearch.IsSuccess);
        var summary = Assert.Single(secondarySearch.Value!.Items);
        Assert.Equal("Chợ Đà Lạt", summary.LocationName);
        Assert.Equal(["Chợ Đà Lạt", "Đồi Chè Cầu Đất", "Quảng Trường Lâm Viên"], summary.Locations);

        // Updating replaces ordered locations atomically
        var updated = await svc.UpdateAsync(userA, created.Value.Id, new UpdateDatePlanRequest(
            Title: "Đà Lạt v2",
            Description: "Đổi lộ trình",
            PlannedAt: plannedAt,
            LocationName: null,
            BudgetAmount: 3500000m,
            CurrencyCode: "VND",
            Locations: ["Hồ Xuân Hương", "Thung Lũng Tình Yêu"]));

        Assert.True(updated.IsSuccess);
        Assert.Equal("Hồ Xuân Hương", updated.Value!.LocationName);
        Assert.Equal(["Hồ Xuân Hương", "Thung Lũng Tình Yêu"], updated.Value.Locations);

        var persistedLocations = await db.DatePlanLocations
            .AsNoTracking()
            .Where(l => l.DatePlanId == created.Value.Id)
            .OrderBy(l => l.SortOrder)
            .Select(l => l.Name)
            .ToListAsync();
        Assert.Equal(["Hồ Xuân Hương", "Thung Lũng Tình Yêu"], persistedLocations);

        var oldSearch = await svc.ListAsync(userA, new DatePlanQuery { Search = "Cầu Đất" });
        Assert.Empty(oldSearch.Value!.Items);

        // Legacy single locationName without Locations array falls back cleanly
        var legacy = await svc.CreateAsync(userA, new CreateDatePlanRequest(
            Title: "Cafe Cuối Tuần",
            PlannedAt: plannedAt,
            LocationName: "Phúc Long"));
        Assert.True(legacy.IsSuccess);
        Assert.Equal("Phúc Long", legacy.Value!.LocationName);
        Assert.Equal(["Phúc Long"], legacy.Value.Locations);
    }

    [Fact]
    public async Task DatePlan_MultiLocation_ValidationLimits_ReturnExpectedErrors()
    {
        await using var db = CreateInMemoryDbContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero));
        var (userA, _, _) = await SeedCoupleAsync(db);
        var svc = CreateService(db, clock);
        var plannedAt = new DateTime(2026, 12, 20, 11, 30, 0, DateTimeKind.Utc);

        var tooMany = Enumerable.Range(1, 31).Select(i => $"Stop {i}").ToArray();
        var tooManyRes = await svc.CreateAsync(userA, new CreateDatePlanRequest(
            "Too Many Stops",
            PlannedAt: plannedAt,
            Locations: tooMany));
        Assert.False(tooManyRes.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, tooManyRes.Error?.Code);
        Assert.Equal("locations", tooManyRes.Error?.Field);

        var tooLongRes = await svc.CreateAsync(userA, new CreateDatePlanRequest(
            "Too Long Stop",
            PlannedAt: plannedAt,
            Locations: ["Valid Stop", new string('A', 251)]));
        Assert.False(tooLongRes.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationMaxLength, tooLongRes.Error?.Code);
        Assert.Equal("locations", tooLongRes.Error?.Field);
    }
}
