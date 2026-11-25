using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.CoupleInvitations;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA02_CoupleLifecycleIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA02_CoupleLifecycleIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private DbContextOptions<DatingWebDbContext> CreateOptions()
    {
        return new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;
    }

    private static async Task<(User User, UserProfile Profile)> CreateUserWithProfileAsync(DatingWebDbContext db, string prefix, string auraId)
    {
        var user = await TestUserHelper.CreateAndSaveUserAsync(db, prefix);
        var profile = UserProfile.Create(user.Id, $"{prefix} Display", auraId, DateTime.UtcNow);
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync();
        return (user, profile);
    }

    [Fact]
    public async Task QA02_PairingLifecycle_SendListAcceptRejectCancel_EnforcesValidity()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));

        Guid userAId, userBId;
        string auraB;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa02_a", "AURA-QA02-A");
            var uB = await CreateUserWithProfileAsync(db, "qa02_b", "AURA-QA02-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            auraB = uB.Profile.AuraId;

            // Ensure app setting for expiry exists
            if (!await db.AppSettings.AnyAsync(s => s.Key == "Invitation.ExpiryDays"))
            {
                db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
                await db.SaveChangesAsync();
            }
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var notiWriter = new NotificationWriter(serviceDb, fakeClock);
        var auditWriter = new AuditWriter(serviceDb, fakeClock);
        var invService = new CoupleInvitationService(serviceDb, fakeClock, notiWriter, auditWriter);

        // 1. Self invitation rejected -> 409
        var selfResult = await invService.SendAsync(userAId, new SendCoupleInvitationRequest("AURA-QA02-A", null), CancellationToken.None);
        Assert.False(selfResult.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleCannotInviteSelf, selfResult.Error?.Code);

        // 2. User A sends invitation to User B -> 201 Created
        var sendResult = await invService.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, "Ket doi cung minh nhe"), CancellationToken.None);
        Assert.True(sendResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Created, sendResult.Status);
        var invId = sendResult.Value!.Id;

        // Verify notification staged for User B
        var pendingNotification = await serviceDb.Notifications
            .FirstOrDefaultAsync(n => n.UserId == userBId && n.Title == "New couple invitation");
        Assert.NotNull(pendingNotification);

        // 3. Duplicate pending invitation to same receiver -> 409
        var dupResult = await invService.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, null), CancellationToken.None);
        Assert.False(dupResult.IsSuccess);
        Assert.Equal(ErrorCodes.InvitationAlreadyPending, dupResult.Error?.Code);

        // 4. Reverse pending invitation from User B to User A -> 409
        var revResult = await invService.SendAsync(userBId, new SendCoupleInvitationRequest("AURA-QA02-A", null), CancellationToken.None);
        Assert.False(revResult.IsSuccess);
        Assert.Equal(ErrorCodes.InvitationReversePendingExists, revResult.Error?.Code);

        // 5. User B lists inbox -> sees pending invitation
        var inboxResult = await invService.ListAsync(userBId, new CoupleInvitationQuery { Box = "inbox" }, CancellationToken.None);
        Assert.True(inboxResult.IsSuccess);
        Assert.Contains(inboxResult.Value!.Items, i => i.Id == invId && i.Status == "Pending");

        // 6. User B rejects invitation
        var rejectResult = await invService.RejectAsync(userBId, invId, CancellationToken.None);
        Assert.True(rejectResult.IsSuccess);
        Assert.Equal("Rejected", rejectResult.Value!.Status);

        // 7. User A sends a new invitation to User B
        var send2Result = await invService.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, null), CancellationToken.None);
        Assert.True(send2Result.IsSuccess);
        var inv2Id = send2Result.Value!.Id;

        // 8. User A cancels invitation
        var cancelResult = await invService.CancelAsync(userAId, inv2Id, CancellationToken.None);
        Assert.True(cancelResult.IsSuccess);
        Assert.Equal("Cancelled", cancelResult.Value!.Status);
    }

    [Fact]
    public async Task QA03_ConcurrentAccept_EnforcesSingleActiveMembershipAndCancelsOtherPending()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));

        Guid userAId, userBId, userCId;
        string auraB;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa03_a", "AURA-QA03-A");
            var uB = await CreateUserWithProfileAsync(db, "qa03_b", "AURA-QA03-B");
            var uC = await CreateUserWithProfileAsync(db, "qa03_c", "AURA-QA03-C");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            userCId = uC.User.Id;
            auraB = uB.Profile.AuraId;

            if (!await db.AppSettings.AnyAsync(s => s.Key == "Invitation.ExpiryDays"))
            {
                db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
                await db.SaveChangesAsync();
            }
        }

        Guid inv1Id, inv2Id;
        await using (var seedDb = new DatingWebDbContext(options))
        {
            var notiWriter = new NotificationWriter(seedDb, fakeClock);
            var auditWriter = new AuditWriter(seedDb, fakeClock);
            var invService = new CoupleInvitationService(seedDb, fakeClock, notiWriter, auditWriter);

            // User A invites User B
            var inv1 = await invService.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, null), CancellationToken.None);
            // User C invites User B
            var inv2 = await invService.SendAsync(userCId, new SendCoupleInvitationRequest(auraB, null), CancellationToken.None);

            Assert.True(inv1.IsSuccess);
            Assert.True(inv2.IsSuccess);
            inv1Id = inv1.Value!.Id;
            inv2Id = inv2.Value!.Id;
        }

        // True concurrent accept: Two concurrent tasks trying to accept different invitations for User B
        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var task1 = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var svc1 = new CoupleInvitationService(db1, fakeClock, noti1, audit1);
            return await svc1.AcceptAsync(userBId, inv1Id, new AcceptCoupleInvitationRequest(null), CancellationToken.None);
        });

        var task2 = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var svc2 = new CoupleInvitationService(db2, fakeClock, noti2, audit2);
            return await svc2.AcceptAsync(userBId, inv2Id, new AcceptCoupleInvitationRequest(null), CancellationToken.None);
        });

        barrier.SetResult(true);
        var results = await Task.WhenAll(task1, task2);

        // Exactly one accept succeeds, and exactly one fails
        Assert.Single(results, r => r.IsSuccess);
        Assert.Single(results, r => !r.IsSuccess);

        // Verify database state: only one active couple created for user B
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var userBActiveMemberships = await verifyDb.CoupleMembers
                .Where(m => m.UserId == userBId && m.Status == CoupleMemberStatus.Active)
                .ToListAsync();
            Assert.Single(userBActiveMemberships);

            var activeCouple = await verifyDb.Couples.FindAsync(userBActiveMemberships[0].CoupleId);
            Assert.NotNull(activeCouple);
            Assert.Equal(CoupleStatus.Active, activeCouple.Status);

            // The loser invitation must have been Cancelled or Failed
            var inv1Entity = await verifyDb.CoupleInvitations.FindAsync(inv1Id);
            var inv2Entity = await verifyDb.CoupleInvitations.FindAsync(inv2Id);
            Assert.True(
                (inv1Entity!.Status == CoupleInvitationStatus.Accepted && inv2Entity!.Status == CoupleInvitationStatus.Cancelled) ||
                (inv2Entity!.Status == CoupleInvitationStatus.Accepted && inv1Entity!.Status == CoupleInvitationStatus.Cancelled));

            // Direct SQL unique index check on UX_CoupleMembers_User_Active:
            // Trying to insert another active membership for User B throws unique constraint 2601/2627
            var rawConn = verifyDb.Database.GetDbConnection();
            if (rawConn.State != ConnectionState.Open) await rawConn.OpenAsync();

            await using var cmd = rawConn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status, JoinedAt)
                VALUES (NEWID(), @p0, @p1, 1, 1, SYSUTCDATETIME());";
            var p0 = cmd.CreateParameter(); p0.ParameterName = "@p0"; p0.Value = Guid.NewGuid(); cmd.Parameters.Add(p0);
            var p1 = cmd.CreateParameter(); p1.ParameterName = "@p1"; p1.Value = userBId; cmd.Parameters.Add(p1);

            var sqlEx = await Assert.ThrowsAnyAsync<SqlException>(() => cmd.ExecuteNonQueryAsync());
            Assert.True(sqlEx.Number == 2601 || sqlEx.Number == 2627);
            Assert.Contains("UX_CoupleMembers_User_Active", sqlEx.Message);
        }
    }

    [Fact]
    public async Task QA04_DisconnectionLifecycle_72HoursDeadline_PartnerApproveReject_Escalate()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });

        Guid userAId, userBId, coupleId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa04_a", "AURA-QA04-A");
            var uB = await CreateUserWithProfileAsync(db, "qa04_b", "AURA-QA04-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var notiWriter = new NotificationWriter(serviceDb, fakeClock);
        var auditWriter = new AuditWriter(serviceDb, fakeClock);
        var lockHelper = new TransactionLockHelper(serviceDb);
        var coupleService = new CoupleService(serviceDb, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        // 1. User A submits disconnection request
        var createResult = await coupleService.CreateDisconnectionRequestAsync(
            userAId,
            new CreateCoupleDisconnectionRequest("Ly do chia tay hop le tren 10 ky tu."),
            CancellationToken.None);

        Assert.True(createResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Created, createResult.Status);
        var req = createResult.Value!;
        Assert.Equal(userAId, req.RequestedByUserId);
        Assert.Equal("PendingPartnerApproval", req.Status);
        Assert.NotNull(req.PartnerDeadlineAt);
        Assert.NotNull(req.ExpiresAt);
        Assert.NotNull(req.RowVersion);

        // 2. Try to escalate before 72 hours -> 409
        fakeClock.Advance(TimeSpan.FromHours(50));
        var escalateTooEarly = await coupleService.EscalateDisconnectionRequestAsync(userAId, req.Id, CancellationToken.None);
        Assert.False(escalateTooEarly.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotEscalatable, escalateTooEarly.Error?.Code);

        // 3. User B approves cancellation
        var approveResult = await coupleService.RespondToDisconnectionRequestAsync(
            userBId,
            req.Id,
            new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay theo nguyen vong."),
            CancellationToken.None);

        Assert.True(approveResult.IsSuccess);
        Assert.Equal("PartnerApproved", approveResult.Value!.Status);

        // DB Assertions: Couple is Disconnected, members are Left
        var reloadedCouple = await serviceDb.Couples.FindAsync(coupleId);
        Assert.Equal(CoupleStatus.Disconnected, reloadedCouple!.Status);
        Assert.NotNull(reloadedCouple.DisconnectedAt);

        var members = await serviceDb.CoupleMembers.Where(m => m.CoupleId == coupleId).ToListAsync();
        Assert.All(members, m =>
        {
            Assert.Equal(CoupleMemberStatus.Left, m.Status);
            Assert.NotNull(m.LeftAt);
        });

        // Current couple API now returns 404
        var currentResult = await coupleService.GetCurrentAsync(userAId, CancellationToken.None);
        Assert.False(currentResult.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleNotFound, currentResult.Error?.Code);
    }

    [Fact]
    public async Task QA05_WithdrawAndExpiry_AllUnresolvedStates_AutomaticExpiry()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });

        Guid userAId, userBId, coupleId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa05_a", "AURA-QA05-A");
            var uB = await CreateUserWithProfileAsync(db, "qa05_b", "AURA-QA05-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var notiWriter = new NotificationWriter(serviceDb, fakeClock);
        var auditWriter = new AuditWriter(serviceDb, fakeClock);
        var lockHelper = new TransactionLockHelper(serviceDb);
        var coupleService = new CoupleService(serviceDb, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        // 1. User A creates request
        var createResult = await coupleService.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau chia tay hop le tren 10 ky tu."), CancellationToken.None);
        var reqId = createResult.Value!.Id;

        // 2. Partner tries to withdraw -> 403 Forbidden
        var partnerWithdraw = await coupleService.WithdrawDisconnectionRequestAsync(userBId, reqId, CancellationToken.None);
        Assert.False(partnerWithdraw.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestRequesterOnly, partnerWithdraw.Error?.Code);

        // 3. Requester withdraws -> 200 OK, Status: Withdrawn, Couple remains Active
        var requesterWithdraw = await coupleService.WithdrawDisconnectionRequestAsync(userAId, reqId, CancellationToken.None);
        Assert.True(requesterWithdraw.IsSuccess);
        Assert.Equal("Withdrawn", requesterWithdraw.Value!.Status);

        var coupleAfterWithdraw = await serviceDb.Couples.FindAsync(coupleId);
        Assert.Equal(CoupleStatus.Active, coupleAfterWithdraw!.Status);

        // 4. Withdraw again after terminal state -> 409 Conflict
        var secondWithdraw = await coupleService.WithdrawDisconnectionRequestAsync(userAId, reqId, CancellationToken.None);
        Assert.False(secondWithdraw.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionWithdrawNotAllowed, secondWithdraw.Error?.Code);

        // 5. Test automatic expiry via processor:
        // Create request 2
        var create2 = await coupleService.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau chia tay lan thu hai."), CancellationToken.None);
        var req2Id = create2.Value!.Id;

        // Advance 7 days + 1 minute (request is now expired)
        fakeClock.Advance(TimeSpan.FromDays(7).Add(TimeSpan.FromMinutes(1)));

        var processor = new CoupleDisconnectionExpiryProcessor(serviceDb, fakeClock, notiWriter, auditWriter, lockHelper, NullLogger<CoupleDisconnectionExpiryProcessor>.Instance);
        var processedCount = await processor.ProcessExpiredRequestsAsync();
        Assert.True(processedCount >= 1);

        var expiredReq = await serviceDb.CoupleDisconnectionRequests.FindAsync(req2Id);
        Assert.Equal(CoupleDisconnectionRequestStatus.Expired, expiredReq!.Status);
        Assert.False(expiredReq.IsOpen);

        // Couple remains Active after expiration
        var coupleAfterExpiry = await serviceDb.Couples.FindAsync(coupleId);
        Assert.Equal(CoupleStatus.Active, coupleAfterExpiry!.Status);
    }

    [Fact]
    public async Task QA06_AdminRejectCooldown_7DaysEnforced_PartnerNotBlocked()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, AdminRejectCooldownDays = 7 });

        Guid userAId, userBId, adminId, coupleId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa06_a", "AURA-QA06-A");
            var uB = await CreateUserWithProfileAsync(db, "qa06_b", "AURA-QA06-B");
            var adm = await CreateUserWithProfileAsync(db, "qa06_admin", "AURA-QA06-ADM");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            adminId = adm.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var notiWriter = new NotificationWriter(serviceDb, fakeClock);
        var auditWriter = new AuditWriter(serviceDb, fakeClock);
        var lockHelper = new TransactionLockHelper(serviceDb);
        var coupleService = new CoupleService(serviceDb, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        // A creates request -> B rejects -> A escalates -> Admin rejects
        var req = await coupleService.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Nguyen vong chia tay hop le tren 10 ky tu."), CancellationToken.None);
        await coupleService.RespondToDisconnectionRequestAsync(userBId, req.Value!.Id, new RespondToCoupleDisconnectionRequest(false, "Toi khong dong y chia tay."), CancellationToken.None);
        await coupleService.EscalateDisconnectionRequestAsync(userAId, req.Value.Id, CancellationToken.None);

        var adminReject = await coupleService.ReviewDisconnectionRequestByAdminAsync(adminId, req.Value.Id, new ReviewCoupleDisconnectionRequestByAdmin(false, "Admin tu choi yeu cau chia tay vi ly do chua thoa dang."), CancellationToken.None);
        Assert.True(adminReject.IsSuccess);
        Assert.Equal("AdminRejected", adminReject.Value!.Status);

        // Advance 3 days: User A tries to create a new request -> BLOCKED with 409 CooldownActive
        fakeClock.Advance(TimeSpan.FromDays(3));
        var blockedA = await coupleService.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Toi muon gui lai don lan nua."), CancellationToken.None);
        Assert.False(blockedA.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionCooldownActive, blockedA.Error?.Code);
        Assert.NotNull(blockedA.Error?.Details);

        // User B (Partner) creates request -> NOT BLOCKED!
        var partnerReq = await coupleService.CreateDisconnectionRequestAsync(userBId, new CreateCoupleDisconnectionRequest("Partner tao don rieng khong bi anh huong."), CancellationToken.None);
        Assert.True(partnerReq.IsSuccess);
        Assert.Equal("PendingPartnerApproval", partnerReq.Value!.Status);
        Assert.Equal(userBId, partnerReq.Value.RequestedByUserId);
    }

    [Fact]
    public async Task QA07_UniqueFilteredIndex_IsOpen_DirectSql_Throws2601()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();

        Guid coupleId;
        Guid userAId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa07_a", "AURA-QA07-A");
            userAId = uA.User.Id;
            var couple = Couple.Create(DateOnly.FromDateTime(DateTime.UtcNow), DateTime.UtcNow);
            db.Couples.Add(couple);
            await db.SaveChangesAsync();
            coupleId = couple.Id;
        }

        await using var testDb = new DatingWebDbContext(options);
        var conn = testDb.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();

        // 1. First insert with IsOpen = 1 -> succeeds
        await using var cmd1 = conn.CreateCommand();
        cmd1.CommandText = @"
            INSERT INTO app.CoupleDisconnectionRequests (Id, CoupleId, RequestedByUserId, RequestReason, Status, IsOpen, CreatedAt)
            VALUES (NEWID(), @coupleId, @userId, 'Reason 1 over 10 chars', 1, 1, SYSUTCDATETIME());";
        var cId1 = cmd1.CreateParameter(); cId1.ParameterName = "@coupleId"; cId1.Value = coupleId; cmd1.Parameters.Add(cId1);
        var uId1 = cmd1.CreateParameter(); uId1.ParameterName = "@userId"; uId1.Value = userAId; cmd1.Parameters.Add(uId1);
        await cmd1.ExecuteNonQueryAsync();

        // 2. Second insert with IsOpen = 1 for same CoupleId -> throws SQL error 2601 or 2627
        await using var cmd2 = conn.CreateCommand();
        cmd2.CommandText = @"
            INSERT INTO app.CoupleDisconnectionRequests (Id, CoupleId, RequestedByUserId, RequestReason, Status, IsOpen, CreatedAt)
            VALUES (NEWID(), @coupleId, @userId, 'Reason 2 over 10 chars', 1, 1, SYSUTCDATETIME());";
        var cId2 = cmd2.CreateParameter(); cId2.ParameterName = "@coupleId"; cId2.Value = coupleId; cmd2.Parameters.Add(cId2);
        var uId2 = cmd2.CreateParameter(); uId2.ParameterName = "@userId"; uId2.Value = userAId; cmd2.Parameters.Add(uId2);

        var sqlEx = await Assert.ThrowsAnyAsync<SqlException>(() => cmd2.ExecuteNonQueryAsync());
        Assert.True(sqlEx.Number == 2601 || sqlEx.Number == 2627);
        Assert.Contains("UX_CoupleDisconnectionRequests_Couple_IsOpen", sqlEx.Message);

        // 3. Third insert with IsOpen = 0 for same CoupleId -> SUCCEEDS (multiple closed requests allowed)
        await using var cmd3 = conn.CreateCommand();
        cmd3.CommandText = @"
            INSERT INTO app.CoupleDisconnectionRequests (Id, CoupleId, RequestedByUserId, RequestReason, Status, IsOpen, CreatedAt)
            VALUES (NEWID(), @coupleId, @userId, 'Reason 3 over 10 chars', 2, 0, SYSUTCDATETIME());";
        var cId3 = cmd3.CreateParameter(); cId3.ParameterName = "@coupleId"; cId3.Value = coupleId; cmd3.Parameters.Add(cId3);
        var uId3 = cmd3.CreateParameter(); uId3.ParameterName = "@userId"; uId3.Value = userAId; cmd3.Parameters.Add(uId3);
        var rowsInserted = await cmd3.ExecuteNonQueryAsync();
        Assert.Equal(1, rowsInserted);
    }

    [Fact]
    public async Task QA08_HistoryScoping_And_ReconnectNewCoupleId()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });

        Guid userAId, userBId, outsiderId;
        Guid oldCoupleId, activeCoupleId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa08_a", "AURA-QA08-A");
            var uB = await CreateUserWithProfileAsync(db, "qa08_b", "AURA-QA08-B");
            var uOut = await CreateUserWithProfileAsync(db, "qa08_out", "AURA-QA08-OUT");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            outsiderId = uOut.User.Id;

            // Old disconnected couple between A and B
            var oldCouple = Couple.Create(new DateOnly(2024, 1, 1), fakeClock.GetUtcNow().UtcDateTime.AddYears(-2));
            oldCouple.Disconnect(fakeClock.GetUtcNow().UtcDateTime.AddYears(-1));
            db.Couples.Add(oldCouple);

            var oldMemberA = CoupleMember.Create(oldCouple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime.AddYears(-2));
            oldMemberA.Leave(fakeClock.GetUtcNow().UtcDateTime.AddYears(-1));
            var oldMemberB = CoupleMember.Create(oldCouple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime.AddYears(-2));
            oldMemberB.Leave(fakeClock.GetUtcNow().UtcDateTime.AddYears(-1));
            db.CoupleMembers.AddRange(oldMemberA, oldMemberB);

            // New active couple between A and B (reconnect)
            var newCouple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(newCouple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(newCouple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(newCouple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));

            await db.SaveChangesAsync();
            oldCoupleId = oldCouple.Id;
            activeCoupleId = newCouple.Id;
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var notiWriter = new NotificationWriter(serviceDb, fakeClock);
        var auditWriter = new AuditWriter(serviceDb, fakeClock);
        var lockHelper = new TransactionLockHelper(serviceDb);
        var coupleService = new CoupleService(serviceDb, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        // 1. History returns ONLY disconnected couple, excludes active couple
        var history = await coupleService.GetHistoryAsync(userAId, 1, 20, CancellationToken.None);
        Assert.True(history.IsSuccess);
        Assert.Equal(1, history.Value!.TotalItems);
        Assert.Equal(oldCoupleId, history.Value.Items.First().Id);
        Assert.Equal("Disconnected", history.Value.Items.First().Status);

        // 2. Former member reads old couple detail -> 200 OK
        var detailA = await coupleService.GetByIdAsync(userAId, oldCoupleId, CancellationToken.None);
        Assert.True(detailA.IsSuccess);
        Assert.Equal(oldCoupleId, detailA.Value!.Id);
        Assert.True(detailA.Value.DaysTogether > 0);

        // 3. Outsider reads old couple detail -> 404 COUPLE_NOT_FOUND (BOLA protection)
        var detailOut = await coupleService.GetByIdAsync(outsiderId, oldCoupleId, CancellationToken.None);
        Assert.False(detailOut.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleNotFound, detailOut.Error?.Code);

        // 4. Reconnect created a distinct new CoupleId!
        Assert.NotEqual(oldCoupleId, activeCoupleId);
    }

    [Fact]
    public async Task QA18_PostDisconnect_SharedWritesBlocked_Returns409()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();

        Guid userAId, coupleId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "qa18_a", "AURA-QA18-A");
            userAId = uA.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(DateTime.UtcNow), DateTime.UtcNow);
            couple.Disconnect(DateTime.UtcNow);
            db.Couples.Add(couple);

            var member = CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, DateTime.UtcNow);
            member.Leave(DateTime.UtcNow);
            db.CoupleMembers.Add(member);
            await db.SaveChangesAsync();
            coupleId = couple.Id;
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var guard = new CoupleAccessGuard(serviceDb);

        // Write attempt on disconnected couple -> 409 COUPLE_DISCONNECTED_READONLY
        var writeAccess = await guard.CheckAccessAsync(userAId, coupleId, CoupleAccessType.Write, CancellationToken.None);
        Assert.False(writeAccess.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, writeAccess.ErrorCode);
    }

    [Fact]
    public async Task QA21_NotificationStaging_CoupleDisconnectionEvents_RespectsSettings()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));

        Guid optInUserId, optOutUserId;

        await using (var db = new DatingWebDbContext(options))
        {
            var uIn = await CreateUserWithProfileAsync(db, "qa21_in", "AURA-QA21-IN");
            var uOut = await CreateUserWithProfileAsync(db, "qa21_out", "AURA-QA21-OUT");
            optInUserId = uIn.User.Id;
            optOutUserId = uOut.User.Id;

            // User with EnableCoupleDisconnection = false
            var settingOut = NotificationSetting.Create(optOutUserId);
            settingOut.UpdateSettings(true, false, true, true, true, null, DateTime.UtcNow);
            db.NotificationSettings.Add(settingOut);

            // User with EnableCoupleDisconnection = true
            var settingIn = NotificationSetting.Create(optInUserId);
            db.NotificationSettings.Add(settingIn);

            await db.SaveChangesAsync();
        }

        await using var serviceDb = new DatingWebDbContext(options);
        var notiWriter = new NotificationWriter(serviceDb, fakeClock);
        var eventId = Guid.NewGuid();

        // Dispatch Disconnect.Requested to both users
        await notiWriter.StageEventNotificationsAsync(
            eventId,
            "Disconnect.Requested",
            new[]
            {
                new NotificationDispatchItem(optInUserId, 1, "Disconnect Request", "Message 1"),
                new NotificationDispatchItem(optOutUserId, 1, "Disconnect Request", "Message 2")
            });

        await serviceDb.SaveChangesAsync();

        // Notification staged for optIn user, but suppressed for optOut user!
        var optInNoti = await serviceDb.Notifications.FirstOrDefaultAsync(n => n.EventId == eventId && n.UserId == optInUserId);
        var optOutNoti = await serviceDb.Notifications.FirstOrDefaultAsync(n => n.EventId == eventId && n.UserId == optOutUserId);

        Assert.NotNull(optInNoti);
        Assert.Null(optOutNoti);
    }

    [Fact]
    public async Task QA02_G02_01_Race_CommandAndExpiryProcessor_ControlledBarrier_NoDeadlockVictim()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        // Ensure no lingering open requests exist from earlier tests in the shared fixture DB
        await using (var cleanDb = new DatingWebDbContext(options))
        {
            var lingering = await cleanDb.CoupleDisconnectionRequests.Where(r => r.IsOpen).ToListAsync();
            foreach (var r in lingering)
            {
                r.Expire(fakeClock.GetUtcNow().UtcDateTime);
            }
            await cleanDb.SaveChangesAsync();
        }

        Guid userAId, userBId, coupleId, requestId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "g02_01_a", "AURA-G02-01-A");
            var uB = await CreateUserWithProfileAsync(db, "g02_01_b", "AURA-G02-01-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Ly do muon chia tay tren 10 ky tu."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            requestId = created.Value!.Id;
        }

        // Advance past 14 days so request is eligible for expiry
        fakeClock.Advance(TimeSpan.FromDays(15));

        // Command (User B responds) vs ExpiryProcessor running concurrently
        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var commandTask = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var lockHelper1 = new TransactionLockHelper(db1);
            var svc1 = new CoupleService(db1, discOptions, fakeClock, noti1, audit1, lockHelper1);
            return await svc1.RespondToDisconnectionRequestAsync(
                userBId,
                requestId,
                new RespondToCoupleDisconnectionRequest(false, "Khong dong y chia tay nhe."),
                CancellationToken.None);
        });

        var processorTask = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var lockHelper2 = new TransactionLockHelper(db2);
            var processor = new CoupleDisconnectionExpiryProcessor(db2, fakeClock, noti2, audit2, lockHelper2, NullLogger<CoupleDisconnectionExpiryProcessor>.Instance);
            return await processor.ProcessExpiredRequestsAsync(CancellationToken.None);
        });

        barrier.SetResult(true);
        // Wait for both to complete - neither must throw SQL 1205 deadlock victim!
        var cmdResult = await commandTask;
        var procResult = await processorTask;

        // Verify request is in a consistent state without deadlock
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var req = await verifyDb.CoupleDisconnectionRequests.FindAsync(requestId);
            Assert.NotNull(req);
            // Status is either Expired or PartnerRejected
            Assert.True(req.Status == CoupleDisconnectionRequestStatus.Expired || req.Status == CoupleDisconnectionRequestStatus.PartnerRejected);
        }
    }

    [Fact]
    public async Task QA02_G02_03_ResendInvitation_AfterExpiration_NormalizesOldPendingAndSucceeds()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));

        Guid userAId, userBId;
        string auraB;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "g02_03_a", "AURA-G02-03-A");
            var uB = await CreateUserWithProfileAsync(db, "g02_03_b", "AURA-G02-03-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            auraB = uB.Profile.AuraId;

            if (!await db.AppSettings.AnyAsync(s => s.Key == "Invitation.ExpiryDays"))
            {
                db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
                await db.SaveChangesAsync();
            }
        }

        Guid oldInvId;
        await using (var db = new DatingWebDbContext(options))
        {
            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var svc = new CoupleInvitationService(db, fakeClock, noti, audit);
            var firstSend = await svc.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, "First invitation"), CancellationToken.None);
            Assert.True(firstSend.IsSuccess);
            oldInvId = firstSend.Value!.Id;
        }

        // Advance 8 days past the 7-day expiration
        fakeClock.Advance(TimeSpan.FromDays(8));

        // Verify in DB that old invitation is still Status = Pending before resend
        await using (var checkDb = new DatingWebDbContext(options))
        {
            var oldInv = await checkDb.CoupleInvitations.FindAsync(oldInvId);
            Assert.NotNull(oldInv);
            Assert.Equal(CoupleInvitationStatus.Pending, oldInv.Status);
        }

        // Resend invitation from A to B: SendAsync normalizes old expired invitation and creates new pending invitation
        Guid newInvId;
        await using (var db = new DatingWebDbContext(options))
        {
            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var svc = new CoupleInvitationService(db, fakeClock, noti, audit);
            var resend = await svc.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, "Resent invitation"), CancellationToken.None);
            Assert.True(resend.IsSuccess);
            newInvId = resend.Value!.Id;
        }

        // Verify in DB: old is Expired, new is Pending, no unique constraint violation occurred
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var oldInv = await verifyDb.CoupleInvitations.FindAsync(oldInvId);
            var newInv = await verifyDb.CoupleInvitations.FindAsync(newInvId);

            Assert.NotNull(oldInv);
            Assert.Equal(CoupleInvitationStatus.Expired, oldInv.Status);

            Assert.NotNull(newInv);
            Assert.Equal(CoupleInvitationStatus.Pending, newInv.Status);

            // Verify Invitation.Expired notification and audit log were dispatched
            var expNotifications = await verifyDb.Notifications
                .Where(n => n.Title == "Couple invitation expired")
                .ToListAsync();
            Assert.NotEmpty(expNotifications);

            var expAudits = await verifyDb.AuditLogs
                .Where(a => a.Action == "Couple.Invitation.Expired")
                .ToListAsync();
            Assert.NotEmpty(expAudits);
        }
    }

    [Fact]
    public async Task QA02_G02_04_Race_GetAndProcessor_BothHandlingExpiredRequest_SingleExpiryCommitted()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        // Ensure no lingering open requests exist from earlier tests in the shared fixture DB
        await using (var cleanDb = new DatingWebDbContext(options))
        {
            var lingering = await cleanDb.CoupleDisconnectionRequests.Where(r => r.IsOpen).ToListAsync();
            foreach (var r in lingering)
            {
                r.Expire(fakeClock.GetUtcNow().UtcDateTime);
            }
            await cleanDb.SaveChangesAsync();
        }

        Guid userAId, userBId, coupleId, requestId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "g02_04_a", "AURA-G02-04-A");
            var uB = await CreateUserWithProfileAsync(db, "g02_04_b", "AURA-G02-04-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Ly do muon chia tay tren 10 ky tu."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            requestId = created.Value!.Id;
        }

        // Advance 15 days so request is expired
        fakeClock.Advance(TimeSpan.FromDays(15));

        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var getTask = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var lockHelper1 = new TransactionLockHelper(db1);
            var svc1 = new CoupleService(db1, discOptions, fakeClock, noti1, audit1, lockHelper1);
            return await svc1.GetCurrentDisconnectionRequestAsync(userAId, CancellationToken.None);
        });

        var procTask = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var lockHelper2 = new TransactionLockHelper(db2);
            var processor = new CoupleDisconnectionExpiryProcessor(db2, fakeClock, noti2, audit2, lockHelper2, NullLogger<CoupleDisconnectionExpiryProcessor>.Instance);
            return await processor.ProcessExpiredRequestsAsync(CancellationToken.None);
        });

        barrier.SetResult(true);

        // Neither throws DbUpdateConcurrencyException
        var getResult = await getTask;
        var procResult = await procTask;

        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var req = await verifyDb.CoupleDisconnectionRequests.FindAsync(requestId);
            Assert.NotNull(req);
            Assert.Equal(CoupleDisconnectionRequestStatus.Expired, req.Status);
        }
    }

    [Fact]
    public async Task QA02_G02_05_Create_ExpiredRequestInline_AllowsNewRequestCreation()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        Guid userAId, userBId, coupleId, oldReqId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "g02_05_a", "AURA-G02-05-A");
            var uB = await CreateUserWithProfileAsync(db, "g02_05_b", "AURA-G02-05-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau cu da qua han."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            oldReqId = created.Value!.Id;
        }

        // Advance 15 days so old request is expired
        fakeClock.Advance(TimeSpan.FromDays(15));

        Guid newReqId;
        await using (var db = new DatingWebDbContext(options))
        {
            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);

            // Calling Create when old request is expired: old request is expired inline under couple lock, and new request is created
            var createNew = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau moi sau khi yeu cau cu het han."), CancellationToken.None);
            Assert.True(createNew.IsSuccess);
            newReqId = createNew.Value!.Id;
        }

        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var oldReq = await verifyDb.CoupleDisconnectionRequests.FindAsync(oldReqId);
            var newReq = await verifyDb.CoupleDisconnectionRequests.FindAsync(newReqId);

            Assert.NotNull(oldReq);
            Assert.Equal(CoupleDisconnectionRequestStatus.Expired, oldReq.Status);

            Assert.NotNull(newReq);
            Assert.Equal(CoupleDisconnectionRequestStatus.PendingPartnerApproval, newReq.Status);
        }
    }

    [Fact]
    public async Task QA02_G02_08_Withdraw_VisibilityCheck_Outsider404_Partner403_Requester200()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        Guid userAId, userBId, userCId, coupleId, requestId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "g02_08_a", "AURA-G02-08-A");
            var uB = await CreateUserWithProfileAsync(db, "g02_08_b", "AURA-G02-08-B");
            var uC = await CreateUserWithProfileAsync(db, "g02_08_c", "AURA-G02-08-C");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            userCId = uC.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Ly do de kiem tra withdraw."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            requestId = created.Value!.Id;
        }

        await using (var db = new DatingWebDbContext(options))
        {
            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);

            // 1. Outsider User C tries to withdraw -> 404 NotFound
            var outsiderResult = await svc.WithdrawDisconnectionRequestAsync(userCId, requestId, CancellationToken.None);
            Assert.False(outsiderResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.NotFound, outsiderResult.Status);

            // 2. Partner User B tries to withdraw -> 403 Forbidden
            var partnerResult = await svc.WithdrawDisconnectionRequestAsync(userBId, requestId, CancellationToken.None);
            Assert.False(partnerResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Forbidden, partnerResult.Status);

            // 3. Requester User A withdraws -> 200 OK
            var requesterResult = await svc.WithdrawDisconnectionRequestAsync(userAId, requestId, CancellationToken.None);
            Assert.True(requesterResult.IsSuccess);
            Assert.Equal("Withdrawn", requesterResult.Value!.Status);
        }
    }

    [Fact]
    public async Task QA02_G02_AdminDecisionEndpoint_HttpRBAC_UserAndManagerReceive403_AdminPasses()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        User userEntity, managerEntity, adminEntity;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            userEntity = await TestUserHelper.CreateAndSaveUserAsync(db, "rbac_user");
            managerEntity = await TestUserHelper.CreateAndSaveUserAsync(db, "rbac_mgr");
            adminEntity = await TestUserHelper.CreateAndSaveUserAsync(db, "rbac_admin");
        }

        using (var scope = factory.Services.CreateScope())
        {
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();

            var userToken = tokenService.GenerateAccessToken(userEntity, "User", new[] { "User" }, Array.Empty<string>()).AccessToken;
            var managerToken = tokenService.GenerateAccessToken(managerEntity, "Manager", new[] { "Manager" }, new[] { AuthPolicies.CanViewManagerDashboard }).AccessToken;
            var adminToken = tokenService.GenerateAccessToken(adminEntity, "Admin", new[] { "Admin" }, new[] { AuthPolicies.CanManageUsers }).AccessToken;

            var decisionBody = new ReviewCoupleDisconnectionRequestByAdmin(true, "Admin decision note");
            var targetUrl = $"/api/admin/couple-disconnection-requests/{Guid.NewGuid()}/decision";

            // 1. User without CanManageUsers -> 403 Forbidden
            using var userReq = new HttpRequestMessage(HttpMethod.Post, targetUrl)
            {
                Content = JsonContent.Create(decisionBody)
            };
            userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
            var userResp = await client.SendAsync(userReq);
            Assert.Equal(HttpStatusCode.Forbidden, userResp.StatusCode);

            // 2. Manager without CanManageUsers -> 403 Forbidden
            using var mgrReq = new HttpRequestMessage(HttpMethod.Post, targetUrl)
            {
                Content = JsonContent.Create(decisionBody)
            };
            mgrReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
            var mgrResp = await client.SendAsync(mgrReq);
            Assert.Equal(HttpStatusCode.Forbidden, mgrResp.StatusCode);

            // 3. Admin with CanManageUsers -> Passes authorization (returns 404 because random request Id doesn't exist, NOT 403)
            using var adminReq = new HttpRequestMessage(HttpMethod.Post, targetUrl)
            {
                Content = JsonContent.Create(decisionBody)
            };
            adminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var adminResp = await client.SendAsync(adminReq);
            Assert.NotEqual(HttpStatusCode.Forbidden, adminResp.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, adminResp.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, adminResp.StatusCode);
        }
    }

    [Fact]
    public async Task QA02_G02_L2_F01_Race_CreateWithApproveDisconnect_LockOrdering_NoDeadlock()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        Guid userAId, userBId, coupleId, reqId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l2_f01_a", "AURA-L2-F01-A");
            var uB = await CreateUserWithProfileAsync(db, "l2_f01_b", "AURA-L2-F01-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Nguyen vong chia tay hop le tren 10 ky tu."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            reqId = created.Value!.Id;
        }

        // Concurrently run:
        // 1. Partner approves disconnect (which transitions couple to Disconnected)
        // 2. User A attempts to create another disconnection request
        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var taskApprove = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var lockHelper1 = new TransactionLockHelper(db1);
            var svc1 = new CoupleService(db1, discOptions, fakeClock, noti1, audit1, lockHelper1);
            return await svc1.RespondToDisconnectionRequestAsync(userBId, reqId, new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay."), CancellationToken.None);
        });

        var taskCreate = Task.Run(async () =>
        {
            await barrier.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var lockHelper2 = new TransactionLockHelper(db2);
            var svc2 = new CoupleService(db2, discOptions, fakeClock, noti2, audit2, lockHelper2);
            return await svc2.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau tao moi khi dang race voi approve."), CancellationToken.None);
        });

        barrier.SetResult(true);

        var approveResult = await taskApprove;
        var createResult = await taskCreate;

        // No SQL 1205 deadlock victim thrown; both completed cleanly
        Assert.True(approveResult.IsSuccess);
        Assert.Equal("PartnerApproved", approveResult.Value!.Status);

        // Create either saw the request already open (409) or saw active couple not found (404) after couple disconnected
        Assert.False(createResult.IsSuccess);
        Assert.True(
            createResult.Error?.Code == ErrorCodes.CoupleDisconnectionRequestAlreadyPending ||
            createResult.Error?.Code == ErrorCodes.CoupleNotFound,
            $"Unexpected error code: {createResult.Error?.Code}");

        // Verify couple is disconnected in DB, only 1 disconnection request exists, no duplicate audit
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var coupleInDb = await verifyDb.Couples.FindAsync(coupleId);
            Assert.NotNull(coupleInDb);
            Assert.Equal(CoupleStatus.Disconnected, coupleInDb.Status);

            var requests = await verifyDb.CoupleDisconnectionRequests.Where(r => r.CoupleId == coupleId).ToListAsync();
            Assert.Single(requests);
            Assert.Equal(CoupleDisconnectionRequestStatus.PartnerApproved, requests[0].Status);

            var partnerApprovedAudits = await verifyDb.AuditLogs
                .Where(a => a.Action == "Couple.DisconnectionRequest.PartnerApproved" && a.EntityId == reqId)
                .ToListAsync();
            Assert.Single(partnerApprovedAudits);
        }
    }

    [Fact]
    public async Task QA02_G02_L2_F02_Race_ConcurrentSend_SameAndReverseDirection_NoDeadlockVictim()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));

        // Part A: Concurrent Send same direction (User A -> User B)
        Guid userAId, userBId;
        string auraB;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l2_f02_a", "AURA-L2-F02-A");
            var uB = await CreateUserWithProfileAsync(db, "l2_f02_b", "AURA-L2-F02-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            auraB = uB.Profile.AuraId;

            if (!await db.AppSettings.AnyAsync(s => s.Key == "Invitation.ExpiryDays"))
            {
                db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
                await db.SaveChangesAsync();
            }
        }

        var barrierA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var taskSend1 = Task.Run(async () =>
        {
            await barrierA.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var svc1 = new CoupleInvitationService(db1, fakeClock, noti1, audit1);
            return await svc1.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, "Concurrent send 1"), CancellationToken.None);
        });

        var taskSend2 = Task.Run(async () =>
        {
            await barrierA.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var svc2 = new CoupleInvitationService(db2, fakeClock, noti2, audit2);
            return await svc2.SendAsync(userAId, new SendCoupleInvitationRequest(auraB, "Concurrent send 2"), CancellationToken.None);
        });

        barrierA.SetResult(true);

        var res1 = await taskSend1;
        var res2 = await taskSend2;

        // Exactly one created (201), the other 409 Conflict, NO SQL 1205
        var successesA = (res1.IsSuccess ? 1 : 0) + (res2.IsSuccess ? 1 : 0);
        Assert.Equal(1, successesA);

        var failedResA = !res1.IsSuccess ? res1 : res2;
        Assert.Equal(ErrorCodes.InvitationAlreadyPending, failedResA.Error?.Code);

        // Part B: Concurrent Send reverse direction (User C -> User D and User D -> User C)
        Guid userCId, userDId;
        string auraC, auraD;
        await using (var db = new DatingWebDbContext(options))
        {
            var uC = await CreateUserWithProfileAsync(db, "l2_f02_c", "AURA-L2-F02-C");
            var uD = await CreateUserWithProfileAsync(db, "l2_f02_d", "AURA-L2-F02-D");
            userCId = uC.User.Id;
            userDId = uD.User.Id;
            auraC = uC.Profile.AuraId;
            auraD = uD.Profile.AuraId;
        }

        var barrierB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var taskSendCtoD = Task.Run(async () =>
        {
            await barrierB.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var svc1 = new CoupleInvitationService(db1, fakeClock, noti1, audit1);
            return await svc1.SendAsync(userCId, new SendCoupleInvitationRequest(auraD, "C invites D"), CancellationToken.None);
        });

        var taskSendDtoC = Task.Run(async () =>
        {
            await barrierB.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var svc2 = new CoupleInvitationService(db2, fakeClock, noti2, audit2);
            return await svc2.SendAsync(userDId, new SendCoupleInvitationRequest(auraC, "D invites C"), CancellationToken.None);
        });

        barrierB.SetResult(true);

        var resCtoD = await taskSendCtoD;
        var resDtoC = await taskSendDtoC;

        // Canonical locking ensures no SQL 1205 circular wait deadlock
        var successesB = (resCtoD.IsSuccess ? 1 : 0) + (resDtoC.IsSuccess ? 1 : 0);
        Assert.Equal(1, successesB);

        var failedResB = !resCtoD.IsSuccess ? resCtoD : resDtoC;
        Assert.True(
            failedResB.Error?.Code == ErrorCodes.InvitationReversePendingExists ||
            failedResB.Error?.Code == ErrorCodes.InvitationAlreadyPending,
            $"Unexpected error code for reverse send: {failedResB.Error?.Code}");
    }

    [Fact]
    public async Task QA02_G02_L2_F03_Race_CancelVsRejectAndAccept_NoDeadlockVictim()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));

        // Part A: Cancel vs Reject on same invitation
        Guid userAId, userBId, invId1;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l2_f03_a", "AURA-L2-F03-A");
            var uB = await CreateUserWithProfileAsync(db, "l2_f03_b", "AURA-L2-F03-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            if (!await db.AppSettings.AnyAsync(s => s.Key == "Invitation.ExpiryDays"))
            {
                db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
                await db.SaveChangesAsync();
            }

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var svc = new CoupleInvitationService(db, fakeClock, noti, audit);
            var send = await svc.SendAsync(userAId, new SendCoupleInvitationRequest(uB.Profile.AuraId, "Invitation to test Cancel vs Reject"), CancellationToken.None);
            Assert.True(send.IsSuccess);
            invId1 = send.Value!.Id;
        }

        var barrierA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var taskCancel = Task.Run(async () =>
        {
            await barrierA.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var svc1 = new CoupleInvitationService(db1, fakeClock, noti1, audit1);
            return await svc1.CancelAsync(userAId, invId1, CancellationToken.None);
        });

        var taskReject = Task.Run(async () =>
        {
            await barrierA.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var svc2 = new CoupleInvitationService(db2, fakeClock, noti2, audit2);
            return await svc2.RejectAsync(userBId, invId1, CancellationToken.None);
        });

        barrierA.SetResult(true);

        var cancelRes = await taskCancel;
        var rejectRes = await taskReject;

        // No SQL 1205 deadlock; exactly 1 succeeds, 1 returns 409
        var successCountA = (cancelRes.IsSuccess ? 1 : 0) + (rejectRes.IsSuccess ? 1 : 0);
        Assert.Equal(1, successCountA);

        var failedResA = !cancelRes.IsSuccess ? cancelRes : rejectRes;
        Assert.Equal(ErrorCodes.InvitationNotPending, failedResA.Error?.Code);

        // Verify exactly one terminal status in DB and only one terminal event/audit committed
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var inv = await verifyDb.CoupleInvitations.FindAsync(invId1);
            Assert.NotNull(inv);
            Assert.True(inv.Status == CoupleInvitationStatus.Cancelled || inv.Status == CoupleInvitationStatus.Rejected);

            var audits = await verifyDb.AuditLogs
                .Where(a => a.EntityId == invId1 && (a.Action == "Couple.Invitation.Cancelled" || a.Action == "Couple.Invitation.Rejected"))
                .ToListAsync();
            Assert.Single(audits);

            if (inv.Status == CoupleInvitationStatus.Cancelled)
            {
                Assert.Equal("Couple.Invitation.Cancelled", audits[0].Action);
                var notis = await verifyDb.Notifications.Where(n => n.UserId == userBId && n.Title == "Couple invitation cancelled").ToListAsync();
                Assert.NotEmpty(notis);
            }
            else
            {
                Assert.Equal("Couple.Invitation.Rejected", audits[0].Action);
                var notis = await verifyDb.Notifications.Where(n => n.UserId == userAId && n.Title == "Couple invitation declined").ToListAsync();
                Assert.NotEmpty(notis);
            }
        }

        // Part B: Cancel vs Accept on same invitation
        Guid userCId, userDId, invId2;
        await using (var db = new DatingWebDbContext(options))
        {
            var uC = await CreateUserWithProfileAsync(db, "l2_f03_c", "AURA-L2-F03-C");
            var uD = await CreateUserWithProfileAsync(db, "l2_f03_d", "AURA-L2-F03-D");
            userCId = uC.User.Id;
            userDId = uD.User.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var svc = new CoupleInvitationService(db, fakeClock, noti, audit);
            var send = await svc.SendAsync(userCId, new SendCoupleInvitationRequest(uD.Profile.AuraId, "Invitation to test Cancel vs Accept"), CancellationToken.None);
            Assert.True(send.IsSuccess);
            invId2 = send.Value!.Id;
        }

        var barrierB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var taskCancelB = Task.Run(async () =>
        {
            await barrierB.Task;
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var svc1 = new CoupleInvitationService(db1, fakeClock, noti1, audit1);
            return await svc1.CancelAsync(userCId, invId2, CancellationToken.None);
        });

        var taskAcceptB = Task.Run(async () =>
        {
            await barrierB.Task;
            await using var db2 = new DatingWebDbContext(options);
            var noti2 = new NotificationWriter(db2, fakeClock);
            var audit2 = new AuditWriter(db2, fakeClock);
            var svc2 = new CoupleInvitationService(db2, fakeClock, noti2, audit2);
            return await svc2.AcceptAsync(userDId, invId2, new AcceptCoupleInvitationRequest(null), CancellationToken.None);
        });

        barrierB.SetResult(true);

        var cancelResB = await taskCancelB;
        var acceptResB = await taskAcceptB;

        var successCountB = (cancelResB.IsSuccess ? 1 : 0) + (acceptResB.IsSuccess ? 1 : 0);
        Assert.Equal(1, successCountB);

        var failedErrorCode = !cancelResB.IsSuccess ? cancelResB.Error?.Code : acceptResB.Error?.Code;
        Assert.Equal(ErrorCodes.InvitationNotPending, failedErrorCode);
    }

    [Fact]
    public async Task QA02_G02_L2_F04_Race_GetReadsFirst_WorkerCommitsExpiry_GetTakesLock_FreshRowVersion()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        // Ensure no lingering open requests exist from earlier tests in the shared fixture DB
        await using (var cleanDb = new DatingWebDbContext(options))
        {
            var lingering = await cleanDb.CoupleDisconnectionRequests.Where(r => r.IsOpen).ToListAsync();
            foreach (var r in lingering)
            {
                r.Expire(fakeClock.GetUtcNow().UtcDateTime);
            }
            await cleanDb.SaveChangesAsync();
        }

        Guid userAId, userBId, coupleId, requestId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l2_f04_a", "AURA-L2-F04-A");
            var uB = await CreateUserWithProfileAsync(db, "l2_f04_b", "AURA-L2-F04-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau se qua han de kiem tra stale entity."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            requestId = created.Value!.Id;
        }

        // Fast-forward 15 days so request is expired
        fakeClock.Advance(TimeSpan.FromDays(15));

        // Barriers for true controlled interleaving:
        // Barrier 1: GET has performed initial read and is about to acquire couple lock
        var getReadCompletedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Barrier 2: Worker has committed expiry and released its lock
        var workerCommittedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var getTask = Task.Run(async () =>
        {
            await using var getDb = new DatingWebDbContext(options);
            var notiG = new NotificationWriter(getDb, fakeClock);
            var auditG = new AuditWriter(getDb, fakeClock);
            var innerLockHelper = new TransactionLockHelper(getDb);
            var hookedLockHelper = new HookedTransactionLockHelper(innerLockHelper, async (cId) =>
            {
                // Signal that GET completed initial read and is pausing right before couple lock
                getReadCompletedTcs.TrySetResult(true);
                // Wait for worker to commit expiry
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                cts.Token.Register(() => workerCommittedTcs.TrySetCanceled());
                await workerCommittedTcs.Task;
            });
            var svcGet = new CoupleService(getDb, discOptions, fakeClock, notiG, auditG, hookedLockHelper);
            return await svcGet.GetCurrentDisconnectionRequestAsync(userAId, CancellationToken.None);
        });

        // Wait until GET has actually done initial read and is waiting at the couple lock hook
        var getReachedLock = await Task.WhenAny(getReadCompletedTcs.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(getReadCompletedTcs.Task, getReachedLock);

        // Run worker on separate DbContext to commit expiry while GET is paused
        int workerProcessedCount;
        await using (var workerDb = new DatingWebDbContext(options))
        {
            var notiW = new NotificationWriter(workerDb, fakeClock);
            var auditW = new AuditWriter(workerDb, fakeClock);
            var lockHelperW = new TransactionLockHelper(workerDb);
            var processor = new CoupleDisconnectionExpiryProcessor(workerDb, fakeClock, notiW, auditW, lockHelperW, NullLogger<CoupleDisconnectionExpiryProcessor>.Instance);
            workerProcessedCount = await processor.ProcessExpiredRequestsAsync(CancellationToken.None);
        }
        Assert.Equal(1, workerProcessedCount);

        // Allow GET to resume, acquire real SQL couple lock, and reload fresh entity/RowVersion from DB
        workerCommittedTcs.SetResult(true);

        var getResult = await getTask;

        // Assertions:
        // 1. GET did not throw DbUpdateConcurrencyException
        // 2. GET returns 404 with standard contract
        Assert.False(getResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, getResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, getResult.Error?.Code);

        // 3. Verify in DB: exactly one audit log, two notifications staged, status Expired, IsOpen = 0
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var req = await verifyDb.CoupleDisconnectionRequests.FindAsync(requestId);
            Assert.NotNull(req);
            Assert.Equal(CoupleDisconnectionRequestStatus.Expired, req.Status);
            Assert.False(req.IsOpen);

            var audits = await verifyDb.AuditLogs
                .Where(a => a.Action == "Couple.DisconnectionRequest.Expired" && a.EntityId == requestId)
                .ToListAsync();
            Assert.Single(audits);

            var notifications = await verifyDb.Notifications
                .Where(n => n.Title == "Couple cancellation request expired" && (n.UserId == userAId || n.UserId == userBId))
                .ToListAsync();
            Assert.Equal(2, notifications.Count);
        }
    }

    [Fact]
    public async Task QA02_G02_L2_F05_VisibilityAndConflict_FormerMemberVsOutsider()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        Guid userAId, userBId, userOutsiderId, coupleId, reqId;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l2_f05_a", "AURA-L2-F05-A");
            var uB = await CreateUserWithProfileAsync(db, "l2_f05_b", "AURA-L2-F05-B");
            var uOut = await CreateUserWithProfileAsync(db, "l2_f05_out", "AURA-L2-F05-OUT");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            userOutsiderId = uOut.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            coupleId = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau kiem tra visibility va former member."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            reqId = created.Value!.Id;
        }

        await using (var testDb = new DatingWebDbContext(options))
        {
            var noti = new NotificationWriter(testDb, fakeClock);
            var audit = new AuditWriter(testDb, fakeClock);
            var lockHelper = new TransactionLockHelper(testDb);
            var svc = new CoupleService(testDb, discOptions, fakeClock, noti, audit, lockHelper);

            // 1. Outsider UserOutsider calls Withdraw -> 404 CoupleDisconnectionRequestNotFound (BOLA protection)
            var outsiderWithdraw = await svc.WithdrawDisconnectionRequestAsync(userOutsiderId, reqId, CancellationToken.None);
            Assert.False(outsiderWithdraw.IsSuccess);
            Assert.Equal(ApplicationResultStatus.NotFound, outsiderWithdraw.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, outsiderWithdraw.Error?.Code);

            // 2. Outsider UserOutsider calls Respond -> 404 CoupleDisconnectionRequestNotFound
            var outsiderRespond = await svc.RespondToDisconnectionRequestAsync(userOutsiderId, reqId, new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay hop le tren 10 ky tu."), CancellationToken.None);
            Assert.False(outsiderRespond.IsSuccess);
            Assert.Equal(ApplicationResultStatus.NotFound, outsiderRespond.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, outsiderRespond.Error?.Code);

            // 3. Outsider UserOutsider calls Escalate -> 404 CoupleDisconnectionRequestNotFound
            var outsiderEscalate = await svc.EscalateDisconnectionRequestAsync(userOutsiderId, reqId, CancellationToken.None);
            Assert.False(outsiderEscalate.IsSuccess);
            Assert.Equal(ApplicationResultStatus.NotFound, outsiderEscalate.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, outsiderEscalate.Error?.Code);

            // 4. Partner User B tries to Withdraw pending request -> 403 CoupleDisconnectionRequestRequesterOnly
            var partnerWithdraw = await svc.WithdrawDisconnectionRequestAsync(userBId, reqId, CancellationToken.None);
            Assert.False(partnerWithdraw.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Forbidden, partnerWithdraw.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestRequesterOnly, partnerWithdraw.Error?.Code);

            // 5. Requester User A tries to Respond to pending request -> 403 CoupleDisconnectionRequestResponderOnly
            var requesterRespond = await svc.RespondToDisconnectionRequestAsync(userAId, reqId, new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay hop le tren 10 ky tu."), CancellationToken.None);
            Assert.False(requesterRespond.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Forbidden, requesterRespond.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestResponderOnly, requesterRespond.Error?.Code);

            // 6. Partner User B tries to Escalate pending request -> 403 CoupleDisconnectionRequestRequesterOnly
            var partnerEscalate = await svc.EscalateDisconnectionRequestAsync(userBId, reqId, CancellationToken.None);
            Assert.False(partnerEscalate.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Forbidden, partnerEscalate.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestRequesterOnly, partnerEscalate.Error?.Code);

            // 7. Partner approves disconnect -> Couple becomes Disconnected, Request becomes PartnerApproved
            var partnerApprove = await svc.RespondToDisconnectionRequestAsync(userBId, reqId, new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay hop le tren 10 ky tu."), CancellationToken.None);
            Assert.True(partnerApprove.IsSuccess);
            Assert.Equal("PartnerApproved", partnerApprove.Value!.Status);

            // 8. Former member User A (Requester) calls Withdraw on already disconnected / partner-approved request
            // Per Delivery Contract §4.6, returns 409 CommonConflict (NOT 404!)
            var formerMemberWithdraw = await svc.WithdrawDisconnectionRequestAsync(userAId, reqId, CancellationToken.None);
            Assert.False(formerMemberWithdraw.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, formerMemberWithdraw.Status);
            Assert.Equal(ErrorCodes.CommonConflict, formerMemberWithdraw.Error?.Code);

            // 9. Former member User B (Partner) calls Respond again on already disconnected / resolved request
            // Returns 409 Conflict (CoupleDisconnectionRequestNotPending, NOT 404!)
            var formerMemberRespond = await svc.RespondToDisconnectionRequestAsync(userBId, reqId, new RespondToCoupleDisconnectionRequest(false, "Thu lai phan hoi tren 10 ky tu."), CancellationToken.None);
            Assert.False(formerMemberRespond.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, formerMemberRespond.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotPending, formerMemberRespond.Error?.Code);

            // 10. Former member User A (Requester) calls Escalate on already disconnected / resolved request
            // Returns 409 Conflict (CoupleDisconnectionRequestNotEscalatable, NOT 404!)
            var formerMemberEscalate = await svc.EscalateDisconnectionRequestAsync(userAId, reqId, CancellationToken.None);
            Assert.False(formerMemberEscalate.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, formerMemberEscalate.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotEscalatable, formerMemberEscalate.Error?.Code);
        }

        // 11. Test second withdraw returns CoupleDisconnectionWithdrawNotAllowed
        Guid userDId, userEId, couple2Id, req2Id;
        await using (var db = new DatingWebDbContext(options))
        {
            var uD = await CreateUserWithProfileAsync(db, "l2_f05_d", "AURA-L2-F05-D");
            var uE = await CreateUserWithProfileAsync(db, "l2_f05_e", "AURA-L2-F05-E");
            userDId = uD.User.Id;
            userEId = uE.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userDId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple.Id, userEId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            couple2Id = couple.Id;

            var noti = new NotificationWriter(db, fakeClock);
            var audit = new AuditWriter(db, fakeClock);
            var lockHelper = new TransactionLockHelper(db);
            var svc = new CoupleService(db, discOptions, fakeClock, noti, audit, lockHelper);
            var created = await svc.CreateDisconnectionRequestAsync(userDId, new CreateCoupleDisconnectionRequest("Yeu cau se bi withdraw 2 lan."), CancellationToken.None);
            Assert.True(created.IsSuccess);
            req2Id = created.Value!.Id;

            // First withdraw succeeds
            var firstWithdraw = await svc.WithdrawDisconnectionRequestAsync(userDId, req2Id, CancellationToken.None);
            Assert.True(firstWithdraw.IsSuccess);

            // Second withdraw returns 409 CoupleDisconnectionWithdrawNotAllowed
            var secondWithdraw = await svc.WithdrawDisconnectionRequestAsync(userDId, req2Id, CancellationToken.None);
            Assert.False(secondWithdraw.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, secondWithdraw.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionWithdrawNotAllowed, secondWithdraw.Error?.Code);
        }
    }

    [Fact]
    public async Task QA02_G02_L3_F01_Race_CreateDisconnection_ContextChangedAfterLock_ReturnsConflict_NoDeadlock()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });

        Guid userAId, userBId, userCId, couple1Id, couple2Id;
        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l3_f01_a", "AURA-L3-F01-A");
            var uB = await CreateUserWithProfileAsync(db, "l3_f01_b", "AURA-L3-F01-B");
            var uC = await CreateUserWithProfileAsync(db, "l3_f01_c", "AURA-L3-F01-C");
            userAId = uA.User.Id;
            userBId = uB.User.Id;
            userCId = uC.User.Id;

            // Couple 1 between userA and userB
            var couple1 = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db.Couples.Add(couple1);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple1.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple1.Id, userBId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();
            couple1Id = couple1.Id;
        }

        // Synchronization points:
        // Barrier 1: Task 1 has performed initial lookup of Couple 1 outside transaction, and is about to acquire lock on Couple 1
        var create1LookupDoneTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Barrier 2: Partner has disconnected Couple 1 and User A has reconnected to Couple 2
        var reconnectDoneTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var taskCreate1 = Task.Run(async () =>
        {
            await using var db1 = new DatingWebDbContext(options);
            var noti1 = new NotificationWriter(db1, fakeClock);
            var audit1 = new AuditWriter(db1, fakeClock);
            var innerLockHelper = new TransactionLockHelper(db1);
            var hookedLockHelper = new HookedTransactionLockHelper(innerLockHelper, async (cId) =>
            {
                // Signal that Create looked up Couple 1 and is pausing right before acquiring Couple 1 lock
                create1LookupDoneTcs.TrySetResult(true);
                // Wait for Couple 1 disconnect and Couple 2 reconnect
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                cts.Token.Register(() => reconnectDoneTcs.TrySetCanceled());
                await reconnectDoneTcs.Task;
            });
            var svc1 = new CoupleService(db1, discOptions, fakeClock, noti1, audit1, hookedLockHelper);
            return await svc1.CreateDisconnectionRequestAsync(userAId, new CreateCoupleDisconnectionRequest("Yeu cau tao khi dang o couple 1 tren 10 ky tu."), CancellationToken.None);
        });

        // Wait until Task 1 reaches the lock hook after looking up Couple 1
        var reachedLock = await Task.WhenAny(create1LookupDoneTcs.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(create1LookupDoneTcs.Task, reachedLock);

        // While Task 1 is paused, disconnect Couple 1 and reconnect User A to User C (Couple 2)
        await using (var db2 = new DatingWebDbContext(options))
        {
            var couple1 = await db2.Couples.FindAsync(couple1Id);
            couple1!.Disconnect(fakeClock.GetUtcNow().UtcDateTime);
            var members1 = await db2.CoupleMembers.Where(m => m.CoupleId == couple1Id).ToListAsync();
            foreach (var m in members1)
            {
                m.Leave(fakeClock.GetUtcNow().UtcDateTime);
            }

            // Create Couple 2 between User A and User C
            var couple2 = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
            db2.Couples.Add(couple2);
            db2.CoupleMembers.AddRange(
                CoupleMember.Create(couple2.Id, userAId, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
                CoupleMember.Create(couple2.Id, userCId, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
            await db2.SaveChangesAsync();
            couple2Id = couple2.Id;
        }

        // Another legitimate Create on Couple 2 by User C runs and completes
        Guid couple2ReqId;
        await using (var db3 = new DatingWebDbContext(options))
        {
            var noti3 = new NotificationWriter(db3, fakeClock);
            var audit3 = new AuditWriter(db3, fakeClock);
            var lockHelper3 = new TransactionLockHelper(db3);
            var svc3 = new CoupleService(db3, discOptions, fakeClock, noti3, audit3, lockHelper3);
            var createOn2 = await svc3.CreateDisconnectionRequestAsync(userCId, new CreateCoupleDisconnectionRequest("Yeu cau hop le tren couple 2 tren 10 ky tu."), CancellationToken.None);
            Assert.True(createOn2.IsSuccess);
            couple2ReqId = createOn2.Value!.Id;
        }

        // Signal Task 1 to proceed: it acquires lock on Couple 1, reads context -> Couple 2 != Couple 1
        reconnectDoneTcs.SetResult(true);

        var result1 = await taskCreate1;

        // Assertions:
        // 1. Task 1 does NOT throw SQL 1205
        // 2. Task 1 returns Conflict (CommonConflict) because context changed after lock
        Assert.False(result1.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, result1.Status);
        Assert.Equal(ErrorCodes.CommonConflict, result1.Error?.Code);

        // 3. Couple 2 is untouched by Task 1 (only User C's request exists on Couple 2)
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var requestsOnCouple2 = await verifyDb.CoupleDisconnectionRequests
                .Where(r => r.CoupleId == couple2Id)
                .ToListAsync();
            Assert.Single(requestsOnCouple2);
            Assert.Equal(couple2ReqId, requestsOnCouple2[0].Id);
            Assert.Equal(userCId, requestsOnCouple2[0].RequestedByUserId);
        }
    }

    [Fact]
    public async Task QA02_G02_L3_F02_Respond_PartnerRejected_HandlesExpiryCorrectly()
    {
        _fixture.AssertAvailable();
        var options = CreateOptions();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 7 });

        // Part A: Request is PartnerRejected and past ExpiresAt -> Respond triggers inline expiry, commits Expired
        Guid userAId, userBId, coupleId, reqId;
        var createdAtA = fakeClock.GetUtcNow().UtcDateTime.AddDays(-8);
        var expiresAtA = createdAtA.AddDays(7); // Expired 1 day ago

        await using (var db = new DatingWebDbContext(options))
        {
            var uA = await CreateUserWithProfileAsync(db, "l3_f02_a", "AURA-L3-F02-A");
            var uB = await CreateUserWithProfileAsync(db, "l3_f02_b", "AURA-L3-F02-B");
            userAId = uA.User.Id;
            userBId = uB.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(createdAtA), createdAtA);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userAId, CoupleMemberRole.Owner, createdAtA),
                CoupleMember.Create(couple.Id, userBId, CoupleMemberRole.Partner, createdAtA));

            var req = CoupleDisconnectionRequest.Create(
                couple.Id, userAId, "Ly do chia tay de test expired reject.",
                createdAtA, createdAtA.AddHours(72), expiresAtA);
            // Partner rejected it 6 days ago (when it was still open)
            req.Respond(userBId, "Partner tu choi chia tay tren 10 ky tu.", false, createdAtA.AddDays(2));
            db.CoupleDisconnectionRequests.Add(req);

            await db.SaveChangesAsync();
            coupleId = couple.Id;
            reqId = req.Id;
        }

        await using (var testDb = new DatingWebDbContext(options))
        {
            var noti = new NotificationWriter(testDb, fakeClock);
            var audit = new AuditWriter(testDb, fakeClock);
            var lockHelper = new TransactionLockHelper(testDb);
            var svc = new CoupleService(testDb, discOptions, fakeClock, noti, audit, lockHelper);

            // Partner calls Respond on the expired PartnerRejected request
            var respResult = await svc.RespondToDisconnectionRequestAsync(
                userBId, reqId,
                new RespondToCoupleDisconnectionRequest(true, "Thu phan hoi lai khi da het han tren 10 ky tu."),
                CancellationToken.None);

            // Returns Conflict indicating request expired
            Assert.False(respResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, respResult.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotPending, respResult.Error?.Code);
            Assert.Equal(CoupleDisconnectionMessages.RequestExpired, respResult.Error?.Message);
        }

        // Verify in DB: Request transitioned to Expired, IsOpen = 0, exactly 1 audit and 2 notifications
        await using (var verifyDb = new DatingWebDbContext(options))
        {
            var reqInDb = await verifyDb.CoupleDisconnectionRequests.FindAsync(reqId);
            Assert.NotNull(reqInDb);
            Assert.Equal(CoupleDisconnectionRequestStatus.Expired, reqInDb.Status);
            Assert.False(reqInDb.IsOpen);

            var audits = await verifyDb.AuditLogs
                .Where(a => a.Action == "Couple.DisconnectionRequest.Expired" && a.EntityId == reqId)
                .ToListAsync();
            Assert.Single(audits);

            var notis = await verifyDb.Notifications
                .Where(n => n.Title == "Couple cancellation request expired" && (n.UserId == userAId || n.UserId == userBId))
                .ToListAsync();
            Assert.Equal(2, notis.Count);
        }

        // Calling Respond again does NOT produce duplicate audits or notifications
        await using (var testDb2 = new DatingWebDbContext(options))
        {
            var noti2 = new NotificationWriter(testDb2, fakeClock);
            var audit2 = new AuditWriter(testDb2, fakeClock);
            var lockHelper2 = new TransactionLockHelper(testDb2);
            var svc2 = new CoupleService(testDb2, discOptions, fakeClock, noti2, audit2, lockHelper2);

            var respResult2 = await svc2.RespondToDisconnectionRequestAsync(
                userBId, reqId,
                new RespondToCoupleDisconnectionRequest(true, "Thu phan hoi lan nua tren 10 ky tu."),
                CancellationToken.None);

            Assert.False(respResult2.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, respResult2.Status);
        }

        await using (var verifyDb2 = new DatingWebDbContext(options))
        {
            var audits = await verifyDb2.AuditLogs
                .Where(a => a.Action == "Couple.DisconnectionRequest.Expired" && a.EntityId == reqId)
                .ToListAsync();
            Assert.Single(audits); // Still exactly 1
        }

        // Part B: Request is PartnerRejected and BEFORE ExpiresAt -> Respond rejected, DB remains PartnerRejected, IsOpen = 1
        Guid userCId, userDId, reqId2;
        var createdAtB = fakeClock.GetUtcNow().UtcDateTime.AddDays(-1);
        var expiresAtB = createdAtB.AddDays(7); // 6 days in future

        await using (var db = new DatingWebDbContext(options))
        {
            var uC = await CreateUserWithProfileAsync(db, "l3_f02_c", "AURA-L3-F02-C");
            var uD = await CreateUserWithProfileAsync(db, "l3_f02_d", "AURA-L3-F02-D");
            userCId = uC.User.Id;
            userDId = uD.User.Id;

            var couple = Couple.Create(DateOnly.FromDateTime(createdAtB), createdAtB);
            db.Couples.Add(couple);
            db.CoupleMembers.AddRange(
                CoupleMember.Create(couple.Id, userCId, CoupleMemberRole.Owner, createdAtB),
                CoupleMember.Create(couple.Id, userDId, CoupleMemberRole.Partner, createdAtB));

            var req2 = CoupleDisconnectionRequest.Create(
                couple.Id, userCId, "Ly do chia tay de test non-expired reject.",
                createdAtB, createdAtB.AddHours(72), expiresAtB);
            req2.Respond(userDId, "Partner tu choi chia tay tren 10 ky tu.", false, createdAtB.AddHours(12));
            db.CoupleDisconnectionRequests.Add(req2);

            await db.SaveChangesAsync();
            reqId2 = req2.Id;
        }

        await using (var testDb3 = new DatingWebDbContext(options))
        {
            var noti3 = new NotificationWriter(testDb3, fakeClock);
            var audit3 = new AuditWriter(testDb3, fakeClock);
            var lockHelper3 = new TransactionLockHelper(testDb3);
            var svc3 = new CoupleService(testDb3, discOptions, fakeClock, noti3, audit3, lockHelper3);

            var respResult3 = await svc3.RespondToDisconnectionRequestAsync(
                userDId, reqId2,
                new RespondToCoupleDisconnectionRequest(true, "Thu phan hoi lai khi chua het han tren 10 ky tu."),
                CancellationToken.None);

            Assert.False(respResult3.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, respResult3.Status);
            Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotPending, respResult3.Error?.Code);
            Assert.Equal(CoupleDisconnectionMessages.RequestNotPending, respResult3.Error?.Message);
        }

        // DB still has Status = PartnerRejected, IsOpen = 1, NO expiry audit
        await using (var verifyDb3 = new DatingWebDbContext(options))
        {
            var reqInDb2 = await verifyDb3.CoupleDisconnectionRequests.FindAsync(reqId2);
            Assert.NotNull(reqInDb2);
            Assert.Equal(CoupleDisconnectionRequestStatus.PartnerRejected, reqInDb2.Status);
            Assert.True(reqInDb2.IsOpen);

            var expiryAudits = await verifyDb3.AuditLogs
                .Where(a => a.Action == "Couple.DisconnectionRequest.Expired" && a.EntityId == reqId2)
                .ToListAsync();
            Assert.Empty(expiryAudits);
        }
    }

    private sealed class HookedTransactionLockHelper : ITransactionLockHelper
    {
        private readonly ITransactionLockHelper _inner;
        private readonly Func<Guid, Task> _beforeAcquireLock;

        public HookedTransactionLockHelper(ITransactionLockHelper inner, Func<Guid, Task> beforeAcquireLock)
        {
            _inner = inner;
            _beforeAcquireLock = beforeAcquireLock;
        }

        public async Task AcquireCoupleLockAsync(Guid coupleId, CancellationToken cancellationToken = default)
        {
            if (_beforeAcquireLock != null)
            {
                await _beforeAcquireLock(coupleId);
            }
            await _inner.AcquireCoupleLockAsync(coupleId, cancellationToken);
        }

        public Task<ApplicationResult<TResult>> ExecuteWithCoupleLockAsync<TResult>(
            Guid coupleId,
            Func<CancellationToken, Task<ApplicationResult<TResult>>> action,
            CancellationToken cancellationToken = default)
        {
            return _inner.ExecuteWithCoupleLockAsync(coupleId, action, cancellationToken);
        }
    }
}
