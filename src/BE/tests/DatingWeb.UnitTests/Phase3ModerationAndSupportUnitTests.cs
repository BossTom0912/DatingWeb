using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Manager;
using DatingWeb.Contracts.Reports;
using DatingWeb.Contracts.SupportTickets;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Admin;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Manager;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Reports;
using DatingWeb.Infrastructure.SupportTickets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class Phase3ModerationAndSupportUnitTests
{
    private sealed class StubSessionValidator : IUserSessionSecurityValidator
    {
        public List<Guid> InvalidatedUsers { get; } = [];

        public Task<bool> IsSessionValidAsync(Guid userId, string? securityStamp, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public void InvalidateUser(Guid userId) => InvalidatedUsers.Add(userId);
    }

    private sealed class StubAuraGenerator : IAuraIdGenerator
    {
        public Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken)
            => Task.FromResult<string?>("AURA-NEW999");
    }

    private sealed class StubFileStorageService : IFileStorageService
    {
        public Task<UploadedFileDto> UploadAsync(Stream contentStream, string originalFileName, string contentType, FilePurpose purpose, Guid ownerUserId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<FileDownloadResult?> GetContentAsync(Guid fileId, Guid currentUserId, CancellationToken cancellationToken = default)
            => Task.FromResult<FileDownloadResult?>(null);

        public Task ValidateFileOwnershipAndPurposeAsync(Guid fileId, FilePurpose expectedPurpose, Guid expectedOwnerUserId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class ConditionalThrowOnSaveInterceptor(Func<Exception?> exceptionFactory) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var ex = exceptionFactory();
            if (ex is not null)
            {
                throw ex;
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class ConflictDbExceptionMapper : IDbExceptionMapper
    {
        public ApplicationError Map(Exception exception) => new(ErrorCodes.CommonConflict, "Conflict");
        public ApplicationError Map(Exception exception, string? concurrencyErrorCode) => new(ErrorCodes.CommonConflict, "Conflict");
        public ApplicationResultStatus GetStatusCode(Exception exception) => ApplicationResultStatus.Conflict;
    }

    private static DatingWebDbContext CreateDb(string name)
    {
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"{name}_{Guid.NewGuid():N}")
            .Options;
        return new DatingWebDbContext(opts);
    }

    [Fact]
    public async Task Report_Create_PartnerPrivateMemory_Returns404Bola()
    {
        await using var db = CreateDb(nameof(Report_Create_PartnerPrivateMemory_Returns404Bola));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var u1 = User.Create("u1@test.com", "U1@TEST.COM", "u1", "U1", "hash", now);
        var u2 = User.Create("u2@test.com", "U2@TEST.COM", "u2", "U2", "hash", now);
        var couple = Couple.Create(new DateOnly(2025, 1, 1), now);
        db.Users.AddRange(u1, u2);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, u1.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, u2.Id, CoupleMemberRole.Partner, now));

        var privateMemory = Memory.Create(
            couple.Id,
            "Secret",
            null,
            null,
            null,
            new DateOnly(2026, 1, 1),
            MemoryType.Visited,
            "Private diary",
            MemoryVisibility.Private,
            u1.Id,
            now);
        db.Memories.Add(privateMemory);
        await db.SaveChangesAsync();

        var service = new ReportService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new DbExceptionMapper());

        var result = await service.CreateAsync(
            u2.Id,
            new CreateReportRequest("Memory", privateMemory.Id, "INAPPROPRIATE", "Should not see"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, result.Status);
        Assert.Equal(ErrorCodes.ReportTargetNotFound, result.Error?.Code);
    }

    [Fact]
    public async Task SupportTicket_Closed_BlocksUserAndManagerReplyWith409()
    {
        await using var db = CreateDb(nameof(SupportTicket_Closed_BlocksUserAndManagerReplyWith409));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var user = User.Create("user@test.com", "USER@TEST.COM", "user", "USER", "hash", now);
        var mgr = User.Create("mgr@test.com", "MGR@TEST.COM", "mgr", "MGR", "hash", now);
        db.Users.AddRange(user, mgr);
        await db.SaveChangesAsync();

        var service = new SupportTicketService(
            db,
            new StubFileStorageService(),
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock));

        var created = await service.CreateAsync(
            user.Id,
            new CreateSupportTicketRequest("Need help", "First message", "High"),
            CancellationToken.None);
        Assert.True(created.IsSuccess);

        var closed = await service.CloseByUserAsync(user.Id, created.Value!.Id, CancellationToken.None);
        Assert.True(closed.IsSuccess);
        Assert.Equal("Closed", closed.Value!.Status);

        var userReply = await service.ReplyByUserAsync(user.Id, created.Value.Id, new ReplySupportTicketRequest("More"), CancellationToken.None);
        Assert.False(userReply.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, userReply.Status);
        Assert.Equal(ErrorCodes.SupportTicketClosed, userReply.Error?.Code);

        var mgrReply = await service.ReplyByManagerAsync(mgr.Id, created.Value.Id, new ReplySupportTicketRequest("Staff reply"), CancellationToken.None);
        Assert.False(mgrReply.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, mgrReply.Status);
        Assert.Equal(ErrorCodes.SupportTicketClosed, mgrReply.Error?.Code);
    }

    [Fact]
    public async Task Admin_SelfLock_And_LastAdminProtection_Enforced()
    {
        await using var db = CreateDb(nameof(Admin_SelfLock_And_LastAdminProtection_Enforced));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin1 = User.Create("admin1@test.com", "ADMIN1@TEST.COM", "admin1", "ADMIN1", "hash", now);
        var otherActor = User.Create("admin2@test.com", "ADMIN2@TEST.COM", "admin2", "ADMIN2", "hash", now);
        var adminRole = Role.CreateCustom("ADMIN", "Administrator", null, now);
        db.Users.AddRange(admin1, otherActor);
        db.Roles.Add(adminRole);
        db.UserRoles.Add(UserRole.Create(admin1.Id, adminRole.Id, null, now));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new StubSessionValidator(),
            new StubAuraGenerator(),
            new AppSettingReader(db, cache));

        var selfLock = await service.LockUserAsync(admin1.Id, admin1.Id, new AdminUserReasonRequest("Self lock attempt"), CancellationToken.None);
        Assert.False(selfLock.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, selfLock.Status);
        Assert.Equal(ErrorCodes.AdminSelfActionBlocked, selfLock.Error?.Code);

        var lastAdminLock = await service.LockUserAsync(otherActor.Id, admin1.Id, new AdminUserReasonRequest("Locking only admin"), CancellationToken.None);
        Assert.False(lastAdminLock.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, lastAdminLock.Status);
        Assert.Equal(ErrorCodes.AdminLastAdminProtected, lastAdminLock.Error?.Code);
    }

    [Fact]
    public async Task Admin_SensitiveSetting_MaskedInResponseAndAuditLog()
    {
        await using var db = CreateDb(nameof(Admin_SensitiveSetting_MaskedInResponseAndAuditLog));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var secretSetting = AppSetting.Create("External.WebhookKey", "SUPER-SECRET-OLD", "string", "Security", "Webhook key", isSensitive: true);
        db.Users.Add(admin);
        db.AppSettings.Add(secretSetting);
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new StubSessionValidator(),
            new StubAuraGenerator(),
            new AppSettingReader(db, cache));

        var listed = await service.ListSettingsAsync(CancellationToken.None);
        Assert.True(listed.IsSuccess);
        Assert.Equal("********", listed.Value!.Single().Value);

        var updated = await service.UpdateSettingAsync(admin.Id, "External.WebhookKey", new UpdateAppSettingRequest("SUPER-SECRET-NEW"), CancellationToken.None);
        Assert.True(updated.IsSuccess);
        Assert.Equal("********", updated.Value!.Value);

        var audit = await db.AuditLogs.SingleAsync(a => a.Action == "Admin.AppSetting.Updated");
        Assert.DoesNotContain("SUPER-SECRET-OLD", audit.OldValueJson ?? string.Empty);
        Assert.DoesNotContain("SUPER-SECRET-NEW", audit.NewValueJson ?? string.Empty);
        Assert.Contains("********", audit.NewValueJson ?? string.Empty);
    }

    [Fact]
    public async Task SupportTicket_CloseByUserAndAddMessage_ConcurrencyConflict_Returns409()
    {
        var shouldThrowConcurrency = false;
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"{nameof(SupportTicket_CloseByUserAndAddMessage_ConcurrencyConflict_Returns409)}_{Guid.NewGuid():N}")
            .AddInterceptors(new ConditionalThrowOnSaveInterceptor(() =>
                shouldThrowConcurrency ? new DbUpdateConcurrencyException("Concurrent modification") : null))
            .Options;
        await using var db = new DatingWebDbContext(opts);
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var user = User.Create("user@test.com", "USER@TEST.COM", "user", "USER", "hash", now);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var service = new SupportTicketService(
            db,
            new StubFileStorageService(),
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock));

        var created = await service.CreateAsync(
            user.Id,
            new CreateSupportTicketRequest("Need help", "Initial message", "Normal"),
            CancellationToken.None);
        Assert.True(created.IsSuccess);

        shouldThrowConcurrency = true;

        var replyResult = await service.ReplyByUserAsync(
            user.Id,
            created.Value!.Id,
            new ReplySupportTicketRequest("Concurrent reply"),
            CancellationToken.None);
        Assert.False(replyResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, replyResult.Status);
        Assert.Equal(ErrorCodes.SupportTicketConcurrencyConflict, replyResult.Error?.Code);

        var closeResult = await service.CloseByUserAsync(user.Id, created.Value.Id, CancellationToken.None);
        Assert.False(closeResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, closeResult.Status);
        Assert.Equal(ErrorCodes.SupportTicketConcurrencyConflict, closeResult.Error?.Code);
    }

    [Fact]
    public async Task ManagerContent_CreateAndUpdateDuplicateDbException_Returns409()
    {
        var shouldThrowDuplicate = false;
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"{nameof(ManagerContent_CreateAndUpdateDuplicateDbException_Returns409)}_{Guid.NewGuid():N}")
            .AddInterceptors(new ConditionalThrowOnSaveInterceptor(() =>
                shouldThrowDuplicate ? new DbUpdateException("Unique constraint violation") : null))
            .Options;
        await using var db = new DatingWebDbContext(opts);
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var mgr = User.Create("mgr@test.com", "MGR@TEST.COM", "mgr", "MGR", "hash", now);
        db.Users.Add(mgr);
        await db.SaveChangesAsync();

        var mapper = new ConflictDbExceptionMapper();
        var reportService = new ReportService(db, new PagingOptions(), clock, new AuditWriter(db, clock), new NotificationWriter(db, clock), mapper);
        var ticketService = new SupportTicketService(db, new StubFileStorageService(), new PagingOptions(), clock, new AuditWriter(db, clock), new NotificationWriter(db, clock));
        var service = new ManagerContentService(db, clock, new AuditWriter(db, clock), reportService, ticketService, mapper);

        var cat = await service.CreateFoodCategoryAsync(mgr.Id, new CreateFoodCategoryRequest("CAT_ONE", "Category 1", 1, true), CancellationToken.None);
        Assert.True(cat.IsSuccess);

        var ms = await service.CreateMilestoneTemplateAsync(mgr.Id, new CreateMilestoneTemplateRequest("MS_100", "100 Days", 100, null, true), CancellationToken.None);
        Assert.True(ms.IsSuccess);

        shouldThrowDuplicate = true;

        var createCatDup = await service.CreateFoodCategoryAsync(mgr.Id, new CreateFoodCategoryRequest("CAT_TWO", "Category 2", 2, true), CancellationToken.None);
        Assert.False(createCatDup.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, createCatDup.Status);
        Assert.Equal(ErrorCodes.TemplateCodeDuplicate, createCatDup.Error?.Code);

        var updateCatDup = await service.UpdateFoodCategoryAsync(mgr.Id, cat.Value!.Id, new UpdateFoodCategoryRequest("CAT_TWO", "Category 1", 1, true), CancellationToken.None);
        Assert.False(updateCatDup.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, updateCatDup.Status);
        Assert.Equal(ErrorCodes.TemplateCodeDuplicate, updateCatDup.Error?.Code);

        var createMsDup = await service.CreateMilestoneTemplateAsync(mgr.Id, new CreateMilestoneTemplateRequest("MS_200", "200 Days", 200, null, true), CancellationToken.None);
        Assert.False(createMsDup.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, createMsDup.Status);
        Assert.Equal(ErrorCodes.TemplateCodeDuplicate, createMsDup.Error?.Code);

        var updateMsDup = await service.UpdateMilestoneTemplateAsync(mgr.Id, ms.Value!.Id, new UpdateMilestoneTemplateRequest("MS_200", "200 Days", 200, null, true), CancellationToken.None);
        Assert.False(updateMsDup.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, updateMsDup.Status);
        Assert.Equal(ErrorCodes.TemplateCodeDuplicate, updateMsDup.Error?.Code);
    }

    [Fact]
    public async Task Report_Create_DbUniqueConstraintConflict_Returns409()
    {
        var shouldThrowDuplicate = false;
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"{nameof(Report_Create_DbUniqueConstraintConflict_Returns409)}_{Guid.NewGuid():N}")
            .AddInterceptors(new ConditionalThrowOnSaveInterceptor(() =>
                shouldThrowDuplicate ? new DbUpdateException("UX_Reports_OpenTargetPerReporter") : null))
            .Options;
        await using var db = new DatingWebDbContext(opts);
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var u1 = User.Create("u1@test.com", "U1@TEST.COM", "u1", "U1", "hash", now);
        var u2 = User.Create("u2@test.com", "U2@TEST.COM", "u2", "U2", "hash", now);
        var couple = Couple.Create(new DateOnly(2025, 1, 1), now);
        db.Users.AddRange(u1, u2);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, u1.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, u2.Id, CoupleMemberRole.Partner, now));
        await db.SaveChangesAsync();

        var service = new ReportService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new ConflictDbExceptionMapper());

        shouldThrowDuplicate = true;
        var result = await service.CreateAsync(
            u1.Id,
            new CreateReportRequest("User", u2.Id, "HARASSMENT", "Concurrent open report"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, result.Status);
        Assert.Equal(ErrorCodes.ReportDuplicateOpen, result.Error?.Code);
    }

    [Fact]
    public async Task Report_Create_UserTarget_BolaRestrictsToPartnersAndInvitationHistory()
    {
        await using var db = CreateDb(nameof(Report_Create_UserTarget_BolaRestrictsToPartnersAndInvitationHistory));
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var reporter = User.Create("rep@test.com", "REP@TEST.COM", "rep", "REP", "hash", now);
        var currentPartner = User.Create("cur@test.com", "CUR@TEST.COM", "cur", "CUR", "hash", now);
        var formerPartner = User.Create("old@test.com", "OLD@TEST.COM", "old", "OLD", "hash", now);
        var inviter = User.Create("inv@test.com", "INV@TEST.COM", "inv", "INV", "hash", now);
        var outsider = User.Create("out@test.com", "OUT@TEST.COM", "out", "OUT", "hash", now);

        var currentCouple = Couple.Create(new DateOnly(2026, 1, 1), now);
        var formerCouple = Couple.Create(new DateOnly(2024, 1, 1), now);
        formerCouple.Disconnect(now.AddMonths(-2));

        var leftReporter = CoupleMember.Create(formerCouple.Id, reporter.Id, CoupleMemberRole.Owner, now.AddYears(-1));
        leftReporter.Leave(now.AddMonths(-2));
        var leftFormer = CoupleMember.Create(formerCouple.Id, formerPartner.Id, CoupleMemberRole.Partner, now.AddYears(-1));
        leftFormer.Leave(now.AddMonths(-2));

        var invitation = CoupleInvitation.Create(inviter.Id, reporter.Id, "AURA-REP", now.AddDays(7), now.AddDays(-1), "Hello");
        invitation.Reject(now);

        db.Users.AddRange(reporter, currentPartner, formerPartner, inviter, outsider);
        db.Couples.AddRange(currentCouple, formerCouple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(currentCouple.Id, reporter.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(currentCouple.Id, currentPartner.Id, CoupleMemberRole.Partner, now),
            leftReporter,
            leftFormer);
        db.CoupleInvitations.Add(invitation);
        await db.SaveChangesAsync();

        var service = new ReportService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new DbExceptionMapper());

        // Outsider with no couple or invitation relationship must be rejected with 404 (no GUID enumeration)
        var outsiderResult = await service.CreateAsync(
            reporter.Id,
            new CreateReportRequest("User", outsider.Id, "HARASSMENT", "No relationship"),
            CancellationToken.None);
        Assert.False(outsiderResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, outsiderResult.Status);
        Assert.Equal(ErrorCodes.ReportTargetNotFound, outsiderResult.Error?.Code);

        // Current partner, former partner, and invitation counterparty are allowed
        var curResult = await service.CreateAsync(
            reporter.Id,
            new CreateReportRequest("User", currentPartner.Id, "HARASSMENT", "Current partner"),
            CancellationToken.None);
        Assert.True(curResult.IsSuccess);

        var formerResult = await service.CreateAsync(
            reporter.Id,
            new CreateReportRequest("User", formerPartner.Id, "HARASSMENT", "Former partner"),
            CancellationToken.None);
        Assert.True(formerResult.IsSuccess);

        var invResult = await service.CreateAsync(
            reporter.Id,
            new CreateReportRequest("User", inviter.Id, "SPAM", "Unwanted invite"),
            CancellationToken.None);
        Assert.True(invResult.IsSuccess);
    }
}
