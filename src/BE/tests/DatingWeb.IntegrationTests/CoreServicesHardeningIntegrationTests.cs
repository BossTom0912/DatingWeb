using DatingWeb.Application.Common;
using DatingWeb.Contracts.Couples;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class CoreServicesHardeningIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public CoreServicesHardeningIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private DbContextOptions<DatingWebDbContext> CreateOptions()
    {
        return new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;
    }

    private sealed class NoOpRealtimeNotifier : IRealtimeCoupleNotifier
    {
        public Task NotifyUsersAsync(
            IEnumerable<Guid> userIds,
            string eventType,
            object? payload = null,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    [Fact]
    public async Task CreateDisconnectionRequestAsync_WhenExpiredRequestExistsAndCooldownBlocksCaller_PersistsInlineExpiry()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var now = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(now));

        Guid userAId;
        Guid userBId;
        Guid coupleId;
        Guid expiredRequestId;

        await using (var db = new DatingWebDbContext(options))
        {
            var userA = await TestUserHelper.CreateAndSaveUserAsync(db, "exp_a");
            var userB = await TestUserHelper.CreateAndSaveUserAsync(db, "exp_b");
            userAId = userA.Id;
            userBId = userB.Id;

            db.UserProfiles.AddRange(
                UserProfile.Create(userAId, "Exp User A", $"A{Guid.NewGuid():N}"[..10], now.AddDays(-30)),
                UserProfile.Create(userBId, "Exp User B", $"B{Guid.NewGuid():N}"[..10], now.AddDays(-30)));

            var couple = Couple.Create(DateOnly.FromDateTime(now.AddDays(-60)), now.AddDays(-30));
            coupleId = couple.Id;
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(coupleId, userAId, CoupleMemberRole.Owner, now.AddDays(-30)),
                CoupleMember.Create(coupleId, userBId, CoupleMemberRole.Partner, now.AddDays(-30)));
            db.CoupleSettings.Add(CoupleSetting.Create(coupleId));

            // User A had a prior AdminRejected request 2 days ago (within default 7-day cooldown).
            var adminUser = await TestUserHelper.CreateAndSaveUserAsync(db, "exp_adm");
            var rejectedReq = CoupleDisconnectionRequest.Create(
                coupleId,
                userAId,
                "Earlier request that was rejected by admin.",
                now.AddDays(-12),
                now.AddDays(-9),
                now.AddDays(-5));
            rejectedReq.Respond(userBId, "Partner declined", approve: false, now.AddDays(-11));
            rejectedReq.EscalateToAdmin();
            rejectedReq.ReviewByAdmin(adminUser.Id, "Admin rejected earlier request", approve: false, now.AddDays(-2));
            db.CoupleDisconnectionRequests.Add(rejectedReq);

            // User B later opened a request whose ExpiresAt has now elapsed, leaving it eligible for inline expiry.
            var openExpiredReq = CoupleDisconnectionRequest.Create(
                coupleId,
                userBId,
                "Partner disconnection request that expired.",
                now.AddDays(-8),
                now.AddDays(-5),
                now.AddHours(-1));
            expiredRequestId = openExpiredReq.Id;
            db.CoupleDisconnectionRequests.Add(openExpiredReq);

            await db.SaveChangesAsync();
        }

        await using (var serviceDb = new DatingWebDbContext(options))
        {
            var coupleService = new CoupleService(
                serviceDb,
                Options.Create(new CoupleDisconnectionOptions()),
                fakeClock,
                new NotificationWriter(serviceDb, fakeClock),
                new AuditWriter(serviceDb, fakeClock),
                new TransactionLockHelper(serviceDb),
                new NoOpRealtimeNotifier(),
                dbExceptionMapper: new DbExceptionMapper());

            var result = await coupleService.CreateDisconnectionRequestAsync(
                userAId,
                new CreateCoupleDisconnectionRequest("Trying to create new request during cooldown."),
                CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, result.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionCooldownActive, result.Error?.Code);
        }

        // Verify in a fresh DbContext that the inline expiry was committed to SQL Server and not rolled back.
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var persisted = await verifyDb.CoupleDisconnectionRequests
                .AsNoTracking()
                .SingleAsync(r => r.Id == expiredRequestId);

            Assert.Equal(CoupleDisconnectionRequestStatus.Expired, persisted.Status);
            Assert.False(persisted.IsOpen);
            Assert.NotNull(persisted.RespondedAt);
        }

        // Because inline expiry persisted IsOpen = false, user B (not on cooldown) can now create a new request.
        await using (var secondServiceDb = new DatingWebDbContext(options))
        {
            var coupleService = new CoupleService(
                secondServiceDb,
                Options.Create(new CoupleDisconnectionOptions()),
                fakeClock,
                new NotificationWriter(secondServiceDb, fakeClock),
                new AuditWriter(secondServiceDb, fakeClock),
                new TransactionLockHelper(secondServiceDb),
                new NoOpRealtimeNotifier(),
                dbExceptionMapper: new DbExceptionMapper());

            var createResult = await coupleService.CreateDisconnectionRequestAsync(
                userBId,
                new CreateCoupleDisconnectionRequest("Creating new request after expired request persisted."),
                CancellationToken.None);

            Assert.True(createResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Created, createResult.Status);
        }
    }

    [Fact]
    public async Task TransactionLockHelper_ExecuteWithCoupleLockAsync_WhenCanceled_RollsBackCleanlyWithCancellationTokenNone()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var now = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

        Guid userAId;
        Guid coupleId;

        await using (var db = new DatingWebDbContext(options))
        {
            var userA = await TestUserHelper.CreateAndSaveUserAsync(db, "txlock_a");
            var userB = await TestUserHelper.CreateAndSaveUserAsync(db, "txlock_b");
            userAId = userA.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(now.AddDays(-10)), now);
            coupleId = couple.Id;
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(coupleId, userAId, CoupleMemberRole.Owner, now),
                CoupleMember.Create(coupleId, userB.Id, CoupleMemberRole.Partner, now));
            await db.SaveChangesAsync();
        }

        var itemId = Guid.NewGuid();
        using var cts = new CancellationTokenSource();

        await using (var txDb = new DatingWebDbContext(options))
        {
            var helper = new TransactionLockHelper(txDb);

            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                helper.ExecuteWithCoupleLockAsync<bool>(
                    coupleId,
                    async ct =>
                    {
                        var item = FoodItem.Create(coupleId, $"CanceledItem_{itemId:N}", null, null, userAId, now);
                        txDb.FoodItems.Add(item);
                        await txDb.SaveChangesAsync(ct);

                        // Cancel token before transaction commits; RollbackAsync(CancellationToken.None) must roll back the saved row.
                        cts.Cancel();
                        ct.ThrowIfCancellationRequested();
                        return ApplicationResult<bool>.Success(true);
                    },
                    cts.Token));
        }

        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var exists = await verifyDb.FoodItems
                .AsNoTracking()
                .AnyAsync(f => f.CoupleId == coupleId && f.Name == $"CanceledItem_{itemId:N}");

            Assert.False(exists);
        }
    }
}
