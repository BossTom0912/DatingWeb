using System.Text;
using DatingWeb.Api.Controllers;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Food;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Food;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Food;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class FoodRouletteUnitTests
{
    private static DatingWebDbContext CreateInMemoryDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private sealed class StubRandomizer : IFoodRouletteRandomizer
    {
        public Func<int, int> Selector { get; set; } = _ => 0;
        public int CallCount { get; private set; }
        public int? LastCandidateCount { get; private set; }

        public int NextIndex(int candidateCount)
        {
            CallCount++;
            LastCandidateCount = candidateCount;
            return Selector(candidateCount);
        }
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

    private sealed class CapturingFoodService : IFoodService
    {
        public string? CapturedRawPayload { get; private set; }
        public SpinFoodRouletteRequest? CapturedSpinRequest { get; private set; }
        public string? CapturedIdempotencyKey { get; private set; }
        public int SpinCalls { get; private set; }
        public ApplicationResult<FoodRouletteSpinOutcome>? NextSpinResult { get; set; }

        public Task<ApplicationResult<IReadOnlyList<FoodCategoryResponse>>> GetCategoriesAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<IReadOnlyList<FoodItemResponse>>> ListItemsAsync(Guid userId, FoodItemQuery query, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<FoodItemResponse>> CreateItemAsync(Guid userId, CreateFoodItemRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<FoodItemResponse>> UpdateItemAsync(Guid userId, Guid foodItemId, UpdateFoodItemRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<bool>> DeleteItemAsync(Guid userId, Guid foodItemId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<FoodRouletteSpinOutcome>> SpinAsync(
            Guid userId,
            string? idempotencyKeyHeader,
            SpinFoodRouletteRequest request,
            string? rawPayloadJson = null,
            CancellationToken cancellationToken = default)
        {
            SpinCalls++;
            CapturedIdempotencyKey = idempotencyKeyHeader;
            CapturedSpinRequest = request;
            CapturedRawPayload = rawPayloadJson;
            return Task.FromResult(NextSpinResult!);
        }

        public Task<ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>> ListSpinsAsync(Guid userId, FoodRouletteSpinHistoryQuery query, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static FoodService CreateService(
        DatingWebDbContext db,
        FakeTimeProvider? clock = null,
        IFoodRouletteRandomizer? randomizer = null)
    {
        var effectiveClock = clock ?? new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        return new FoodService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new IdempotencyService(db, effectiveClock),
            new AuditWriter(db, effectiveClock),
            new DbExceptionMapper(),
            randomizer ?? new StubRandomizer(),
            new PagingOptions(),
            effectiveClock);
    }

    private static async Task<(User UserA, User UserB, Couple Couple)> SeedActiveCoupleAsync(
        DatingWebDbContext db,
        DateTime now,
        string prefix = "food")
    {
        var userA = User.Create($"{prefix}_a@example.com", $"{prefix}_A@EXAMPLE.COM", $"{prefix}_a", $"{prefix}_A", "hash", now);
        var userB = User.Create($"{prefix}_b@example.com", $"{prefix}_B@EXAMPLE.COM", $"{prefix}_b", $"{prefix}_B", "hash", now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(
            UserProfile.Create(userA.Id, "User A", "AURA_A1", now),
            UserProfile.Create(userB.Id, "User B", "AURA_B1", now));

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));

        await db.SaveChangesAsync();
        return (userA, userB, couple);
    }

    [Fact]
    public void DomainEntities_EnforceValidationAndSnapshots()
    {
        var now = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var coupleId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        Assert.Throws<InvalidOperationException>(() => FoodCategory.Create("  ", "Vietnamese"));
        Assert.Throws<InvalidOperationException>(() => FoodCategory.Create("VIET", new string('A', 121)));

        var item = FoodItem.Create(coupleId, "  Pho Bo  ", "  #FF5733  ", null, userId, now);
        Assert.Equal("Pho Bo", item.Name);
        Assert.Equal("#FF5733", item.Color);
        Assert.True(item.IsActive);
        Assert.False(item.IsDeleted);

        Assert.Throws<InvalidOperationException>(() => FoodItem.Create(coupleId, new string('X', 151), null, null, userId, now));
        Assert.Throws<InvalidOperationException>(() => FoodItem.Create(coupleId, "Bun", new string('#', 21), null, userId, now));

        item.SoftDelete(now.AddMinutes(1));
        Assert.True(item.IsDeleted);
        Assert.Throws<InvalidOperationException>(() => item.Update("New", null, null, true, now.AddMinutes(2)));

        Assert.Throws<InvalidOperationException>(() => FoodRouletteSpin.Create(coupleId, item.Id, "  ", userId, now, null));
        Assert.Throws<InvalidOperationException>(() => FoodRouletteSpin.Create(coupleId, item.Id, new string('A', 151), userId, now, null));
        Assert.Throws<InvalidOperationException>(() => FoodRouletteSpin.Create(coupleId, item.Id, "Pho", userId, now, new string('N', 501)));

        var spin = FoodRouletteSpin.Create(coupleId, item.Id, "  Pho Bo  ", userId, now, "  Lunch  ");
        Assert.Equal("Pho Bo", spin.SelectedFoodItemNameSnapshot);
        Assert.Equal("Lunch", spin.Note);
    }

    [Fact]
    public void CryptoRandomizer_ThrowsOnNonPositiveAndReturnsBoundedIndex()
    {
        var randomizer = new CryptoFoodRouletteRandomizer();
        Assert.Throws<ArgumentOutOfRangeException>(() => randomizer.NextIndex(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => randomizer.NextIndex(-3));

        for (var i = 0; i < 20; i++)
        {
            var idx = randomizer.NextIndex(4);
            Assert.InRange(idx, 0, 3);
        }
    }

    [Fact]
    public async Task GetCategoriesAsync_ReturnsOnlyActiveOrderedCategories()
    {
        await using var db = CreateInMemoryDbContext();
        var catB = FoodCategory.Create("SNACK", "Snacks", isActive: true);
        var catA = FoodCategory.Create("DINNER", "Dinner", isActive: true);
        var catInactive = FoodCategory.Create("HIDDEN", "Inactive Cat", isActive: false);
        db.FoodCategories.AddRange(catB, catA, catInactive);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var result = await service.GetCategoriesAsync();

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(2, result.Value!.Count);
        Assert.Equal(["DINNER", "SNACK"], result.Value.Select(c => c.Code).ToArray());
    }

    [Fact]
    public async Task CreateAndUpdateFoodItem_EnforcesTrimCaseInsensitiveUniquenessAndCategoryActive()
    {
        await using var db = CreateInMemoryDbContext();
        var now = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        var (userA, _, _) = await SeedActiveCoupleAsync(db, now, "c1");
        var (userC, _, _) = await SeedActiveCoupleAsync(db, now, "c2");

        var activeCat = FoodCategory.Create("MAIN", "Main Dish", true);
        var inactiveCat = FoodCategory.Create("OLD", "Old Dish", false);
        db.FoodCategories.AddRange(activeCat, inactiveCat);
        await db.SaveChangesAsync();

        var service = CreateService(db, clock);

        // Missing / too long / bad category validations
        var emptyName = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("   "));
        Assert.Equal(ApplicationResultStatus.ValidationError, emptyName.Status);
        Assert.Equal(ErrorCodes.ValidationRequired, emptyName.Error?.Code);

        var longName = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest(new string('A', 151)));
        Assert.Equal(ApplicationResultStatus.ValidationError, longName.Status);
        Assert.Equal(ErrorCodes.ValidationMaxLength, longName.Error?.Code);

        var missingCat = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Pho", null, Guid.NewGuid()));
        Assert.Equal(ApplicationResultStatus.NotFound, missingCat.Status);
        Assert.Equal(ErrorCodes.FoodCategoryNotFound, missingCat.Error?.Code);

        var inactiveCatResp = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Pho", null, inactiveCat.Id));
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, inactiveCatResp.Status);
        Assert.Equal(ErrorCodes.FoodCategoryInactive, inactiveCatResp.Error?.Code);

        // Valid create trims name & color
        var created = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("  Pho Bo  ", " #FFAA00 ", activeCat.Id));
        Assert.Equal(ApplicationResultStatus.Created, created.Status);
        Assert.Equal("Pho Bo", created.Value!.Name);
        Assert.Equal("#FFAA00", created.Value.Color);

        // Duplicate in same couple (different casing & padding)
        var dup = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("  PHO BO "));
        Assert.Equal(ApplicationResultStatus.Conflict, dup.Status);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, dup.Error?.Code);

        // Same name allowed in DIFFERENT couple
        var otherCouple = await service.CreateItemAsync(userC.Id, new CreateFoodItemRequest("pho bo"));
        Assert.Equal(ApplicationResultStatus.Created, otherCouple.Status);

        // Inactive (non-deleted) item STILL blocks duplicate name
        var deactivated = await service.UpdateItemAsync(userA.Id, created.Value.Id, new UpdateFoodItemRequest("pho bo", null, activeCat.Id, IsActive: false));
        Assert.True(deactivated.IsSuccess);
        Assert.False(deactivated.Value!.IsActive);

        var dupInactive = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Pho Bo"));
        Assert.Equal(ApplicationResultStatus.Conflict, dupInactive.Status);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, dupInactive.Error?.Code);

        // Soft-deleted item releases name for reuse
        var deleted = await service.DeleteItemAsync(userA.Id, created.Value.Id);
        Assert.Equal(ApplicationResultStatus.NoContent, deleted.Status);

        var recreated = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Pho Bo"));
        Assert.Equal(ApplicationResultStatus.Created, recreated.Status);
    }

    [Fact]
    public async Task ListItemsAsync_EnforcesSortWhitelistAndTypedFilters()
    {
        await using var db = CreateInMemoryDbContext();
        var now = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var (userA, _, _) = await SeedActiveCoupleAsync(db, now);
        var cat1 = FoodCategory.Create("C1", "Category 1", true);
        var cat2 = FoodCategory.Create("C2", "Category 2", true);
        db.FoodCategories.AddRange(cat1, cat2);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var item1 = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Banh Mi", null, cat1.Id))).Value!;
        var item2 = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Com Tam", null, cat2.Id))).Value!;
        await service.UpdateItemAsync(userA.Id, item2.Id, new UpdateFoodItemRequest("Com Tam", null, cat2.Id, false));

        var badSort = await service.ListItemsAsync(userA.Id, new FoodItemQuery { SortBy = "Name; DROP TABLE app.FoodItems" });
        Assert.Equal(ApplicationResultStatus.ValidationError, badSort.Status);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat, badSort.Error?.Code);

        var badDir = await service.ListItemsAsync(userA.Id, new FoodItemQuery { SortDirection = "sideways" });
        Assert.Equal(ApplicationResultStatus.ValidationError, badDir.Status);

        var activeCat1 = await service.ListItemsAsync(userA.Id, new FoodItemQuery { CategoryId = cat1.Id, IsActive = true });
        Assert.True(activeCat1.IsSuccess);
        Assert.Single(activeCat1.Value!);
        Assert.Equal(item1.Id, activeCat1.Value![0].Id);
    }

    [Fact]
    public async Task SpinAsync_UsesInjectedRandomizerOverEligibleSet_EmptyReturnsConflict_AndPreservesSnapshotHistory()
    {
        await using var db = CreateInMemoryDbContext();
        var t0 = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(t0));
        var randomizer = new StubRandomizer();

        var (userA, userB, _) = await SeedActiveCoupleAsync(db, t0, "spin");
        var (userC, _, _) = await SeedActiveCoupleAsync(db, t0, "other");

        var catMain = FoodCategory.Create("MAIN", "Main", true);
        var catDrink = FoodCategory.Create("DRINK", "Drink", true);
        db.FoodCategories.AddRange(catMain, catDrink);
        await db.SaveChangesAsync();

        var service = CreateService(db, clock, randomizer);

        // Empty spin -> FOOD_ROULETTE_EMPTY, no spin/idempotency written, randomizer not called
        var emptySpin = await service.SpinAsync(userA.Id, Guid.NewGuid().ToString(), new SpinFoodRouletteRequest());
        Assert.Equal(ApplicationResultStatus.Conflict, emptySpin.Status);
        Assert.Equal(ErrorCodes.FoodRouletteEmpty, emptySpin.Error?.Code);
        Assert.Equal(0, randomizer.CallCount);
        Assert.Empty(db.FoodRouletteSpins);
        Assert.Empty(db.IdempotencyRecords);

        // Seed mixed items: 2 eligible in catMain, 1 inactive in catMain, 1 deleted in catMain, 1 in catDrink, 1 in couple C
        var item1 = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Pho Bo", "#111111", catMain.Id))).Value!;
        clock.Advance(TimeSpan.FromSeconds(1));
        var item2 = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Bun Cha", "#222222", catMain.Id))).Value!;
        clock.Advance(TimeSpan.FromSeconds(1));
        var inactiveItem = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Inactive Dish", null, catMain.Id))).Value!;
        await service.UpdateItemAsync(userA.Id, inactiveItem.Id, new UpdateFoodItemRequest("Inactive Dish", null, catMain.Id, false));
        clock.Advance(TimeSpan.FromSeconds(1));
        var deletedItem = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Deleted Dish", null, catMain.Id))).Value!;
        await service.DeleteItemAsync(userA.Id, deletedItem.Id);
        clock.Advance(TimeSpan.FromSeconds(1));
        var drinkItem = (await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Tra Sua", null, catDrink.Id))).Value!;
        await service.CreateItemAsync(userC.Id, new CreateFoodItemRequest("Other Couple Dish", null, catMain.Id));

        // Deterministic spin selecting index 1 -> Bun Cha out of 2 eligible candidates in catMain
        randomizer.Selector = _ => 1;
        var key1 = Guid.NewGuid().ToString();
        var spinResp = await service.SpinAsync(
            userA.Id,
            key1,
            new SpinFoodRouletteRequest(catMain.Id, "  Dinner time  "),
            "{\"categoryId\":\"" + catMain.Id + "\",\"note\":\"Dinner time\"}");

        Assert.True(spinResp.IsSuccess);
        Assert.False(spinResp.Value!.IsIdempotentReplay);
        Assert.Equal(1, randomizer.CallCount);
        Assert.Equal(2, randomizer.LastCandidateCount);
        Assert.Equal(item2.Id, spinResp.Value.Result.SelectedFoodItemId);
        Assert.Equal("Bun Cha", spinResp.Value.Result.SelectedFoodItemNameSnapshot);
        Assert.Equal(userA.Id, spinResp.Value.Result.SpunByUserId);

        // Replay with same key and different JSON formatting/order -> returns original winner without re-spinning
        var replayResp = await service.SpinAsync(
            userA.Id,
            key1,
            new SpinFoodRouletteRequest(catMain.Id, "Dinner time"),
            "{\"note\":\"  Dinner time  \",\"categoryId\":\"" + catMain.Id + "\"}");

        Assert.True(replayResp.IsSuccess);
        Assert.True(replayResp.Value!.IsIdempotentReplay);
        Assert.Equal(spinResp.Value.Result.SpinId, replayResp.Value.Result.SpinId);
        Assert.Equal(1, randomizer.CallCount); // Randomizer was NOT called again!
        Assert.Single(db.FoodRouletteSpins);

        // Same key with different payload -> conflict mismatch
        var mismatchResp = await service.SpinAsync(
            userA.Id,
            key1,
            new SpinFoodRouletteRequest(catDrink.Id, "Dinner time"),
            "{\"categoryId\":\"" + catDrink.Id + "\",\"note\":\"Dinner time\"}");
        Assert.Equal(ApplicationResultStatus.Conflict, mismatchResp.Status);
        Assert.Equal(ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch, mismatchResp.Error?.Code);

        // Out-of-range randomizer guard maps safely to InternalServerError without leaking or writing spin
        randomizer.Selector = _ => 99;
        var badRandResp = await service.SpinAsync(userB.Id, Guid.NewGuid().ToString(), new SpinFoodRouletteRequest(catDrink.Id));
        Assert.Equal(ApplicationResultStatus.InternalServerError, badRandResp.Status);
        Assert.Equal(ErrorCodes.CommonUnexpectedError, badRandResp.Error?.Code);
        Assert.Single(db.FoodRouletteSpins);

        // Rename & soft-delete winner -> spin history STILL keeps original snapshot "Bun Cha"!
        await service.UpdateItemAsync(userB.Id, item2.Id, new UpdateFoodItemRequest("Bun Cha Renamed", null, catMain.Id, true));
        await service.DeleteItemAsync(userB.Id, item2.Id);

        var history = await service.ListSpinsAsync(userB.Id, new FoodRouletteSpinHistoryQuery());
        Assert.True(history.IsSuccess);
        Assert.Equal(1, history.Value!.TotalItems);
        var record = history.Value.Items.Single();
        Assert.Equal(item2.Id, record.SelectedFoodItemId);
        Assert.Equal("Bun Cha", record.SelectedFoodItemNameSnapshot);
        Assert.Equal("User A", record.SpunByDisplayName);
        Assert.Equal("Dinner time", record.Note);
    }

    [Fact]
    public async Task FoodRouletteController_Spin_HandlesHttp2BodyDetectionReplayHeaderAndInvalidJson()
    {
        var userId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var spinId = Guid.NewGuid();
        var key = Guid.NewGuid().ToString();

        var service = new CapturingFoodService();
        var controller = new FoodRouletteController(new StubCurrentUserService(userId), service);

        // 1. Non-seekable stream with null ContentLength and CanHaveBody=true (HTTP/2 style)
        var jsonBytes = Encoding.UTF8.GetBytes($"{{\"categoryId\":\"{categoryId}\",\"note\":\"Friday\",\"selectedFoodItemId\":\"{Guid.NewGuid()}\"}}");
        var httpContext = new DefaultHttpContext();
        httpContext.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        httpContext.Request.ContentType = "application/json";
        httpContext.Request.ContentLength = null;
        httpContext.Request.Headers["Idempotency-Key"] = key;
        httpContext.Request.Body = new NonSeekableStream(jsonBytes);
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var expectedResult = new FoodRouletteSpinResultResponse(
            spinId, Guid.NewGuid(), itemId, "Pizza", userId, "Tom", DateTime.UtcNow, "Friday",
            new SelectedFoodItemSummary(itemId, "Pizza", "#FFF", categoryId));

        service.NextSpinResult = ApplicationResult<FoodRouletteSpinOutcome>.Success(new FoodRouletteSpinOutcome(expectedResult));

        var actionResult = await controller.Spin(CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var apiResp = Assert.IsType<ApiResponse<FoodRouletteSpinResultResponse>>(ok.Value);
        Assert.Equal(itemId, apiResp.Data!.SelectedFoodItemId);
        Assert.Equal(categoryId, service.CapturedSpinRequest!.CategoryId);
        Assert.Equal("Friday", service.CapturedSpinRequest.Note);
        Assert.Equal(key, service.CapturedIdempotencyKey);

        // 2. Malformed JSON -> 400 without calling service
        var badContext = new DefaultHttpContext();
        badContext.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(true));
        badContext.Request.ContentType = "application/json";
        badContext.Request.Headers["Idempotency-Key"] = key;
        badContext.Request.Body = new NonSeekableStream(Encoding.UTF8.GetBytes("{broken-json"));
        controller.ControllerContext = new ControllerContext { HttpContext = badContext };

        var badResult = await controller.Spin(CancellationToken.None);
        var objResult = Assert.IsType<ObjectResult>(badResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, objResult.StatusCode);
        Assert.Equal(1, service.SpinCalls);

        // 3. Idempotent replay sets X-Cache-Lookup: HIT-IDEMPOTENT
        var replayContext = new DefaultHttpContext();
        replayContext.Features.Set<IHttpRequestBodyDetectionFeature>(new StubBodyDetectionFeature(false));
        replayContext.Request.Headers["Idempotency-Key"] = key;
        controller.ControllerContext = new ControllerContext { HttpContext = replayContext };
        service.NextSpinResult = ApplicationResult<FoodRouletteSpinOutcome>.Success(
            new FoodRouletteSpinOutcome(expectedResult, IsIdempotentReplay: true, ReplayStatusCode: 200, ReplayBodyJson: "{\"success\":true}"));

        var replayResult = await controller.Spin(CancellationToken.None);
        var contentResult = Assert.IsType<ContentResult>(replayResult.Result);
        Assert.Equal(200, contentResult.StatusCode);
        Assert.Equal("HIT-IDEMPOTENT", replayContext.Response.Headers["X-Cache-Lookup"].ToString());
        Assert.Equal("{}", service.CapturedRawPayload);
    }

    [Fact]
    public async Task CreateAndUpdateFoodItem_RejectsEquivalentWhenExistingRowHasWhitespacePadding()
    {
        await using var db = CreateInMemoryDbContext();
        var now = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        var (userA, _, couple1) = await SeedActiveCoupleAsync(db, now, "pad1");
        var (userC, _, couple2) = await SeedActiveCoupleAsync(db, now, "pad2");

        // Simulate un-trimmed legacy rows in DB via reflection on FoodItem.Name
        var legacyActive = FoodItem.Create(couple1.Id, "Pho Bo", null, null, userA.Id, now);
        typeof(FoodItem).GetProperty(nameof(FoodItem.Name))!.SetValue(legacyActive, "  Pho Bo  ");

        var legacyInactive = FoodItem.Create(couple1.Id, "Bun Rieu", null, null, userA.Id, now);
        legacyInactive.Update("Bun Rieu", null, null, isActive: false, now);
        typeof(FoodItem).GetProperty(nameof(FoodItem.Name))!.SetValue(legacyInactive, "  Bun Rieu  ");

        var legacySoftDeleted = FoodItem.Create(couple1.Id, "Banh Cuon", null, null, userA.Id, now);
        typeof(FoodItem).GetProperty(nameof(FoodItem.Name))!.SetValue(legacySoftDeleted, "  Banh Cuon  ");
        legacySoftDeleted.SoftDelete(now);

        var otherCouplePadded = FoodItem.Create(couple2.Id, "Mi Quang", null, null, userC.Id, now);
        typeof(FoodItem).GetProperty(nameof(FoodItem.Name))!.SetValue(otherCouplePadded, "  Mi Quang  ");

        db.FoodItems.AddRange(legacyActive, legacyInactive, legacySoftDeleted, otherCouplePadded);
        await db.SaveChangesAsync();

        var service = CreateService(db, clock);

        var createDupActive = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("pho bo"));
        Assert.Equal(ApplicationResultStatus.Conflict, createDupActive.Status);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, createDupActive.Error?.Code);

        var createDupInactive = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("bun rieu"));
        Assert.Equal(ApplicationResultStatus.Conflict, createDupInactive.Status);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, createDupInactive.Error?.Code);

        var otherItem = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("Com Tam"));
        Assert.Equal(ApplicationResultStatus.Created, otherItem.Status);

        var updateDup = await service.UpdateItemAsync(userA.Id, otherItem.Value!.Id, new UpdateFoodItemRequest("  PHO BO  ", null, null, true));
        Assert.Equal(ApplicationResultStatus.Conflict, updateDup.Status);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, updateDup.Error?.Code);

        // Soft-deleted legacy item name can be reused, and Couple 2 name does not block Couple 1
        var reuseDeleted = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("banh cuon"));
        Assert.Equal(ApplicationResultStatus.Created, reuseDeleted.Status);

        var crossCoupleAllowed = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("mi quang"));
        Assert.Equal(ApplicationResultStatus.Created, crossCoupleAllowed.Status);

        // Tab/CRLF/Unicode whitespace-only names fail validation and internal whitespace is preserved cleanly
        var unicodeWsOnly = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("\t\r\n\u1680\u202F\u3000\u00A0"));
        Assert.Equal(ApplicationResultStatus.ValidationError, unicodeWsOnly.Status);
        Assert.Equal(ErrorCodes.ValidationRequired, unicodeWsOnly.Error?.Code);

        var internalTabItem = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("\u3000Bun\tCha\r\n"));
        Assert.Equal(ApplicationResultStatus.Created, internalTabItem.Status);
        Assert.Equal("Bun\tCha", internalTabItem.Value!.Name);

        var sameInternalTabDup = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("\t\u202FBUN\tCHA\u00A0"));
        Assert.Equal(ApplicationResultStatus.Conflict, sameInternalTabDup.Status);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, sameInternalTabDup.Error?.Code);

        var internalSpaceDistinct = await service.CreateItemAsync(userA.Id, new CreateFoodItemRequest("bun cha"));
        Assert.Equal(ApplicationResultStatus.Created, internalSpaceDistinct.Status);
    }

    [Fact]
    public async Task ListSpinsAndListItems_PreserveUtcKindWithoutHostTimezoneShift()
    {
        await using var db = CreateInMemoryDbContext();
        var t0Utc = new DateTime(2026, 11, 26, 4, 41, 48, 648, DateTimeKind.Utc).AddTicks(7181);
        var (userA, _, couple) = await SeedActiveCoupleAsync(db, t0Utc, "utc");

        var t0Unspecified = DateTime.SpecifyKind(t0Utc, DateTimeKind.Unspecified);
        var t1Unspecified = DateTime.SpecifyKind(t0Utc.AddMinutes(5), DateTimeKind.Unspecified);
        var t2Unspecified = DateTime.SpecifyKind(t0Utc.AddMinutes(10), DateTimeKind.Unspecified);

        var item = FoodItem.Create(couple.Id, "Pho Bo", "#FFFFFF", null, userA.Id, t0Unspecified);
        item.Update("Pho Bo", "#FFFFFF", null, isActive: true, t1Unspecified);
        var spin = FoodRouletteSpin.Create(couple.Id, item.Id, "Pho Bo", userA.Id, t2Unspecified, "UTC check");

        db.FoodItems.Add(item);
        db.FoodRouletteSpins.Add(spin);
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var itemsResult = await service.ListItemsAsync(userA.Id, new FoodItemQuery());
        Assert.True(itemsResult.IsSuccess);
        var returnedItem = Assert.Single(itemsResult.Value!);
        Assert.Equal(DateTimeKind.Utc, returnedItem.CreatedAt.Kind);
        Assert.Equal(t0Unspecified.Ticks, returnedItem.CreatedAt.Ticks);
        Assert.NotNull(returnedItem.UpdatedAt);
        Assert.Equal(DateTimeKind.Utc, returnedItem.UpdatedAt!.Value.Kind);
        Assert.Equal(t1Unspecified.Ticks, returnedItem.UpdatedAt!.Value.Ticks);

        var spinsResult = await service.ListSpinsAsync(userA.Id, new FoodRouletteSpinHistoryQuery());
        Assert.True(spinsResult.IsSuccess);
        var returnedSpin = Assert.Single(spinsResult.Value!.Items);
        Assert.Equal(DateTimeKind.Utc, returnedSpin.ResultAt.Kind);
        Assert.Equal(t2Unspecified.Ticks, returnedSpin.ResultAt.Ticks);
    }

    [Fact]
    public async Task ListSpinsAsync_HandlesLargePageOffsetOverflowGracefullyAndPreservesNormalPaging()
    {
        await using var db = CreateInMemoryDbContext();
        var now = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var (userA, _, couple) = await SeedActiveCoupleAsync(db, now, "pg");
        var item = FoodItem.Create(couple.Id, "Bun Bo", null, null, userA.Id, now);
        db.FoodItems.Add(item);

        for (var i = 0; i < 3; i++)
        {
            db.FoodRouletteSpins.Add(FoodRouletteSpin.Create(
                couple.Id, item.Id, "Bun Bo", userA.Id, now.AddMinutes(i), $"Spin {i}"));
        }
        await db.SaveChangesAsync();

        var service = CreateService(db);

        // Repro case: (107374184 - 1) * 20 overflows 32-bit int to -2147483636
        var overflowRepro = await service.ListSpinsAsync(userA.Id, new FoodRouletteSpinHistoryQuery
        {
            PageNumber = 107374184,
            PageSize = 20
        });
        Assert.True(overflowRepro.IsSuccess);
        Assert.Empty(overflowRepro.Value!.Items);
        Assert.Equal(107374184, overflowRepro.Value.PageNumber);
        Assert.Equal(20, overflowRepro.Value.PageSize);
        Assert.Equal(3, overflowRepro.Value.TotalItems);
        Assert.Equal(1, overflowRepro.Value.TotalPages);
        Assert.True(overflowRepro.Value.HasPreviousPage);
        Assert.False(overflowRepro.Value.HasNextPage);

        // Extreme max int pageNumber
        var maxPage = await service.ListSpinsAsync(userA.Id, new FoodRouletteSpinHistoryQuery
        {
            PageNumber = int.MaxValue,
            PageSize = 20
        });
        Assert.True(maxPage.IsSuccess);
        Assert.Empty(maxPage.Value!.Items);
        Assert.Equal(int.MaxValue, maxPage.Value.PageNumber);
        Assert.Equal(3, maxPage.Value.TotalItems);
        Assert.Equal(1, maxPage.Value.TotalPages);
        Assert.True(maxPage.Value.HasPreviousPage);
        Assert.False(maxPage.Value.HasNextPage);

        // Normal paging remains accurate
        var page1 = await service.ListSpinsAsync(userA.Id, new FoodRouletteSpinHistoryQuery { PageNumber = 1, PageSize = 2 });
        Assert.True(page1.IsSuccess);
        Assert.Equal(2, page1.Value!.Items.Count);
        Assert.Equal(3, page1.Value.TotalItems);
        Assert.Equal(2, page1.Value.TotalPages);
        Assert.False(page1.Value.HasPreviousPage);
        Assert.True(page1.Value.HasNextPage);

        var page2 = await service.ListSpinsAsync(userA.Id, new FoodRouletteSpinHistoryQuery { PageNumber = 2, PageSize = 2 });
        Assert.True(page2.IsSuccess);
        Assert.Single(page2.Value!.Items);
        Assert.True(page2.Value.HasPreviousPage);
        Assert.False(page2.Value.HasNextPage);
    }
}
