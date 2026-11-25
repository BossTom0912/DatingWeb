using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA21_NotificationAndAtomicRollbackTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA21_NotificationAndAtomicRollbackTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task QA21_AtomicRollback_BusinessAuditNotificationIdempotency_AllRolledBackOnFailure()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var auditWriter = new AuditWriter(dbContext, fakeClock);
        var notificationWriter = new NotificationWriter(dbContext, fakeClock);
        var idempotencyService = new IdempotencyService(dbContext, fakeClock);

        var eventId = Guid.NewGuid();
        var correlationId = Guid.NewGuid();
        var uA = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_rb_a");
        var uB = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_rb_b");
        var userA = uA.Id;
        var userB = uB.Id;
        var idempotencyKey = Guid.NewGuid().ToString();

        // 1. Snapshot counts before transaction
        var coupleCountBefore = await dbContext.Couples.CountAsync();
        var auditCountBefore = await dbContext.AuditLogs.CountAsync();
        var notiCountBefore = await dbContext.Notifications.CountAsync();
        var idemCountBefore = await dbContext.IdempotencyRecords.CountAsync();

        var createdCoupleId = Guid.Empty;

        // 2. Begin transaction and stage all 4 entity types
        await using var transaction = await dbContext.Database.BeginTransactionAsync();
        try
        {
            // (a) Business mutation: Create couple
            var couple = Couple.Create(DateOnly.FromDateTime(DateTime.UtcNow), DateTime.UtcNow);
            dbContext.Couples.Add(couple);
            createdCoupleId = couple.Id;

            // (b) Stage audit log
            auditWriter.Stage(userA, "Couple.Create", "Couple", couple.Id, null, "{\"name\":\"Test\"}", eventId, correlationId);

            // (c) Stage notification
            notificationWriter.StageSingle(userB, 1, "Couple Created", "A created a couple", null, eventId);

            // (d) Stage idempotency snapshot
            idempotencyService.StageSnapshot(idempotencyKey, userA, "Couple.Create", couple.Id.ToString(), "{}", 201, "{\"success\":true}");

            await dbContext.SaveChangesAsync();

            // Simulate business error before commit
            throw new InvalidOperationException("Simulated business fault before commit");
        }
        catch (InvalidOperationException)
        {
            await transaction.RollbackAsync();
        }

        // 3. Verify total atomic rollback on SQL Server across all 4 tables
        await using var verifyContext = new DatingWebDbContext(options);
        var coupleCountAfter = await verifyContext.Couples.CountAsync();
        var auditCountAfter = await verifyContext.AuditLogs.CountAsync();
        var notiCountAfter = await verifyContext.Notifications.CountAsync();
        var idemCountAfter = await verifyContext.IdempotencyRecords.CountAsync();

        Assert.Equal(coupleCountBefore, coupleCountAfter);
        Assert.Equal(auditCountBefore, auditCountAfter);
        Assert.Equal(notiCountBefore, notiCountAfter);
        Assert.Equal(idemCountBefore, idemCountAfter);

        // Explicitly assert business entity was NOT saved
        var savedCouple = await verifyContext.Couples.FindAsync(createdCoupleId);
        Assert.Null(savedCouple);

        // Explicitly assert audit, noti, idempotency with this eventId were NOT saved
        Assert.False(await verifyContext.AuditLogs.AnyAsync(a => a.EventId == eventId));
        Assert.False(await verifyContext.Notifications.AnyAsync(n => n.EventId == eventId));
        Assert.False(await verifyContext.IdempotencyRecords.AnyAsync(i => i.IdempotencyKey == Guid.Parse(idempotencyKey)));
    }

    [Fact]
    public async Task QA21_AtomicCommit_PersistsAllEntitiesWithMatchingEventId()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var auditWriter = new AuditWriter(dbContext, fakeClock);
        var notificationWriter = new NotificationWriter(dbContext, fakeClock);
        var idempotencyService = new IdempotencyService(dbContext, fakeClock);

        var eventId = Guid.NewGuid();
        var correlationId = Guid.NewGuid();
        var uA = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_cm_a");
        var uB = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_cm_b");
        var userA = uA.Id;
        var userB = uB.Id;
        var idempotencyKey = Guid.NewGuid().ToString();

        await using var transaction = await dbContext.Database.BeginTransactionAsync();

        // 1. Business mutation
        var couple = Couple.Create(DateOnly.FromDateTime(DateTime.UtcNow), DateTime.UtcNow);
        dbContext.Couples.Add(couple);

        // 2. Audit
        auditWriter.Stage(userA, "Couple.Create", "Couple", couple.Id, null, "{\"name\":\"Test\"}", eventId, correlationId);

        // 3. Notification
        notificationWriter.StageSingle(userB, 1, "Couple Created", "A created a couple", null, eventId);

        // 4. Idempotency snapshot
        idempotencyService.StageSnapshot(idempotencyKey, userA, "Couple.Create", couple.Id.ToString(), "{}", 201, "{\"success\":true}");

        await dbContext.SaveChangesAsync();
        await transaction.CommitAsync();

        // 5. Verify all 4 entities persisted in database with matching eventId and coupleId
        await using var verifyContext = new DatingWebDbContext(options);
        var savedCouple = await verifyContext.Couples.FindAsync(couple.Id);
        var savedAudit = await verifyContext.AuditLogs.FirstOrDefaultAsync(a => a.EventId == eventId);
        var savedNoti = await verifyContext.Notifications.FirstOrDefaultAsync(n => n.EventId == eventId);
        var savedIdem = await verifyContext.IdempotencyRecords.FirstOrDefaultAsync(i => i.IdempotencyKey == Guid.Parse(idempotencyKey));

        Assert.NotNull(savedCouple);
        Assert.NotNull(savedAudit);
        Assert.Equal(correlationId, savedAudit.CorrelationId);
        Assert.Equal(couple.Id, savedAudit.EntityId);
        Assert.NotNull(savedNoti);
        Assert.Equal(userB, savedNoti.UserId);
        Assert.NotNull(savedIdem);
        Assert.Equal(userA, savedIdem.ActorUserId);
    }

    [Fact]
    public async Task QA21_NotificationDeduplication_WriterDeduplicatesBeforeStaging()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var notificationWriter = new NotificationWriter(dbContext, fakeClock);

        var eventId = Guid.NewGuid();
        var uRecip = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_recip");
        var recipient = uRecip.Id;

        // Stage via writer with duplicate items for the same recipient
        await notificationWriter.StageEventNotificationsAsync(
            eventId,
            NotificationEventNames.InvitationSent,
            new[]
            {
                new NotificationDispatchItem(recipient, 1, "Title 1", "Msg 1"),
                new NotificationDispatchItem(recipient, 1, "Title 2", "Duplicate Msg")
            });

        await dbContext.SaveChangesAsync();

        // Direct query: exactly one notification was staged and saved for (eventId, recipient)
        var count = await dbContext.Notifications
            .CountAsync(n => n.EventId == eventId && n.UserId == recipient);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task QA21_FilteredUniqueIndex_DirectSqlInsertDuplicate_ThrowsUniqueConstraintViolation()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var now = fakeClock.GetUtcNow().UtcDateTime;

        var eventId = Guid.NewGuid();
        var user = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_idx_dup");
        var recipientUserId = user.Id;

        // Bypass the writer: insert two duplicate notifications directly into dbContext
        var n1 = Notification.Create(recipientUserId, 1, "Title 1", "Body 1", null, eventId, now);
        var n2 = Notification.Create(recipientUserId, 1, "Title 2", "Body 2", null, eventId, now);

        dbContext.Notifications.Add(n1);
        dbContext.Notifications.Add(n2);

        // SQL Server must reject with unique constraint violation (error 2601 or 2627 on UX_Notifications_Event_Recipient)
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
        var sqlEx = ex.GetBaseException() as SqlException;
        Assert.NotNull(sqlEx);
        Assert.True(sqlEx.Number == 2601 || sqlEx.Number == 2627,
            $"Expected SQL Server unique constraint violation (2601 or 2627), but got error number: {sqlEx.Number}");
        Assert.Contains("UX_Notifications_Event_Recipient", ex.GetBaseException().Message);
    }

    [Fact]
    public async Task QA21_FilteredUniqueIndex_SameEventDifferentRecipients_Allowed()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var now = fakeClock.GetUtcNow().UtcDateTime;

        var eventId = Guid.NewGuid();
        var userA = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_diff_a");
        var userB = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_diff_b");

        // Same eventId broadcast to two different recipients
        var n1 = Notification.Create(userA.Id, 1, "Announcement", "Event for A", null, eventId, now);
        var n2 = Notification.Create(userB.Id, 1, "Announcement", "Event for B", null, eventId, now);

        dbContext.Notifications.AddRange(n1, n2);
        await dbContext.SaveChangesAsync(); // Must succeed without error

        // Assert both saved
        var count = await dbContext.Notifications.CountAsync(n => n.EventId == eventId);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task QA21_FilteredUniqueIndex_MultipleNullEventIdForSameUser_Allowed()
    {
        _fixture.AssertAvailable();

        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using var dbContext = new DatingWebDbContext(options);
        var fakeClock = new FakeTimeProvider();
        var now = fakeClock.GetUtcNow().UtcDateTime;

        var user = await TestUserHelper.CreateAndSaveUserAsync(dbContext, "qa21_null_ev");

        // Two notifications for the same user, but both have EventId = null
        var n1 = Notification.Create(user.Id, 1, "System Notice 1", "General notification 1", null, null, now);
        var n2 = Notification.Create(user.Id, 1, "System Notice 2", "General notification 2", null, null, now);

        dbContext.Notifications.AddRange(n1, n2);
        await dbContext.SaveChangesAsync(); // Must succeed because index is filtered WHERE EventId IS NOT NULL

        var count = await dbContext.Notifications
            .CountAsync(n => n.UserId == user.Id && n.EventId == null);
        Assert.Equal(2, count);
    }
}
