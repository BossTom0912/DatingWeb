using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA19_WriteRacingDisconnectTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA19_WriteRacingDisconnectTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task QA19_SharedWriteRacingDisconnect_LockOrderGuaranteesWriteBlockedWhenDisconnectWins()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        // 1. Setup active couple
        var coupleId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Guid userA;
        Guid userB;

        await using (var setupContext = new DatingWebDbContext(options))
        {
            var uA = await TestUserHelper.CreateAndSaveUserAsync(setupContext, "userA");
            var uB = await TestUserHelper.CreateAndSaveUserAsync(setupContext, "userB");
            userA = uA.Id;
            userB = uB.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(now), now);
            typeof(Couple).GetProperty(nameof(Couple.Id))!.SetValue(couple, coupleId);
            setupContext.Couples.Add(couple);

            var memberA = CoupleMember.Create(coupleId, userA, CoupleMemberRole.Owner, now);
            var memberB = CoupleMember.Create(coupleId, userB, CoupleMemberRole.Partner, now);
            setupContext.CoupleMembers.AddRange(memberA, memberB);
            await setupContext.SaveChangesAsync();
        }

        var disconnectLockAcquiredTcs = new TaskCompletionSource<bool>();
        var writeAttemptStartedTcs = new TaskCompletionSource<bool>();
        var writeCompletedTcs = new TaskCompletionSource<ApplicationResult<string>>();

        // Task 1: Disconnect transaction holding UPDLOCK on app.Couples
        var disconnectTask = Task.Run(async () =>
        {
            await using var disconnectContext = new DatingWebDbContext(options);
            await using var tx = await disconnectContext.Database.BeginTransactionAsync();

            // Lock couple row
            var couple = await disconnectContext.Couples
                .FromSqlRaw("SELECT * FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", coupleId)
                .SingleAsync();

            disconnectLockAcquiredTcs.SetResult(true);

            // Wait until write task has started and is waiting on lock
            await writeAttemptStartedTcs.Task;
            await Task.Delay(150); // Ensure write transaction is blocked in SQL Server lock wait

            // Disconnect couple
            couple.Disconnect(DateTime.UtcNow);
            await disconnectContext.SaveChangesAsync();
            await tx.CommitAsync();
        });

        // Task 2: Shared write racing disconnect via TransactionLockHelper
        var writeTask = Task.Run(async () =>
        {
            // Wait until disconnect holds the couple lock
            await disconnectLockAcquiredTcs.Task;

            await using var writeContext = new DatingWebDbContext(options);
            var lockHelper = new TransactionLockHelper(writeContext);

            // Signal that write attempt has started
            var lockAttemptTask = lockHelper.ExecuteWithCoupleLockAsync<string>(
                coupleId,
                async ct =>
                {
                    await Task.Yield();
                    return ApplicationResult<string>.Success("SharedWriteCommitted");
                });

            writeAttemptStartedTcs.SetResult(true);
            var result = await lockAttemptTask;
            writeCompletedTcs.SetResult(result);
        });

        await Task.WhenAll(disconnectTask, writeTask);

        var writeResult = await writeCompletedTcs.Task;

        // Verification:
        // 1. Shared write was rejected
        Assert.False(writeResult.IsSuccess);
        // 2. Error is 409 Conflict with COUPLE_DISCONNECTED_READONLY
        Assert.Equal(ApplicationResultStatus.Conflict, writeResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, writeResult.Error?.Code);

        // 3. Database status is Disconnected
        await using (var verifyContext = new DatingWebDbContext(options))
        {
            var couple = await verifyContext.Couples.SingleAsync(c => c.Id == coupleId);
            Assert.Equal(CoupleStatus.Disconnected, couple.Status);
        }
    }
}
