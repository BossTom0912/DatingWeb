using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.CoupleInvitations;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Dashboard;
using DatingWeb.Infrastructure.Files;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class CoupleLifecycleUnitTests
{
    private static DatingWebDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new DatingWebDbContext(options);
    }

    [Fact]
    public void Domain_DisconnectionRequest_Create_SetsSnapshotDeadlinesAndIsOpenTrue()
    {
        var coupleId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var now = new DateTime(2026, 11, 24, 10, 0, 0, DateTimeKind.Utc);
        var partnerDeadline = now.AddHours(72);
        var expiresAt = now.AddDays(7);

        var request = CoupleDisconnectionRequest.Create(
            coupleId,
            requesterId,
            "We have grown apart and want to separate.",
            now,
            partnerDeadline,
            expiresAt);

        Assert.Equal(coupleId, request.CoupleId);
        Assert.Equal(requesterId, request.RequestedByUserId);
        Assert.Equal(CoupleDisconnectionRequestStatus.PendingPartnerApproval, request.Status);
        Assert.True(request.IsOpen);
        Assert.True(request.IsUnresolved);
        Assert.Equal(partnerDeadline, request.PartnerDeadlineAt);
        Assert.Equal(expiresAt, request.ExpiresAt);
    }

    [Fact]
    public void Domain_DisconnectionRequest_RespondApprove_SetsPartnerApprovedAndIsOpenFalse()
    {
        var request = CoupleDisconnectionRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Reason for separating", DateTime.UtcNow);

        request.Respond(Guid.NewGuid(), "I agree to separate.", true, DateTime.UtcNow);

        Assert.Equal(CoupleDisconnectionRequestStatus.PartnerApproved, request.Status);
        Assert.False(request.IsOpen);
        Assert.False(request.IsUnresolved);
    }

    [Fact]
    public void Domain_DisconnectionRequest_RespondReject_SetsPartnerRejectedAndKeepsIsOpenTrue()
    {
        var request = CoupleDisconnectionRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Reason for separating", DateTime.UtcNow);

        request.Respond(Guid.NewGuid(), "I do not agree to separate.", false, DateTime.UtcNow);

        Assert.Equal(CoupleDisconnectionRequestStatus.PartnerRejected, request.Status);
        Assert.True(request.IsOpen);
        Assert.True(request.IsUnresolved);
        Assert.NotNull(request.ExpiresAt);
    }

    [Fact]
    public void Domain_DisconnectionRequest_Escalate_ClearsExpiresAtAndKeepsIsOpenTrue()
    {
        var request = CoupleDisconnectionRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Reason for separating", DateTime.UtcNow);
        request.Respond(Guid.NewGuid(), "I do not agree.", false, DateTime.UtcNow);

        request.EscalateToAdmin();

        Assert.Equal(CoupleDisconnectionRequestStatus.PendingAdminReview, request.Status);
        Assert.True(request.IsOpen);
        Assert.True(request.IsUnresolved);
        Assert.Null(request.ExpiresAt); // Admin reviews do not expire
    }

    [Theory]
    [InlineData(CoupleDisconnectionRequestStatus.PendingPartnerApproval)]
    [InlineData(CoupleDisconnectionRequestStatus.PartnerRejected)]
    [InlineData(CoupleDisconnectionRequestStatus.PendingAdminReview)]
    public void Domain_DisconnectionRequest_Withdraw_FromAllUnresolvedStates_SetsWithdrawnAndIsOpenFalse(CoupleDisconnectionRequestStatus initialStatus)
    {
        var request = CoupleDisconnectionRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Reason for separating", DateTime.UtcNow);

        if (initialStatus == CoupleDisconnectionRequestStatus.PartnerRejected)
        {
            request.Respond(Guid.NewGuid(), "Decline", false, DateTime.UtcNow);
        }
        else if (initialStatus == CoupleDisconnectionRequestStatus.PendingAdminReview)
        {
            request.Respond(Guid.NewGuid(), "Decline", false, DateTime.UtcNow);
            request.EscalateToAdmin();
        }

        Assert.Equal(initialStatus, request.Status);
        Assert.True(request.IsUnresolved);

        request.Withdraw(DateTime.UtcNow);

        Assert.Equal(CoupleDisconnectionRequestStatus.Withdrawn, request.Status);
        Assert.False(request.IsOpen);
        Assert.False(request.IsUnresolved);
    }

    [Theory]
    [InlineData(CoupleDisconnectionRequestStatus.PartnerApproved)]
    [InlineData(CoupleDisconnectionRequestStatus.AdminApproved)]
    [InlineData(CoupleDisconnectionRequestStatus.AdminRejected)]
    [InlineData(CoupleDisconnectionRequestStatus.Withdrawn)]
    [InlineData(CoupleDisconnectionRequestStatus.Expired)]
    public void Domain_DisconnectionRequest_Withdraw_FromTerminalStates_ThrowsInvalidOperationException(CoupleDisconnectionRequestStatus terminalStatus)
    {
        var request = CoupleDisconnectionRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Reason", DateTime.UtcNow);

        if (terminalStatus == CoupleDisconnectionRequestStatus.PartnerApproved)
            request.Respond(Guid.NewGuid(), "Yes", true, DateTime.UtcNow);
        else if (terminalStatus == CoupleDisconnectionRequestStatus.AdminApproved)
        {
            request.Respond(Guid.NewGuid(), "No", false, DateTime.UtcNow);
            request.EscalateToAdmin();
            request.ReviewByAdmin(Guid.NewGuid(), "Admin yes", true, DateTime.UtcNow);
        }
        else if (terminalStatus == CoupleDisconnectionRequestStatus.AdminRejected)
        {
            request.Respond(Guid.NewGuid(), "No", false, DateTime.UtcNow);
            request.EscalateToAdmin();
            request.ReviewByAdmin(Guid.NewGuid(), "Admin no", false, DateTime.UtcNow);
        }
        else if (terminalStatus == CoupleDisconnectionRequestStatus.Withdrawn)
            request.Withdraw(DateTime.UtcNow);
        else if (terminalStatus == CoupleDisconnectionRequestStatus.Expired)
            request.Expire(DateTime.UtcNow);

        Assert.Throws<InvalidOperationException>(() => request.Withdraw(DateTime.UtcNow));
    }

    [Fact]
    public void Domain_DisconnectionRequest_Expire_FromPendingAdminReview_ThrowsInvalidOperationException()
    {
        var request = CoupleDisconnectionRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Reason", DateTime.UtcNow);
        request.Respond(Guid.NewGuid(), "No", false, DateTime.UtcNow);
        request.EscalateToAdmin();

        Assert.Throws<InvalidOperationException>(() => request.Expire(DateTime.UtcNow));
    }

    [Fact]
    public void Domain_DisconnectionRequest_ReviewByAdmin_ApproveAndReject_SetsStatusAndIsOpenFalse()
    {
        var requestApprove = CoupleDisconnectionRequest.Create(Guid.NewGuid(), Guid.NewGuid(), "Reason", DateTime.UtcNow);
        requestApprove.Respond(Guid.NewGuid(), "No", false, DateTime.UtcNow);
        requestApprove.EscalateToAdmin();
        requestApprove.ReviewByAdmin(Guid.NewGuid(), "Approved by admin", true, DateTime.UtcNow);

        Assert.Equal(CoupleDisconnectionRequestStatus.AdminApproved, requestApprove.Status);
        Assert.False(requestApprove.IsOpen);

        var requestReject = CoupleDisconnectionRequest.Create(Guid.NewGuid(), Guid.NewGuid(), "Reason", DateTime.UtcNow);
        requestReject.Respond(Guid.NewGuid(), "No", false, DateTime.UtcNow);
        requestReject.EscalateToAdmin();
        requestReject.ReviewByAdmin(Guid.NewGuid(), "Rejected by admin", false, DateTime.UtcNow);

        Assert.Equal(CoupleDisconnectionRequestStatus.AdminRejected, requestReject.Status);
        Assert.False(requestReject.IsOpen);
    }

    [Fact]
    public async Task Service_ReasonValidation_EnforcesConfiguredMinAndMaxLength()
    {
        using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });
        var service = new CoupleService(db, options, fakeClock, new FakeNotificationWriter(), new FakeAuditWriter(), new FakeTransactionLockHelper(db));

        // Setup active couple
        var user = User.Create("u1@ex.com", "U1@EX.COM", "u1", "U1", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        var partner = User.Create("u2@ex.com", "U2@EX.COM", "u2", "U2", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        db.Users.AddRange(user, partner);
        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync();

        // 1. Reason shorter than 10 characters -> VALIDATION_MIN_LENGTH
        var shortResult = await service.CreateDisconnectionRequestAsync(user.Id, new CreateCoupleDisconnectionRequest("Too short"), CancellationToken.None);
        Assert.False(shortResult.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationMinLength, shortResult.Error?.Code);

        // 2. Reason longer than 1000 characters -> VALIDATION_MAX_LENGTH
        var longReason = new string('A', 1001);
        var longResult = await service.CreateDisconnectionRequestAsync(user.Id, new CreateCoupleDisconnectionRequest(longReason), CancellationToken.None);
        Assert.False(longResult.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationMaxLength, longResult.Error?.Code);

        // 3. Valid reason 10-1000 chars -> Success
        var validResult = await service.CreateDisconnectionRequestAsync(user.Id, new CreateCoupleDisconnectionRequest("This reason is valid and >= 10 characters."), CancellationToken.None);
        Assert.True(validResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Created, validResult.Status);
    }

    [Fact]
    public async Task Service_Escalate_Before72Hours_PendingPartnerApproval_FailsWithConflict()
    {
        using var db = CreateInMemoryDbContext();
        var startTime = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        var fakeClock = new FakeTimeProvider(startTime);
        var options = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });
        var service = new CoupleService(db, options, fakeClock, new FakeNotificationWriter(), new FakeAuditWriter(), new FakeTransactionLockHelper(db));

        var user = User.Create("u1@ex.com", "U1@EX.COM", "u1", "U1", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        var partner = User.Create("u2@ex.com", "U2@EX.COM", "u2", "U2", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        db.Users.AddRange(user, partner);
        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync();

        var createResult = await service.CreateDisconnectionRequestAsync(user.Id, new CreateCoupleDisconnectionRequest("Ly do chia tay hop le tren 10 ky tu."), CancellationToken.None);
        Assert.True(createResult.IsSuccess);
        var requestId = createResult.Value!.Id;

        // Advance 71 hours (before 72 hours deadline)
        fakeClock.Advance(TimeSpan.FromHours(71));

        var escalateResult = await service.EscalateDisconnectionRequestAsync(user.Id, requestId, CancellationToken.None);
        Assert.False(escalateResult.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotEscalatable, escalateResult.Error?.Code);

        // Advance 1 more hour (now at 72 hours)
        fakeClock.Advance(TimeSpan.FromHours(1));

        var escalateAfter72h = await service.EscalateDisconnectionRequestAsync(user.Id, requestId, CancellationToken.None);
        Assert.True(escalateAfter72h.IsSuccess);
        Assert.Equal("PendingAdminReview", escalateAfter72h.Value!.Status);
        Assert.Null(escalateAfter72h.Value.ExpiresAt); // Admin review does not expire
    }

    [Fact]
    public async Task Service_Escalate_PartnerRejected_Before72Hours_SucceedsImmediately()
    {
        using var db = CreateInMemoryDbContext();
        var startTime = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        var fakeClock = new FakeTimeProvider(startTime);
        var options = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });
        var service = new CoupleService(db, options, fakeClock, new FakeNotificationWriter(), new FakeAuditWriter(), new FakeTransactionLockHelper(db));

        var user = User.Create("u1@ex.com", "U1@EX.COM", "u1", "U1", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        var partner = User.Create("u2@ex.com", "U2@EX.COM", "u2", "U2", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        db.Users.AddRange(user, partner);
        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync();

        var createResult = await service.CreateDisconnectionRequestAsync(user.Id, new CreateCoupleDisconnectionRequest("Ly do chia tay hop le tren 10 ky tu."), CancellationToken.None);
        var requestId = createResult.Value!.Id;

        // Partner rejects within 2 hours
        fakeClock.Advance(TimeSpan.FromHours(2));
        var rejectResult = await service.RespondToDisconnectionRequestAsync(partner.Id, requestId, new RespondToCoupleDisconnectionRequest(false, "Khong dong y ly do nay tren 10 ky tu."), CancellationToken.None);
        Assert.True(rejectResult.IsSuccess);
        Assert.Equal("PartnerRejected", rejectResult.Value!.Status);

        // Requester escalates immediately (only 2 hours in, well before 72 hours)
        var escalateResult = await service.EscalateDisconnectionRequestAsync(user.Id, requestId, CancellationToken.None);
        Assert.True(escalateResult.IsSuccess);
        Assert.Equal("PendingAdminReview", escalateResult.Value!.Status);
        Assert.Null(escalateResult.Value.ExpiresAt);
    }

    [Fact]
    public async Task Service_Cooldown_AdminRejectedWithin7Days_BlocksRequester_DoesNotBlockPartner()
    {
        using var db = CreateInMemoryDbContext();
        var startTime = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        var fakeClock = new FakeTimeProvider(startTime);
        var options = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, AdminRejectCooldownDays = 7 });
        var service = new CoupleService(db, options, fakeClock, new FakeNotificationWriter(), new FakeAuditWriter(), new FakeTransactionLockHelper(db));

        var requester = User.Create("u1@ex.com", "U1@EX.COM", "u1", "U1", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        var partner = User.Create("u2@ex.com", "U2@EX.COM", "u2", "U2", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        var admin = User.Create("admin@ex.com", "ADMIN@EX.COM", "admin", "Admin", "pwd", fakeClock.GetUtcNow().UtcDateTime);
        db.Users.AddRange(requester, partner, admin);
        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, requester.Id, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync();

        // 1. Create request, reject by partner, escalate, reject by admin
        var req = await service.CreateDisconnectionRequestAsync(requester.Id, new CreateCoupleDisconnectionRequest("Ly do chia tay hop le tren 10 ky tu."), CancellationToken.None);
        await service.RespondToDisconnectionRequestAsync(partner.Id, req.Value!.Id, new RespondToCoupleDisconnectionRequest(false, "Toi khong dong y chia tay."), CancellationToken.None);
        await service.EscalateDisconnectionRequestAsync(requester.Id, req.Value.Id, CancellationToken.None);

        var adminReject = await service.ReviewDisconnectionRequestByAdminAsync(admin.Id, req.Value.Id, new ReviewCoupleDisconnectionRequestByAdmin(false, "Admin tu choi don yeu cau khong du can cu."), CancellationToken.None);
        Assert.True(adminReject.IsSuccess);
        Assert.Equal("AdminRejected", adminReject.Value!.Status);

        // 2. Advance 3 days: Requester tries to submit again -> BLOCKED with 409 CooldownActive and nextAllowedAt
        fakeClock.Advance(TimeSpan.FromDays(3));
        var blockedRequester = await service.CreateDisconnectionRequestAsync(requester.Id, new CreateCoupleDisconnectionRequest("Thu gui lai don chia tay lan 2."), CancellationToken.None);
        Assert.False(blockedRequester.IsSuccess);
        Assert.Equal(ErrorCodes.CoupleDisconnectionCooldownActive, blockedRequester.Error?.Code);
        Assert.NotNull(blockedRequester.Error?.Details);

        // 3. Partner tries to submit: PARTNER IS NOT BLOCKED!
        var partnerReq = await service.CreateDisconnectionRequestAsync(partner.Id, new CreateCoupleDisconnectionRequest("Partner tao don rieng khong bi chan."), CancellationToken.None);
        Assert.True(partnerReq.IsSuccess);
        Assert.Equal("PendingPartnerApproval", partnerReq.Value!.Status);
        Assert.Equal(partner.Id, partnerReq.Value.RequestedByUserId);
    }

    [Fact]
    public async Task Service_ExpiryProcessor_SweepsExpiredRequests_LeavesAdminReviewUntouched()
    {
        using var db = CreateInMemoryDbContext();
        var startTime = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        var fakeClock = new FakeTimeProvider(startTime);
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var processor = new CoupleDisconnectionExpiryProcessor(db, fakeClock, notiWriter, auditWriter, lockHelper, NullLogger<CoupleDisconnectionExpiryProcessor>.Instance);

        var couple1 = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        var couple2 = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.AddRange(couple1, couple2);

        // Request 1: PendingPartnerApproval expired (created 8 days ago)
        var req1 = CoupleDisconnectionRequest.Create(
            couple1.Id, Guid.NewGuid(), "Reason 1 over 10 chars",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-8),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-5),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-1));
        db.CoupleDisconnectionRequests.Add(req1);

        // Request 2: PendingAdminReview (escalated 10 days ago, never expires)
        var req2 = CoupleDisconnectionRequest.Create(
            couple2.Id, Guid.NewGuid(), "Reason 2 over 10 chars",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-10),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-7),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-3));
        req2.Respond(Guid.NewGuid(), "Decline over 10 chars", false, fakeClock.GetUtcNow().UtcDateTime.AddDays(-7));
        req2.EscalateToAdmin();
        db.CoupleDisconnectionRequests.Add(req2);
        await db.SaveChangesAsync();

        // Run processor
        var processed = await processor.ProcessExpiredRequestsAsync();
        Assert.Equal(1, processed);

        var reloaded1 = await db.CoupleDisconnectionRequests.FindAsync(req1.Id);
        Assert.Equal(CoupleDisconnectionRequestStatus.Expired, reloaded1!.Status);
        Assert.False(reloaded1.IsOpen);

        var reloaded2 = await db.CoupleDisconnectionRequests.FindAsync(req2.Id);
        Assert.Equal(CoupleDisconnectionRequestStatus.PendingAdminReview, reloaded2!.Status);
        Assert.True(reloaded2.IsOpen); // Untouched!
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(-1, 7)]
    [InlineData(7, 0)]
    [InlineData(7, -1)]
    public void OptionsValidation_RejectsNonPositiveValues(int requestExpiryDays, int adminRejectCooldownDays)
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{CoupleDisconnectionOptions.SectionName}:RequestExpiryDays"] = requestExpiryDays.ToString(),
            [$"{CoupleDisconnectionOptions.SectionName}:AdminRejectCooldownDays"] = adminRejectCooldownDays.ToString()
        }).Build();

        services.AddOptions<CoupleDisconnectionOptions>()
            .Bind(config.GetSection(CoupleDisconnectionOptions.SectionName))
            .Validate(options => options.MinReasonLength > 0, "MinReasonLength must be positive.")
            .Validate(options => options.MaxReasonLength >= options.MinReasonLength, "MaxReasonLength error.")
            .Validate(options => options.PartnerResponseHours > 0, "PartnerResponseHours must be positive.")
            .Validate(options => options.RequestExpiryDays > 0, "CoupleDisconnection:RequestExpiryDays must be positive.")
            .Validate(options => options.AdminRejectCooldownDays > 0, "CoupleDisconnection:AdminRejectCooldownDays must be positive.")
            .ValidateOnStart();

        var sp = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<IOptions<CoupleDisconnectionOptions>>().Value);
    }

    [Fact]
    public void OptionsValidation_AcceptsPositiveValuesAndDefaults()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{CoupleDisconnectionOptions.SectionName}:RequestExpiryDays"] = "14",
            [$"{CoupleDisconnectionOptions.SectionName}:AdminRejectCooldownDays"] = "14"
        }).Build();

        services.AddOptions<CoupleDisconnectionOptions>()
            .Bind(config.GetSection(CoupleDisconnectionOptions.SectionName))
            .Validate(options => options.MinReasonLength > 0, "MinReasonLength must be positive.")
            .Validate(options => options.MaxReasonLength >= options.MinReasonLength, "MaxReasonLength error.")
            .Validate(options => options.PartnerResponseHours > 0, "PartnerResponseHours must be positive.")
            .Validate(options => options.RequestExpiryDays > 0, "CoupleDisconnection:RequestExpiryDays must be positive.")
            .Validate(options => options.AdminRejectCooldownDays > 0, "CoupleDisconnection:AdminRejectCooldownDays must be positive.")
            .ValidateOnStart();

        var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<IOptions<CoupleDisconnectionOptions>>().Value;
        Assert.Equal(14, options.RequestExpiryDays);
        Assert.Equal(14, options.AdminRejectCooldownDays);
    }

    [Fact]
    public async Task Withdraw_VisibilityCheck_OutsiderReturns404_PartnerReturns403_RequesterSucceeds()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var discOptions = Options.Create(new CoupleDisconnectionOptions());
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        var userA = Guid.NewGuid(); // Requester
        var userB = Guid.NewGuid(); // Partner
        var userOutsider = Guid.NewGuid(); // Outsider

        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));

        var request = CoupleDisconnectionRequest.Create(
            couple.Id, userA, "Reason over 10 chars",
            fakeClock.GetUtcNow().UtcDateTime,
            fakeClock.GetUtcNow().UtcDateTime.AddHours(72),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(7));
        db.CoupleDisconnectionRequests.Add(request);
        await db.SaveChangesAsync();

        // 1. Outsider on existing request -> 404
        var outsiderResult = await service.WithdrawDisconnectionRequestAsync(userOutsider, request.Id, CancellationToken.None);
        Assert.False(outsiderResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, outsiderResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, outsiderResult.Error?.Code);

        // 2. Outsider on non-existent request -> 404
        var outsiderNonExistent = await service.WithdrawDisconnectionRequestAsync(userOutsider, Guid.NewGuid(), CancellationToken.None);
        Assert.False(outsiderNonExistent.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, outsiderNonExistent.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, outsiderNonExistent.Error?.Code);

        // 3. Partner on request -> 403 Forbidden
        var partnerResult = await service.WithdrawDisconnectionRequestAsync(userB, request.Id, CancellationToken.None);
        Assert.False(partnerResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Forbidden, partnerResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestRequesterOnly, partnerResult.Error?.Code);

        // 4. Requester on request -> 200 OK
        var requesterResult = await service.WithdrawDisconnectionRequestAsync(userA, request.Id, CancellationToken.None);
        Assert.True(requesterResult.IsSuccess);
        Assert.Equal("Withdrawn", requesterResult.Value!.Status);
        Assert.False(requesterResult.Value.CanWithdraw);
    }

    [Fact]
    public async Task Processor_FaultInjection_ClearsChangeTracker_DoesNotLeakFailedItemToNextItem()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var faultingNotiWriter = new FaultInjectingNotificationWriter(failOnCallNumber: 1);
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var processor = new CoupleDisconnectionExpiryProcessor(db, fakeClock, faultingNotiWriter, auditWriter, lockHelper, NullLogger<CoupleDisconnectionExpiryProcessor>.Instance);

        var couple1 = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        var couple2 = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.AddRange(couple1, couple2);

        // Request 1: will fail on StageEventNotificationsAsync
        var req1 = CoupleDisconnectionRequest.Create(
            couple1.Id, Guid.NewGuid(), "Reason 1 over 10 chars",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-8),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-5),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-1));
        db.CoupleDisconnectionRequests.Add(req1);

        // Request 2: should succeed
        var req2 = CoupleDisconnectionRequest.Create(
            couple2.Id, Guid.NewGuid(), "Reason 2 over 10 chars",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-8),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-5),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-1));
        db.CoupleDisconnectionRequests.Add(req2);
        await db.SaveChangesAsync();

        var processed = await processor.ProcessExpiredRequestsAsync();
        Assert.Equal(1, processed);

        var reloaded1 = await db.CoupleDisconnectionRequests.FindAsync(req1.Id);
        // Request 1 must NOT be expired (it was rolled back and cleared from ChangeTracker)
        Assert.Equal(CoupleDisconnectionRequestStatus.PendingPartnerApproval, reloaded1!.Status);
        Assert.True(reloaded1.IsOpen);

        var reloaded2 = await db.CoupleDisconnectionRequests.FindAsync(req2.Id);
        // Request 2 was processed and committed successfully
        Assert.Equal(CoupleDisconnectionRequestStatus.Expired, reloaded2!.Status);
        Assert.False(reloaded2.IsOpen);
    }

    [Fact]
    public async Task Create_EligibleExpiredRequest_ExpiresOldRequestAndCreatesNewRequest()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var discOptions = Options.Create(new CoupleDisconnectionOptions());
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));

        // Expired old request created 8 days ago
        var oldReq = CoupleDisconnectionRequest.Create(
            couple.Id, userA, "Old request reason over 10 chars",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-8),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-5),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-1));
        db.CoupleDisconnectionRequests.Add(oldReq);
        await db.SaveChangesAsync();

        // Create new request without running worker
        var createResult = await service.CreateDisconnectionRequestAsync(userA, new CreateCoupleDisconnectionRequest("New request reason over 10 chars"), CancellationToken.None);
        Assert.True(createResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Created, createResult.Status);

        var reloadedOld = await db.CoupleDisconnectionRequests.FindAsync(oldReq.Id);
        Assert.Equal(CoupleDisconnectionRequestStatus.Expired, reloadedOld!.Status);
        Assert.False(reloadedOld.IsOpen);

        // Verify audit log for Disconnect.Expired was staged
        Assert.Contains(auditWriter.Logs, log => log.action == "Couple.DisconnectionRequest.Expired" && log.entityId == oldReq.Id);
    }

    [Fact]
    public async Task Create_PendingAdminReviewRequest_DoesNotExpireAndReturnsConflict()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var discOptions = Options.Create(new CoupleDisconnectionOptions());
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var couple = Couple.Create(DateOnly.FromDateTime(fakeClock.GetUtcNow().UtcDateTime), fakeClock.GetUtcNow().UtcDateTime);
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));

        var req = CoupleDisconnectionRequest.Create(
            couple.Id, userA, "Escalated request reason",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-10),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-7),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-3));
        req.Respond(userB, "Decline over 10 chars", false, fakeClock.GetUtcNow().UtcDateTime.AddDays(-7));
        req.EscalateToAdmin();
        db.CoupleDisconnectionRequests.Add(req);
        await db.SaveChangesAsync();

        var createResult = await service.CreateDisconnectionRequestAsync(userA, new CreateCoupleDisconnectionRequest("Another attempt reason over 10 chars"), CancellationToken.None);
        Assert.False(createResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, createResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestAlreadyPending, createResult.Error?.Code);

        var reloaded = await db.CoupleDisconnectionRequests.FindAsync(req.Id);
        Assert.Equal(CoupleDisconnectionRequestStatus.PendingAdminReview, reloaded!.Status);
        Assert.True(reloaded.IsOpen);
    }

    [Fact]
    public async Task Accept_CancelsOtherPendingInvitations_StagesCancelledNotificationAndAudit()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var service = new CoupleInvitationService(db, fakeClock, notiWriter, auditWriter);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var userC = Guid.NewGuid();

        db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));

        var profileA = UserProfile.Create(userA, "User A", "AURA-A", fakeClock.GetUtcNow().UtcDateTime);
        var profileB = UserProfile.Create(userB, "User B", "AURA-B", fakeClock.GetUtcNow().UtcDateTime);
        var profileC = UserProfile.Create(userC, "User C", "AURA-C", fakeClock.GetUtcNow().UtcDateTime);
        db.UserProfiles.AddRange(profileA, profileB, profileC);

        // Invitation 1: A -> B
        var inv1 = CoupleInvitation.Create(userA, userB, "AURA-B", fakeClock.GetUtcNow().UtcDateTime.AddDays(7), fakeClock.GetUtcNow().UtcDateTime);
        // Invitation 2: A -> C
        var inv2 = CoupleInvitation.Create(userA, userC, "AURA-C", fakeClock.GetUtcNow().UtcDateTime.AddDays(7), fakeClock.GetUtcNow().UtcDateTime);
        db.CoupleInvitations.AddRange(inv1, inv2);
        await db.SaveChangesAsync();

        // User B accepts Invitation 1
        var acceptResult = await service.AcceptAsync(userB, inv1.Id, new AcceptCoupleInvitationRequest(null), CancellationToken.None);
        Assert.True(acceptResult.IsSuccess);

        // Other invitation A -> C must be Cancelled
        var reloaded2 = await db.CoupleInvitations.FindAsync(inv2.Id);
        Assert.Equal(CoupleInvitationStatus.Cancelled, reloaded2!.Status);

        // Notification for User C must be staged
        Assert.Contains(notiWriter.Dispatches, d => d.eventName == "Invitation.Cancelled" && d.items.Any(i => i.RecipientUserId == userC));

        // Audit log for A -> C must be staged
        Assert.Contains(auditWriter.Logs, l => l.action == "Couple.Invitation.Cancelled" && l.entityId == inv2.Id);
    }

    [Fact]
    public async Task Accept_ExpiredInvitation_StagesExpiredNotificationAndAudit()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var service = new CoupleInvitationService(db, fakeClock, notiWriter, auditWriter);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();

        var profileA = UserProfile.Create(userA, "User A", "AURA-A", fakeClock.GetUtcNow().UtcDateTime);
        var profileB = UserProfile.Create(userB, "User B", "AURA-B", fakeClock.GetUtcNow().UtcDateTime);
        db.UserProfiles.AddRange(profileA, profileB);

        var expiredInv = CoupleInvitation.Create(
            userA, userB, "AURA-B",
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-1),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(-8));
        db.CoupleInvitations.Add(expiredInv);
        await db.SaveChangesAsync();

        var acceptResult = await service.AcceptAsync(userB, expiredInv.Id, new AcceptCoupleInvitationRequest(null), CancellationToken.None);
        Assert.False(acceptResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, acceptResult.Status);
        Assert.Equal(ErrorCodes.InvitationExpired, acceptResult.Error?.Code);

        var reloaded = await db.CoupleInvitations.FindAsync(expiredInv.Id);
        Assert.Equal(CoupleInvitationStatus.Expired, reloaded!.Status);

        // Dispatches must contain Invitation.Expired for both A and B
        Assert.Contains(notiWriter.Dispatches, d => d.eventName == "Invitation.Expired" && d.items.Any(i => i.RecipientUserId == userA) && d.items.Any(i => i.RecipientUserId == userB));

        // Audit log must be staged
        Assert.Contains(auditWriter.Logs, l => l.action == "Couple.Invitation.Expired" && l.entityId == expiredInv.Id);
    }

    [Fact]
    public async Task G02_L2_F01_CreateDisconnectionRequest_NoActiveCouple_ReturnsNotFound()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var randomUserId = Guid.NewGuid();
        var result = await service.CreateDisconnectionRequestAsync(randomUserId, new CreateCoupleDisconnectionRequest("Ly do chia tay hop le tren 10 ky tu."), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, result.Status);
        Assert.Equal(ErrorCodes.CoupleNotFound, result.Error?.Code);
    }

    [Fact]
    public async Task G02_L2_F05_Withdraw_VisibilityCheck_FormerMemberReturnsConflict_OutsiderReturnsNotFound()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 14 });
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var outsider = Guid.NewGuid();

        var couple = Couple.Create(new DateOnly(2026, 1, 1), fakeClock.GetUtcNow().UtcDateTime);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, fakeClock.GetUtcNow().UtcDateTime),
            CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, fakeClock.GetUtcNow().UtcDateTime));

        var request = CoupleDisconnectionRequest.Create(
            couple.Id, userA, "Ly do muon chia tay hop le tren 10 ky tu.",
            fakeClock.GetUtcNow().UtcDateTime,
            fakeClock.GetUtcNow().UtcDateTime.AddHours(72),
            fakeClock.GetUtcNow().UtcDateTime.AddDays(14));
        db.CoupleDisconnectionRequests.Add(request);
        await db.SaveChangesAsync();

        // 1. Outsider calls Withdraw -> 404 CoupleDisconnectionRequestNotFound
        var outsiderRes = await service.WithdrawDisconnectionRequestAsync(outsider, request.Id, CancellationToken.None);
        Assert.False(outsiderRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, outsiderRes.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotFound, outsiderRes.Error?.Code);

        // 2. Partner responds approve -> Disconnects couple
        var approveRes = await service.RespondToDisconnectionRequestAsync(userB, request.Id, new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay tren 10 ky tu."), CancellationToken.None);
        Assert.True(approveRes.IsSuccess);

        // 3. Former member (userA) calls Withdraw after couple disconnected -> 409 CommonConflict per §4.6
        var formerMemberWithdraw = await service.WithdrawDisconnectionRequestAsync(userA, request.Id, CancellationToken.None);
        Assert.False(formerMemberWithdraw.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, formerMemberWithdraw.Status);
        Assert.Equal(ErrorCodes.CommonConflict, formerMemberWithdraw.Error?.Code);

        // 4. Former member (userB) calls Respond on already disconnected couple -> 409 CoupleDisconnectionRequestNotPending
        var formerMemberRespond = await service.RespondToDisconnectionRequestAsync(userB, request.Id, new RespondToCoupleDisconnectionRequest(true, "Dong y chia tay tren 10 ky tu."), CancellationToken.None);
        Assert.False(formerMemberRespond.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, formerMemberRespond.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotPending, formerMemberRespond.Error?.Code);

        // 5. Former member (userA) calls Escalate on already disconnected couple -> 409 CoupleDisconnectionRequestNotEscalatable
        var formerMemberEscalate = await service.EscalateDisconnectionRequestAsync(userA, request.Id, CancellationToken.None);
        Assert.False(formerMemberEscalate.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, formerMemberEscalate.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotEscalatable, formerMemberEscalate.Error?.Code);
    }

    [Fact]
    public async Task G02_L3_F02_Respond_PartnerRejected_Expired_ExpiresInlineAndReturnsConflict()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 7 });
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var createdAt = fakeClock.GetUtcNow().UtcDateTime.AddDays(-8);
        var expiresAt = createdAt.AddDays(7); // expired 1 day ago

        var couple = Couple.Create(new DateOnly(2026, 1, 1), createdAt);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, createdAt),
            CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, createdAt));

        var req = CoupleDisconnectionRequest.Create(couple.Id, userA, "Ly do muon chia tay tren 10 ky tu.", createdAt, createdAt.AddHours(72), expiresAt);
        req.Respond(userB, "Partner tu choi chia tay tren 10 ky tu.", false, createdAt.AddDays(2));
        db.CoupleDisconnectionRequests.Add(req);
        await db.SaveChangesAsync();

        // Partner calls Respond on the expired PartnerRejected request
        var respResult = await service.RespondToDisconnectionRequestAsync(
            userB, req.Id,
            new RespondToCoupleDisconnectionRequest(true, "Thu phan hoi tren 10 ky tu."),
            CancellationToken.None);

        Assert.False(respResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, respResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotPending, respResult.Error?.Code);
        Assert.Equal(CoupleDisconnectionMessages.RequestExpired, respResult.Error?.Message);

        var reloaded = await db.CoupleDisconnectionRequests.FindAsync(req.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(CoupleDisconnectionRequestStatus.Expired, reloaded.Status);
        Assert.False(reloaded.IsOpen);
    }

    [Fact]
    public async Task G02_L3_F02_Respond_PartnerRejected_NotExpired_ReturnsConflictNotPending()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72, RequestExpiryDays = 7 });
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var createdAt = fakeClock.GetUtcNow().UtcDateTime.AddDays(-1);
        var expiresAt = createdAt.AddDays(7); // expires in 6 days

        var couple = Couple.Create(new DateOnly(2026, 1, 1), createdAt);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA, CoupleMemberRole.Owner, createdAt),
            CoupleMember.Create(couple.Id, userB, CoupleMemberRole.Partner, createdAt));

        var req = CoupleDisconnectionRequest.Create(couple.Id, userA, "Ly do muon chia tay tren 10 ky tu.", createdAt, createdAt.AddHours(72), expiresAt);
        req.Respond(userB, "Partner tu choi chia tay tren 10 ky tu.", false, createdAt.AddHours(12));
        db.CoupleDisconnectionRequests.Add(req);
        await db.SaveChangesAsync();

        // Partner calls Respond on the non-expired PartnerRejected request
        var respResult = await service.RespondToDisconnectionRequestAsync(
            userB, req.Id,
            new RespondToCoupleDisconnectionRequest(true, "Thu phan hoi tren 10 ky tu."),
            CancellationToken.None);

        Assert.False(respResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, respResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectionRequestNotPending, respResult.Error?.Code);
        Assert.Equal(CoupleDisconnectionMessages.RequestNotPending, respResult.Error?.Message);

        var reloaded = await db.CoupleDisconnectionRequests.FindAsync(req.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(CoupleDisconnectionRequestStatus.PartnerRejected, reloaded.Status);
        Assert.True(reloaded.IsOpen);
    }

    private sealed class FaultInjectingNotificationWriter : INotificationWriter
    {
        private readonly int _failOnCallNumber;
        private int _callCount;

        public FaultInjectingNotificationWriter(int failOnCallNumber)
        {
            _failOnCallNumber = failOnCallNumber;
        }

        public Task StageEventNotificationsAsync(Guid eventId, string eventName, IReadOnlyCollection<NotificationDispatchItem> items, CancellationToken cancellationToken = default)
        {
            _callCount++;
            if (_callCount == _failOnCallNumber)
            {
                throw new InvalidOperationException($"Fault injected on call {_callCount}");
            }
            return Task.CompletedTask;
        }

        public void StageSingle(Guid recipientUserId, byte type, string title, string message, string? dataJson = null, Guid? eventId = null) { }
    }

    private sealed class FakeNotificationWriter : INotificationWriter
    {
        public List<(Guid eventId, string eventName, IReadOnlyCollection<NotificationDispatchItem> items)> Dispatches { get; } = new();

        public Task StageEventNotificationsAsync(Guid eventId, string eventName, IReadOnlyCollection<NotificationDispatchItem> items, CancellationToken cancellationToken = default)
        {
            Dispatches.Add((eventId, eventName, items));
            return Task.CompletedTask;
        }

        public void StageSingle(Guid recipientUserId, byte type, string title, string message, string? dataJson = null, Guid? eventId = null) { }
    }

    private sealed class FakeAuditWriter : IAuditWriter
    {
        public List<(Guid? actorUserId, string action, string entityName, Guid? entityId)> Logs { get; } = new();

        public void Stage(Guid? actorUserId, string action, string entityName, Guid? entityId, string? oldValueJson = null, string? newValueJson = null, Guid? eventId = null, Guid? correlationId = null, string? requestPath = null, string? httpMethod = null, string? ipAddress = null, string? userAgent = null)
        {
            Logs.Add((actorUserId, action, entityName, entityId));
        }
    }

    private sealed class FakeTransactionLockHelper : ITransactionLockHelper
    {
        private readonly DatingWebDbContext _db;
        public FakeTransactionLockHelper(DatingWebDbContext db) => _db = db;
        public Task AcquireCoupleLockAsync(Guid coupleId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ApplicationResult<TResult>> ExecuteWithCoupleLockAsync<TResult>(Guid coupleId, Func<CancellationToken, Task<ApplicationResult<TResult>>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
    }

    private sealed class FakeRealtimeCoupleNotifier : IRealtimeCoupleNotifier
    {
        public List<(Guid[] UserIds, string EventType, object? Payload)> SentEvents { get; } = new();

        public Task NotifyUsersAsync(
            IEnumerable<Guid> userIds,
            string eventType,
            object? payload = null,
            CancellationToken cancellationToken = default)
        {
            SentEvents.Add((userIds.Distinct().ToArray(), eventType, payload));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHeroFileStorageService(DatingWebDbContext db) : IFileStorageService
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

        public async Task ValidateFileOwnershipAndPurposeAsync(
            Guid fileId,
            FilePurpose expectedPurpose,
            Guid expectedOwnerUserId,
            CancellationToken cancellationToken = default)
        {
            var file = await db.Files.FirstOrDefaultAsync(f => f.Id == fileId && !f.IsDeleted, cancellationToken);
            if (file is null || file.OwnerUserId != expectedOwnerUserId)
            {
                throw new FileOperationException(ApplicationResultStatus.NotFound, ErrorCodes.FileNotFound, "File not found.");
            }

            if (file.Purpose != (byte)expectedPurpose)
            {
                throw new FileOperationException(ApplicationResultStatus.UnprocessableEntity, ErrorCodes.FileAttachInvalidProvenance, "Invalid file purpose.");
            }
        }
    }

    [Fact]
    public async Task HeroBackground_SetDeclineAcceptAndClear_EnforcesOneSideAndPartnerSyncRules()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions());
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var realtime = new FakeRealtimeCoupleNotifier();
        var fileStorage = new FakeHeroFileStorageService(db);
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper, realtime, fileStorage);

        var now = fakeClock.GetUtcNow().UtcDateTime;
        var userA = User.Create("ha@example.com", "HA@EXAMPLE.COM", "hero_a", "HERO_A", "hash", now);
        var userB = User.Create("hb@example.com", "HB@EXAMPLE.COM", "hero_b", "HERO_B", "hash", now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(
            UserProfile.Create(userA.Id, "Minh", "AURA-HA1", now),
            UserProfile.Create(userB.Id, "Thảo", "AURA-HB2", now));

        var couple = Couple.Create(new DateOnly(2026, 1, 1), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));

        var file1 = UploadedFile.Create(
            Guid.NewGuid(), userA.Id, "hero1.png", "hero1.png", "image/png", 120,
            FileStorageProviders.Local, "couple-hero-backgrounds/2026/11/hero1.png",
            (byte)FilePurpose.CoupleHeroBackground, "h1", couple.Id, now);
        var file2 = UploadedFile.Create(
            Guid.NewGuid(), userA.Id, "hero2.png", "hero2.png", "image/png", 120,
            FileStorageProviders.Local, "couple-hero-backgrounds/2026/11/hero2.png",
            (byte)FilePurpose.CoupleHeroBackground, "h2", couple.Id, now);
        db.Files.AddRange(file1, file2);
        await db.SaveChangesAsync();

        // 1. User A uploads hero background -> updates ONLY User A, notifies User B to sync
        var setRes1 = await service.SetHeroBackgroundAsync(userA.Id, new SetCoupleHeroBackgroundRequest(file1.Id), CancellationToken.None);
        Assert.True(setRes1.IsSuccess);
        Assert.Equal($"/api/files/{file1.Id}/content", setRes1.Value!.HeroBackgroundUrl);
        Assert.NotNull(setRes1.Value.PendingHeroSync);
        Assert.Equal(userB.Id, setRes1.Value.PendingHeroSync!.TargetUserId);
        Assert.Equal("Pending", setRes1.Value.PendingHeroSync.Status);

        var memberA = await db.CoupleMembers.SingleAsync(m => m.CoupleId == couple.Id && m.UserId == userA.Id);
        var memberB = await db.CoupleMembers.SingleAsync(m => m.CoupleId == couple.Id && m.UserId == userB.Id);
        Assert.Equal(file1.Id, memberA.HeroBackgroundFileId);
        Assert.Null(memberB.HeroBackgroundFileId);

        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.HeroBackgroundChanged && e.UserIds.Contains(userB.Id));
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.NotificationChanged && e.UserIds.Contains(userB.Id));

        // 2. User B declines -> User B remains default (null) while User A retains file1
        realtime.SentEvents.Clear();
        var declineRes = await service.RespondToHeroBackgroundSyncAsync(
            userB.Id,
            setRes1.Value.PendingHeroSync.Id,
            new RespondCoupleHeroBackgroundSyncRequest(false),
            CancellationToken.None);
        Assert.True(declineRes.IsSuccess);
        Assert.Null(declineRes.Value!.HeroBackgroundUrl);
        Assert.Null(declineRes.Value.PendingHeroSync);

        Assert.Equal(file1.Id, (await db.CoupleMembers.SingleAsync(m => m.Id == memberA.Id)).HeroBackgroundFileId);
        Assert.Null((await db.CoupleMembers.SingleAsync(m => m.Id == memberB.Id)).HeroBackgroundFileId);
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.HeroBackgroundChanged && e.UserIds.Contains(userA.Id));

        // 3. User A uploads file2 and User B accepts -> both sides now display file2
        var setRes2 = await service.SetHeroBackgroundAsync(userA.Id, new SetCoupleHeroBackgroundRequest(file2.Id), CancellationToken.None);
        Assert.True(setRes2.IsSuccess);
        var acceptRes = await service.RespondToHeroBackgroundSyncAsync(
            userB.Id,
            setRes2.Value!.PendingHeroSync!.Id,
            new RespondCoupleHeroBackgroundSyncRequest(true),
            CancellationToken.None);
        Assert.True(acceptRes.IsSuccess);
        Assert.Equal($"/api/files/{file2.Id}/content", acceptRes.Value!.HeroBackgroundUrl);
        Assert.Null(acceptRes.Value.PendingHeroSync);
        Assert.Equal(file2.Id, (await db.CoupleMembers.SingleAsync(m => m.Id == memberB.Id)).HeroBackgroundFileId);

        // 4. User A clears own hero back to default -> only User A becomes null; User B keeps file2
        var clearRes = await service.ClearHeroBackgroundAsync(userA.Id, CancellationToken.None);
        Assert.True(clearRes.IsSuccess);
        Assert.Null(clearRes.Value!.HeroBackgroundUrl);
        Assert.Null((await db.CoupleMembers.SingleAsync(m => m.Id == memberA.Id)).HeroBackgroundFileId);
        Assert.Equal(file2.Id, (await db.CoupleMembers.SingleAsync(m => m.Id == memberB.Id)).HeroBackgroundFileId);
    }

    [Fact]
    public async Task RealtimeNotifier_CoupleInvitationAccept_DispatchesCoupleAndInvitationEventsToBothUsers()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var realtime = new FakeRealtimeCoupleNotifier();
        var service = new CoupleInvitationService(db, fakeClock, notiWriter, auditWriter, realtime);

        var now = fakeClock.GetUtcNow().UtcDateTime;
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        db.AppSettings.Add(AppSetting.Create("Invitation.ExpiryDays", "7"));
        db.UserProfiles.AddRange(
            UserProfile.Create(userA, "User A", "AURA-RTA", now),
            UserProfile.Create(userB, "User B", "AURA-RTB", now));

        var inv = CoupleInvitation.Create(userA, userB, "AURA-RTB", now.AddDays(7), now);
        db.CoupleInvitations.Add(inv);
        await db.SaveChangesAsync();

        var acceptRes = await service.AcceptAsync(userB, inv.Id, new AcceptCoupleInvitationRequest(null), CancellationToken.None);
        Assert.True(acceptRes.IsSuccess);

        Assert.Contains(realtime.SentEvents, e =>
            e.EventType == RealtimeCoupleEvents.CoupleStateChanged
            && e.UserIds.Contains(userA)
            && e.UserIds.Contains(userB));
        Assert.Contains(realtime.SentEvents, e =>
            e.EventType == RealtimeCoupleEvents.InvitationChanged
            && e.UserIds.Contains(userA)
            && e.UserIds.Contains(userB));
    }

    [Fact]
    public async Task HeroBackground_PartnerDecline_PreservesExistingCustomBackdrop_AndDisconnectSupersedesPendingSync()
    {
        await using var db = CreateInMemoryDbContext();
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 14, 0, 0, TimeSpan.Zero));
        var discOptions = Options.Create(new CoupleDisconnectionOptions { MinReasonLength = 10, MaxReasonLength = 1000, PartnerResponseHours = 72 });
        var notiWriter = new FakeNotificationWriter();
        var auditWriter = new FakeAuditWriter();
        var lockHelper = new FakeTransactionLockHelper(db);
        var realtime = new FakeRealtimeCoupleNotifier();
        var fileStorage = new FakeHeroFileStorageService(db);
        var service = new CoupleService(db, discOptions, fakeClock, notiWriter, auditWriter, lockHelper, realtime, fileStorage);

        var now = fakeClock.GetUtcNow().UtcDateTime;
        var userA = User.Create("pa@example.com", "PA@EXAMPLE.COM", "p_a", "P_A", "hash", now);
        var userB = User.Create("pb@example.com", "PB@EXAMPLE.COM", "p_b", "P_B", "hash", now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(
            UserProfile.Create(userA.Id, "Lan", "AURA-PA1", now),
            UserProfile.Create(userB.Id, "Huy", "AURA-PB2", now));

        var couple = Couple.Create(new DateOnly(2026, 2, 14), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));

        var file1 = UploadedFile.Create(Guid.NewGuid(), userA.Id, "h1.png", "h1.png", "image/png", 120,
            FileStorageProviders.Local, "couple-hero-backgrounds/2026/11/p1.png", (byte)FilePurpose.CoupleHeroBackground, "p1", couple.Id, now);
        var file2 = UploadedFile.Create(Guid.NewGuid(), userA.Id, "h2.png", "h2.png", "image/png", 120,
            FileStorageProviders.Local, "couple-hero-backgrounds/2026/11/p2.png", (byte)FilePurpose.CoupleHeroBackground, "p2", couple.Id, now);
        var file3 = UploadedFile.Create(Guid.NewGuid(), userA.Id, "h3.png", "h3.png", "image/png", 120,
            FileStorageProviders.Local, "couple-hero-backgrounds/2026/11/p3.png", (byte)FilePurpose.CoupleHeroBackground, "p3", couple.Id, now);
        db.Files.AddRange(file1, file2, file3);
        await db.SaveChangesAsync();

        // 1. User A sets file1 and User B accepts -> both have file1
        var s1 = await service.SetHeroBackgroundAsync(userA.Id, new SetCoupleHeroBackgroundRequest(file1.Id), CancellationToken.None);
        Assert.True(s1.IsSuccess);
        var a1 = await service.RespondToHeroBackgroundSyncAsync(userB.Id, s1.Value!.PendingHeroSync!.Id, new RespondCoupleHeroBackgroundSyncRequest(true), CancellationToken.None);
        Assert.True(a1.IsSuccess);
        Assert.Equal($"/api/files/{file1.Id}/content", a1.Value!.HeroBackgroundUrl);

        // 2. User A changes to file2 -> User B declines -> User B MUST preserve file1 (not wiped to null!)
        realtime.SentEvents.Clear();
        var s2 = await service.SetHeroBackgroundAsync(userA.Id, new SetCoupleHeroBackgroundRequest(file2.Id), CancellationToken.None);
        Assert.True(s2.IsSuccess);
        var declineB = await service.RespondToHeroBackgroundSyncAsync(userB.Id, s2.Value!.PendingHeroSync!.Id, new RespondCoupleHeroBackgroundSyncRequest(false), CancellationToken.None);
        Assert.True(declineB.IsSuccess);
        Assert.Equal($"/api/files/{file1.Id}/content", declineB.Value!.HeroBackgroundUrl);
        Assert.Null(declineB.Value.PendingHeroSync);

        var memberB = await db.CoupleMembers.SingleAsync(m => m.CoupleId == couple.Id && m.UserId == userB.Id);
        Assert.Equal(file1.Id, memberB.HeroBackgroundFileId);
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.HeroBackgroundChanged && e.UserIds.Contains(userB.Id));
        Assert.Contains(realtime.SentEvents, e => e.EventType == RealtimeCoupleEvents.HeroBackgroundChanged && e.UserIds.Contains(userA.Id));

        // 3. User A opens another pending sync (file3), then couple disconnects -> pending sync is Superseded
        var s3 = await service.SetHeroBackgroundAsync(userA.Id, new SetCoupleHeroBackgroundRequest(file3.Id), CancellationToken.None);
        Assert.True(s3.IsSuccess);
        var req3Id = s3.Value!.PendingHeroSync!.Id;

        var discCreate = await service.CreateDisconnectionRequestAsync(userA.Id, new CreateCoupleDisconnectionRequest("Ly do chia tay hop le tren 10 ky tu."), CancellationToken.None);
        Assert.True(discCreate.IsSuccess);
        var discApprove = await service.RespondToDisconnectionRequestAsync(userB.Id, discCreate.Value!.Id, new RespondToCoupleDisconnectionRequest(true, "Dong y ly do chia tay."), CancellationToken.None);
        Assert.True(discApprove.IsSuccess);

        var req3 = await db.CoupleHeroSyncRequests.SingleAsync(r => r.Id == req3Id);
        Assert.Equal(CoupleHeroSyncRequestStatus.Superseded, req3.Status);
    }
}
