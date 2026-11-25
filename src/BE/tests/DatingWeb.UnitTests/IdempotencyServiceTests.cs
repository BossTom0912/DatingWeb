using DatingWeb.Application.Common;
using DatingWeb.Infrastructure.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class IdempotencyServiceTests
{
    [Fact]
    public void ComputePayloadHash_CanonicalizesKeyOrder()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(ComputePayloadHash_CanonicalizesKeyOrder));
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var json1 = "{\"name\":\"Pizza\",\"amount\":100,\"note\":\"Friday\"}";
        var json2 = "{\"note\":\"Friday\",\"name\":\"Pizza\",\"amount\":100}";

        var hash1 = service.ComputePayloadHash(json1);
        var hash2 = service.ComputePayloadHash(json2);

        Assert.Equal(hash1, hash2);
        Assert.Equal(64, hash1.Length);
    }

    [Fact]
    public async Task CheckOrReplay_InvalidUuid_ReturnsValidationInvalidFormat()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckOrReplay_InvalidUuid_ReturnsValidationInvalidFormat));
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var result = await service.CheckOrReplayAsync(
            "not-a-valid-uuid",
            Guid.NewGuid(),
            "spin",
            null,
            "{}",
            _ => Task.FromResult(false));

        Assert.False(result.IsReplay);
        Assert.Equal(ApplicationResultStatus.ValidationError, result.ErrorStatus);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat, result.ErrorCode);
    }

    [Fact]
    public async Task CheckOrReplay_NewKey_ReturnsNoReplay()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckOrReplay_NewKey_ReturnsNoReplay));
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var key = Guid.NewGuid().ToString();
        var result = await service.CheckOrReplayAsync(
            key,
            Guid.NewGuid(),
            "spin",
            null,
            "{}",
            _ => Task.FromResult(false));

        Assert.False(result.IsReplay);
        Assert.Null(result.ErrorStatus);
    }

    [Fact]
    public async Task CheckOrReplay_SameKey_SamePayload_ReturnsReplay()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckOrReplay_SameKey_SamePayload_ReturnsReplay));
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var key = Guid.NewGuid().ToString();
        var actorUserId = Guid.NewGuid();
        var payload = "{\"amount\":50}";

        service.StageSnapshot(
            key,
            actorUserId,
            "ledger",
            "goal-123",
            payload,
            201,
            "{\"id\":\"tx-1\",\"amount\":50}");

        await dbContext.SaveChangesAsync();

        var result = await service.CheckOrReplayAsync(
            key,
            actorUserId,
            "ledger",
            "goal-123",
            payload,
            _ => Task.FromResult(false));

        Assert.True(result.IsReplay);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("{\"id\":\"tx-1\",\"amount\":50}", result.ResponseBodyJson);
    }

    [Fact]
    public async Task CheckOrReplay_SameKey_DifferentPayload_Returns409Conflict()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckOrReplay_SameKey_DifferentPayload_Returns409Conflict));
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var key = Guid.NewGuid().ToString();
        var actorUserId = Guid.NewGuid();

        service.StageSnapshot(
            key,
            actorUserId,
            "ledger",
            "goal-123",
            "{\"amount\":50}",
            201,
            "{\"id\":\"tx-1\"}");

        await dbContext.SaveChangesAsync();

        var result = await service.CheckOrReplayAsync(
            key,
            actorUserId,
            "ledger",
            "goal-123",
            "{\"amount\":100}", // Different payload!
            _ => Task.FromResult(false));

        Assert.False(result.IsReplay);
        Assert.Equal(ApplicationResultStatus.Conflict, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch, result.ErrorCode);
    }

    [Fact]
    public async Task CheckOrReplay_DisconnectedCouple_ReplayBlockedWith409()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckOrReplay_DisconnectedCouple_ReplayBlockedWith409));
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var key = Guid.NewGuid().ToString();
        var actorUserId = Guid.NewGuid();
        var payload = "{\"amount\":50}";

        service.StageSnapshot(
            key,
            actorUserId,
            "ledger",
            "goal-123",
            payload,
            201,
            "{\"id\":\"tx-1\"}");

        await dbContext.SaveChangesAsync();

        // Even with matching key and payload, if couple is disconnected (isReadOnlyCheck = true), replay is rejected
        var result = await service.CheckOrReplayAsync(
            key,
            actorUserId,
            "ledger",
            "goal-123",
            payload,
            _ => Task.FromResult(true)); // isReadOnly = true!

        Assert.False(result.IsReplay);
        Assert.Equal(ApplicationResultStatus.Conflict, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, result.ErrorCode);
    }

    [Fact]
    public void ComputePayloadHash_DecimalAndInteger_ProduceSameHash()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(ComputePayloadHash_DecimalAndInteger_ProduceSameHash));
        var service = new IdempotencyService(dbContext, new FakeTimeProvider());

        var jsonInt = "{\"amount\":100}";
        var jsonDec = "{\"amount\":100.00}";
        var jsonDecTrailing = "{\"amount\":100.0000}";

        var hashInt = service.ComputePayloadHash(jsonInt);
        var hashDec = service.ComputePayloadHash(jsonDec);
        var hashDecTrailing = service.ComputePayloadHash(jsonDecTrailing);

        Assert.Equal(hashInt, hashDec);
        Assert.Equal(hashInt, hashDecTrailing);
    }

    [Fact]
    public void ComputePayloadHash_TrimmedStrings_ProduceSameHash()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(ComputePayloadHash_TrimmedStrings_ProduceSameHash));
        var service = new IdempotencyService(dbContext, new FakeTimeProvider());

        var jsonWithSpaces = "{\"name\":\"  Dating App  \",\"tag\":\"  love  \"}";
        var jsonTrimmed = "{\"name\":\"Dating App\",\"tag\":\"love\"}";

        var hash1 = service.ComputePayloadHash(jsonWithSpaces);
        var hash2 = service.ComputePayloadHash(jsonTrimmed);

        Assert.Equal(hash1, hash2);
    }

    [Fact]
    public void ComputePayloadHash_DistinguishesNumberStringAndNull()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(ComputePayloadHash_DistinguishesNumberStringAndNull));
        var service = new IdempotencyService(dbContext, new FakeTimeProvider());

        var hashNumber = service.ComputePayloadHash("{\"val\":100}");
        var hashString = service.ComputePayloadHash("{\"val\":\"100\"}");
        var hashNull = service.ComputePayloadHash("{\"val\":null}");

        Assert.NotEqual(hashNumber, hashString);
        Assert.NotEqual(hashNumber, hashNull);
        Assert.NotEqual(hashString, hashNull);
    }

    [Fact]
    public void ComputePayloadHash_PreservesArrayOrder()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(ComputePayloadHash_PreservesArrayOrder));
        var service = new IdempotencyService(dbContext, new FakeTimeProvider());

        var hashArr1 = service.ComputePayloadHash("{\"items\":[1,2,3]}");
        var hashArr2 = service.ComputePayloadHash("{\"items\":[3,2,1]}");

        Assert.NotEqual(hashArr1, hashArr2);
    }

    [Fact]
    public async Task CheckOrReplay_EquivalentCanonicalPayload_ReplaysSnapshot()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckOrReplay_EquivalentCanonicalPayload_ReplaysSnapshot));
        var service = new IdempotencyService(dbContext, new FakeTimeProvider());

        var key = Guid.NewGuid().ToString();
        var actorUserId = Guid.NewGuid();

        // Staged with spaces and .00 decimal
        service.StageSnapshot(
            key,
            actorUserId,
            "dish",
            "c-1",
            "{\"amount\":100.00,\"title\":\"  Pho  \"}",
            201,
            "{\"id\":\"dish-1\"}");

        await dbContext.SaveChangesAsync();

        // Replayed with trimmed string, integer 100, reversed keys
        var result = await service.CheckOrReplayAsync(
            key,
            actorUserId,
            "dish",
            "c-1",
            "{\"title\":\"Pho\",\"amount\":100}",
            _ => Task.FromResult(false));

        Assert.True(result.IsReplay);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("{\"id\":\"dish-1\"}", result.ResponseBodyJson);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")] // Guid.Empty
    [InlineData("6ba7b810-9dad-11d1-80b4-00c04fd430c8")] // UUID v1
    [InlineData("6ba7b811-9dad-31d1-80b4-00c04fd430c8")] // UUID v3
    [InlineData("6ba7b814-9dad-51d1-80b4-00c04fd430c8")] // UUID v5
    [InlineData("invalid-not-a-uuid")]
    [InlineData("")]
    [InlineData("   ")]
    public void TryParseUuidV4_RejectsInvalidAndNonV4(string invalidKey)
    {
        var isValid = IdempotencyService.TryParseUuidV4(invalidKey, out var parsed);
        Assert.False(isValid);
        Assert.Equal(Guid.Empty, parsed);
    }

    [Fact]
    public void TryParseUuidV4_AcceptsValidV4()
    {
        var v4Guid = Guid.NewGuid();
        var isValid = IdempotencyService.TryParseUuidV4(v4Guid.ToString(), out var parsed);

        Assert.True(isValid);
        Assert.Equal(v4Guid, parsed);
    }

    [Fact]
    public void StageSnapshot_NonV4Key_ThrowsArgumentException()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(StageSnapshot_NonV4Key_ThrowsArgumentException));
        var service = new IdempotencyService(dbContext, new FakeTimeProvider());

        // Empty GUID (non v4)
        Assert.Throws<ArgumentException>(() =>
            service.StageSnapshot(
                Guid.Empty.ToString(),
                Guid.NewGuid(),
                "test",
                null,
                "{}",
                200,
                "{}"));
    }

    [Fact]
    public void IdempotencyReplayResult_Failure_MapsProperHttpStatusCodes()
    {
        var valResult = IdempotencyReplayResult.Failure(
            ApplicationResultStatus.ValidationError,
            ErrorCodes.ValidationRequired,
            "Validation failed");
        Assert.Equal(400, valResult.StatusCode);
        Assert.Equal(ApplicationResultStatus.ValidationError, valResult.ErrorStatus);

        var conflictResult = IdempotencyReplayResult.Failure(
            ApplicationResultStatus.Conflict,
            ErrorCodes.CommonConflict,
            "Conflict occurred");
        Assert.Equal(409, conflictResult.StatusCode);
        Assert.Equal(ApplicationResultStatus.Conflict, conflictResult.ErrorStatus);

        var serverErrorResult = IdempotencyReplayResult.Failure(
            ApplicationResultStatus.InternalServerError,
            ErrorCodes.CommonUnexpectedError,
            "Internal server error");
        Assert.Equal(500, serverErrorResult.StatusCode);
        Assert.Equal(ApplicationResultStatus.InternalServerError, serverErrorResult.ErrorStatus);

        var replayResult = IdempotencyReplayResult.Replay(204, string.Empty);
        Assert.True(replayResult.IsReplay);
        Assert.Equal(204, replayResult.StatusCode);
    }
}
