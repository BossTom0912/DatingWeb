using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Reports;
using DatingWeb.Contracts.SupportTickets;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Admin;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Reports;
using DatingWeb.Infrastructure.SupportTickets;
using Microsoft.EntityFrameworkCore;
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
}
