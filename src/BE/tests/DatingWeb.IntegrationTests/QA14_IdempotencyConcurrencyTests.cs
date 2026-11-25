using System.Collections.Concurrent;
using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA14_IdempotencyConcurrencyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA14_IdempotencyConcurrencyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task QA14_ConcurrentRetry_SameKeySamePayload_ExactlyOneMutationCommittedAndFourReplays()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        var idempotencyKey = Guid.NewGuid().ToString();
        var operationName = "Couple.DisconnectionRequest";
        var fakeClock = new FakeTimeProvider();
        var now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        fakeClock.SetUtcNow(now);

        Guid actorUserId;
        Guid coupleId;

        // 1. Setup real couple and real user in test DB
        await using (var setupContext = new DatingWebDbContext(options))
        {
            var user = await TestUserHelper.CreateAndSaveUserAsync(setupContext, "qa14_actor");
            actorUserId = user.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(now), now);
            setupContext.Couples.Add(couple);

            var member = CoupleMember.Create(couple.Id, actorUserId, CoupleMemberRole.Owner, now);
            setupContext.CoupleMembers.Add(member);

            await setupContext.SaveChangesAsync();
            coupleId = couple.Id;
        }

        var payloadJson = $"{{\"coupleId\":\"{coupleId}\",\"reason\":\"Growing apart\"}}";
        var expectedResponseBody = $"{{\"status\":\"PendingPartnerApproval\",\"coupleId\":\"{coupleId}\"}}";

        var barrier = new Barrier(5);
        var mutationCount = 0;
        var replayCount = 0;
        var exceptions = new ConcurrentBag<Exception>();

        // 2. Launch 5 parallel workers with independent connections
        var tasks = Enumerable.Range(0, 5).Select(workerId => Task.Run(async () =>
        {
            try
            {
                await using var dbContext = new DatingWebDbContext(options);
                var idempotencyService = new IdempotencyService(dbContext, fakeClock);
                var lockHelper = new TransactionLockHelper(dbContext);
                var accessGuard = new CoupleAccessGuard(dbContext);
                var exceptionMapper = new DbExceptionMapper();

                // Synchronize all workers at the barrier
                barrier.SignalAndWait();

                // Step 1: Pre-check replay
                var firstCheck = await idempotencyService.CheckOrReplayAsync(
                    idempotencyKey,
                    actorUserId,
                    operationName,
                    coupleId.ToString(),
                    payloadJson,
                    async ct =>
                    {
                        var guard = await accessGuard.CheckAccessAsync(actorUserId, coupleId, CoupleAccessType.Write, ct);
                        return !guard.IsSuccess;
                    });

                if (firstCheck.IsReplay)
                {
                    Assert.Equal(201, firstCheck.StatusCode);
                    Assert.Equal(expectedResponseBody, firstCheck.ResponseBodyJson);
                    Interlocked.Increment(ref replayCount);
                    return;
                }

                // Step 2: Open transaction and acquire lock
                await using var tx = await dbContext.Database.BeginTransactionAsync();
                try
                {
                    await lockHelper.AcquireCoupleLockAsync(coupleId, CancellationToken.None);

                    // Double-check inside lock
                    var secondCheck = await idempotencyService.CheckOrReplayAsync(
                        idempotencyKey,
                        actorUserId,
                        operationName,
                        coupleId.ToString(),
                        payloadJson,
                        async ct =>
                        {
                            var guard = await accessGuard.CheckAccessAsync(actorUserId, coupleId, CoupleAccessType.Write, ct);
                            return !guard.IsSuccess;
                        });

                    if (secondCheck.IsReplay)
                    {
                        Assert.Equal(201, secondCheck.StatusCode);
                        Assert.Equal(expectedResponseBody, secondCheck.ResponseBodyJson);
                        Interlocked.Increment(ref replayCount);
                        await tx.RollbackAsync();
                        return;
                    }

                    // Perform real domain mutation
                    var disconnectRequest = CoupleDisconnectionRequest.Create(
                        coupleId,
                        actorUserId,
                        "Growing apart",
                        now);
                    dbContext.CoupleDisconnectionRequests.Add(disconnectRequest);

                    // Stage idempotency snapshot in same transaction
                    idempotencyService.StageSnapshot(
                        idempotencyKey,
                        actorUserId,
                        operationName,
                        coupleId.ToString(),
                        payloadJson,
                        201,
                        expectedResponseBody);

                    await dbContext.SaveChangesAsync();
                    await tx.CommitAsync();
                    Interlocked.Increment(ref mutationCount);
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    var mapped = exceptionMapper.Map(ex);
                    if (mapped.Code == ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch ||
                        mapped.Code == ErrorCodes.CommonConflict)
                    {
                        // Concurrency collision: retry check will now replay the committed snapshot
                        var retryCheck = await idempotencyService.CheckOrReplayAsync(
                            idempotencyKey,
                            actorUserId,
                            operationName,
                            coupleId.ToString(),
                            payloadJson,
                            _ => Task.FromResult(false));

                        if (retryCheck.IsReplay)
                        {
                            Assert.Equal(201, retryCheck.StatusCode);
                            Assert.Equal(expectedResponseBody, retryCheck.ResponseBodyJson);
                            Interlocked.Increment(ref replayCount);
                        }
                        else
                        {
                            exceptions.Add(new InvalidOperationException("Expected replay on collision retry, but got none."));
                        }
                    }
                    else
                    {
                        exceptions.Add(ex);
                    }
                }
            }
            catch (Exception ex)
            {
                exceptions.Add(ex);
            }
        }));

        await Task.WhenAll(tasks);

        // 3. Strict Assertions: No unexpected exceptions, exactly 1 mutation, exactly 4 replays
        Assert.Empty(exceptions);
        Assert.Equal(1, mutationCount);
        Assert.Equal(4, replayCount);

        // 4. Verify in test database: exactly one mutation record and one idempotency record exist
        await using var verifyContext = new DatingWebDbContext(options);
        var disconnectionCount = await verifyContext.CoupleDisconnectionRequests
            .CountAsync(r => r.CoupleId == coupleId);
        Assert.Equal(1, disconnectionCount);

        var scope = IdempotencyService.BuildScope(actorUserId, operationName, coupleId.ToString(), Guid.Parse(idempotencyKey));
        var idempotencyRecordCount = await verifyContext.IdempotencyRecords
            .CountAsync(r => r.KeyScope == scope);
        Assert.Equal(1, idempotencyRecordCount);
    }

    [Fact]
    public async Task QA14_SameKey_DifferentPayload_Returns409MismatchConflict()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var idempotencyKey = Guid.NewGuid().ToString();
        var operationName = "Couple.DisconnectionRequest";

        Guid actorUserId;
        await using (var setupContext = new DatingWebDbContext(options))
        {
            var user = await TestUserHelper.CreateAndSaveUserAsync(setupContext, "qa14_mismatch");
            actorUserId = user.Id;
        }

        // Initial mutation staged with payload A
        service.StageSnapshot(
            idempotencyKey,
            actorUserId,
            operationName,
            "resource-1",
            "{\"reason\":\"Reason A\"}",
            201,
            "{\"status\":\"Created\"}");

        await dbContext.SaveChangesAsync();

        // Second call with different payload B
        var result = await service.CheckOrReplayAsync(
            idempotencyKey,
            actorUserId,
            operationName,
            "resource-1",
            "{\"reason\":\"Reason B DIFFERENT\"}",
            _ => Task.FromResult(false));

        Assert.False(result.IsReplay);
        Assert.Equal(409, result.StatusCode);
        Assert.Equal(ApplicationResultStatus.Conflict, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch, result.ErrorCode);
    }

    [Fact]
    public async Task QA14_SameKey_DisconnectedCouple_BlocksReplayWith409()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var service = new IdempotencyService(dbContext, fakeClock);

        var idempotencyKey = Guid.NewGuid().ToString();
        var operationName = "Couple.DisconnectionRequest";
        var payload = "{\"reason\":\"Reason A\"}";

        Guid actorUserId;
        await using (var setupContext = new DatingWebDbContext(options))
        {
            var user = await TestUserHelper.CreateAndSaveUserAsync(setupContext, "qa14_blocked");
            actorUserId = user.Id;
        }

        // Initial snapshot saved
        service.StageSnapshot(
            idempotencyKey,
            actorUserId,
            operationName,
            "resource-1",
            payload,
            201,
            "{\"status\":\"Created\"}");

        await dbContext.SaveChangesAsync();

        // Attempt replay when couple is disconnected (isReadOnlyCheck returns true)
        var result = await service.CheckOrReplayAsync(
            idempotencyKey,
            actorUserId,
            operationName,
            "resource-1",
            payload,
            _ => Task.FromResult(true)); // Disconnected / read-only!

        Assert.False(result.IsReplay);
        Assert.Equal(409, result.StatusCode);
        Assert.Equal(ApplicationResultStatus.Conflict, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, result.ErrorCode);
    }
}
