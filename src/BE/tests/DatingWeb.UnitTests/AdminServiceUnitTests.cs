using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Admin;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Admin;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public sealed class AdminServiceUnitTests
{
    private sealed class StubSessionValidator : IUserSessionSecurityValidator
    {
        public List<Guid> InvalidatedUsers { get; } = [];

        public Task<bool> IsSessionValidAsync(Guid userId, string? securityStamp, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public void InvalidateUser(Guid userId) => InvalidatedUsers.Add(userId);
    }

    private sealed class SpyTransactionLockHelper : ITransactionLockHelper
    {
        public List<Guid> AcquiredCoupleLocks { get; } = [];

        public Task AcquireCoupleLockAsync(Guid coupleId, CancellationToken cancellationToken = default)
        {
            AcquiredCoupleLocks.Add(coupleId);
            return Task.CompletedTask;
        }

        public Task<ApplicationResult<TResult>> ExecuteWithCoupleLockAsync<TResult>(
            Guid coupleId,
            Func<CancellationToken, Task<ApplicationResult<TResult>>> action,
            CancellationToken cancellationToken = default)
            => action(cancellationToken);
    }

    private sealed class ThrowOnSaveInterceptor(Func<Exception> exceptionFactory) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
            => throw exceptionFactory();
    }

    private sealed class ConflictDbExceptionMapper : IDbExceptionMapper
    {
        public ApplicationError Map(Exception exception) => new(ErrorCodes.CommonConflict, "Conflict");
        public ApplicationError Map(Exception exception, string? concurrencyErrorCode) => new(ErrorCodes.CommonConflict, "Conflict");
        public ApplicationResultStatus GetStatusCode(Exception exception) => ApplicationResultStatus.Conflict;
    }

    private sealed class StubAuraGenerator : IAuraIdGenerator
    {
        public Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken)
            => Task.FromResult<string?>("AURA-ADMIN01");
    }

    private static DatingWebDbContext CreateDb(string name)
        => TestDbContextFactory.Create($"{name}_{Guid.NewGuid():N}");

    private static AdminService CreateAdminService(DatingWebDbContext db, FakeTimeProvider clock, IMemoryCache cache)
        => new(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new StubSessionValidator(),
            new StubAuraGenerator(),
            new AppSettingReader(db, cache));

    private static Permission CreatePermission(string code, string name, string groupName, DateTime createdAtUtc)
    {
        var permission = new Permission();
        typeof(Permission).GetProperty(nameof(Permission.Id))!.SetValue(permission, Guid.NewGuid());
        typeof(Permission).GetProperty(nameof(Permission.Code))!.SetValue(permission, code);
        typeof(Permission).GetProperty(nameof(Permission.Name))!.SetValue(permission, name);
        typeof(Permission).GetProperty(nameof(Permission.GroupName))!.SetValue(permission, groupName);
        typeof(Permission).GetProperty(nameof(Permission.CreatedAt))!.SetValue(permission, createdAtUtc);
        return permission;
    }

    [Fact]
    public async Task UpdateUserRolesAsync_WithOverlappingRoles_UsesSetDiffWithoutKeyCollision()
    {
        await using var db = CreateDb(nameof(UpdateUserRolesAsync_WithOverlappingRoles_UsesSetDiffWithoutKeyCollision));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var target = User.Create("target@test.com", "TARGET@TEST.COM", "target", "TARGET", "hash", now);
        var userRole = Role.CreateCustom(AuthRoles.User, "User", null, now);
        var managerRole = Role.CreateCustom(AuthRoles.Manager, "Manager", null, now);

        db.Users.AddRange(admin, target);
        db.Roles.AddRange(userRole, managerRole);
        db.UserRoles.Add(UserRole.Create(target.Id, userRole.Id, null, now.AddDays(-1)));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateAdminService(db, clock, cache);

        // ["USER"] -> ["USER", "MANAGER"] (overlapping USER)
        var expandResult = await service.UpdateUserRolesAsync(
            admin.Id,
            target.Id,
            new AdminUpdateUserRolesRequest([AuthRoles.User, AuthRoles.Manager]),
            CancellationToken.None);

        Assert.True(expandResult.IsSuccess);
        Assert.Equal([AuthRoles.Manager, AuthRoles.User], expandResult.Value!.Roles.OrderBy(r => r).ToArray());

        // Preserved USER UserRole keeps original AssignedByUserId (null)
        var persistedUserRole = await db.UserRoles.SingleAsync(ur => ur.UserId == target.Id && ur.RoleId == userRole.Id);
        Assert.Null(persistedUserRole.AssignedByUserId);

        // ["USER", "MANAGER"] -> ["USER"] (overlapping USER, removing MANAGER)
        var shrinkResult = await service.UpdateUserRolesAsync(
            admin.Id,
            target.Id,
            new AdminUpdateUserRolesRequest([AuthRoles.User]),
            CancellationToken.None);

        Assert.True(shrinkResult.IsSuccess);
        Assert.Equal([AuthRoles.User], shrinkResult.Value!.Roles);
        Assert.Single(await db.UserRoles.Where(ur => ur.UserId == target.Id).ToListAsync());
    }

    [Fact]
    public async Task UpdateRolePermissionsAsync_WithOverlappingPermissions_UsesSetDiffWithoutKeyCollision()
    {
        await using var db = CreateDb(nameof(UpdateRolePermissionsAsync_WithOverlappingPermissions_UsesSetDiffWithoutKeyCollision));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var role = Role.CreateCustom(AuthRoles.Manager, "Manager", "Moderation role", now);
        var p1 = CreatePermission(AuthPolicies.CanManageSupportTickets, "Support", "Manager", now);
        var p2 = CreatePermission(AuthPolicies.CanModerateUserContent, "Moderation", "Manager", now);
        var p3 = CreatePermission(AuthPolicies.CanViewAuditLogs, "Audit Logs", "Admin", now);

        db.Users.Add(admin);
        db.Roles.Add(role);
        db.Permissions.AddRange(p1, p2, p3);
        db.RolePermissions.AddRange(
            RolePermission.Create(role.Id, p1.Id),
            RolePermission.Create(role.Id, p2.Id));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateAdminService(db, clock, cache);

        // Keep p1, remove p2, add p3
        var updated = await service.UpdateRolePermissionsAsync(
            admin.Id,
            role.Id,
            new UpdateRolePermissionsRequest([AuthPolicies.CanManageSupportTickets, AuthPolicies.CanViewAuditLogs]),
            CancellationToken.None);

        Assert.True(updated.IsSuccess);
        Assert.Equal(
            [AuthPolicies.CanManageSupportTickets, AuthPolicies.CanViewAuditLogs],
            updated.Value!.PermissionCodes.OrderBy(c => c).ToArray());

        var storedIds = await db.RolePermissions
            .Where(rp => rp.RoleId == role.Id)
            .Select(rp => rp.PermissionId)
            .ToListAsync();
        Assert.Equal(2, storedIds.Count);
        Assert.Contains(p1.Id, storedIds);
        Assert.Contains(p3.Id, storedIds);
        Assert.DoesNotContain(p2.Id, storedIds);
    }

    [Theory]
    [InlineData(AppSettingKeys.InvitationExpiryDays, "Int32", "abc")]
    [InlineData(AppSettingKeys.InvitationExpiryDays, "Int32", "-5")]
    [InlineData(AppSettingKeys.InvitationExpiryDays, "Int32", "0")]
    [InlineData(AppSettingKeys.InvitationExpiryDays, "Int32", "999999")]
    [InlineData(AppSettingKeys.FileMaxUploadSizeMb, "Int32", "abc")]
    [InlineData(AppSettingKeys.FileMaxUploadSizeMb, "Int32", "-5")]
    [InlineData(AppSettingKeys.FileMaxUploadSizeMb, "Int32", "0")]
    [InlineData(AppSettingKeys.FileMaxUploadSizeMb, "Int32", "999999")]
    [InlineData("Custom.IntCount", "int", "-1")]
    [InlineData("Custom.IntegerCount", "integer", "0")]
    public async Task UpdateSettingAsync_InvalidIntOrInt32Values_ReturnsValidationError(
        string key,
        string valueType,
        string invalidValue)
    {
        await using var db = CreateDb(nameof(UpdateSettingAsync_InvalidIntOrInt32Values_ReturnsValidationError));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        db.Users.Add(admin);
        db.AppSettings.Add(AppSetting.Create(key, "7", valueType, "Test", "Test setting"));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateAdminService(db, clock, cache);

        var result = await service.UpdateSettingAsync(
            admin.Id,
            key,
            new UpdateAppSettingRequest(invalidValue),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, result.Status);
        Assert.Equal(ErrorCodes.AdminSettingInvalidValue, result.Error?.Code);
    }

    [Theory]
    [InlineData(AppSettingKeys.InvitationExpiryDays, "Int32", "14", "14")]
    [InlineData(AppSettingKeys.FileMaxUploadSizeMb, "Int32", "25", "25")]
    [InlineData("Feature.Flag", "Boolean", "TRUE", "true")]
    [InlineData("Feature.Ratio", "decimal", "12.5", "12.5")]
    [InlineData("Feature.Threshold", "double", "-3.25", "-3.25")]
    [InlineData("Feature.Factor", "number", "42", "42")]
    [InlineData("Feature.Label", "string", "  hello  ", "hello")]
    [InlineData("Feature.Payload", "json", "{\"enabled\":true}", "{\"enabled\":true}")]
    public async Task UpdateSettingAsync_SupportedValueTypes_ValidValuesSucceed(
        string key,
        string valueType,
        string rawValue,
        string expectedNormalized)
    {
        await using var db = CreateDb(nameof(UpdateSettingAsync_SupportedValueTypes_ValidValuesSucceed));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        db.Users.Add(admin);
        db.AppSettings.Add(AppSetting.Create(key, "initial", valueType, "Test", "Test setting"));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateAdminService(db, clock, cache);

        var result = await service.UpdateSettingAsync(
            admin.Id,
            key,
            new UpdateAppSettingRequest(rawValue),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedNormalized, result.Value!.Value);
    }

    [Theory]
    [InlineData("Boolean", "not-a-bool")]
    [InlineData("decimal", "abc")]
    [InlineData("double", "1,2,3")]
    [InlineData("number", "NaN")]
    [InlineData("json", "{not-json")]
    [InlineData("xml", "<xml/>")]
    [InlineData("UnknownType", "anything")]
    [InlineData("", "anything")]
    public async Task UpdateSettingAsync_UnsupportedOrMalformedValueTypes_ReturnsValidationError(
        string valueType,
        string rawValue)
    {
        await using var db = CreateDb(nameof(UpdateSettingAsync_UnsupportedOrMalformedValueTypes_ReturnsValidationError));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        db.Users.Add(admin);
        db.AppSettings.Add(AppSetting.Create("Custom.Setting", "old", valueType, "Test", "Test setting"));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateAdminService(db, clock, cache);

        var result = await service.UpdateSettingAsync(
            admin.Id,
            "Custom.Setting",
            new UpdateAppSettingRequest(rawValue),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, result.Status);
        Assert.Equal(ErrorCodes.AdminSettingInvalidValue, result.Error?.Code);
    }

    [Fact]
    public async Task SoftDeleteUserAsync_WithActiveCouple_AcquiresCoupleLockAndDisconnectsCouple()
    {
        await using var db = CreateDb(nameof(SoftDeleteUserAsync_WithActiveCouple_AcquiresCoupleLockAndDisconnectsCouple));
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var target = User.Create("target@test.com", "TARGET@TEST.COM", "target", "TARGET", "hash", now);
        var partner = User.Create("partner@test.com", "PARTNER@TEST.COM", "partner", "PARTNER", "hash", now);
        var couple = Couple.Create(new DateOnly(2025, 1, 1), now);
        db.Users.AddRange(admin, target, partner);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, target.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, now));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessionValidator = new StubSessionValidator();
        var lockHelper = new SpyTransactionLockHelper();
        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            sessionValidator,
            new StubAuraGenerator(),
            new AppSettingReader(db, cache),
            transactionLockHelper: lockHelper);

        var result = await service.SoftDeleteUserAsync(
            admin.Id,
            target.Id,
            new AdminUserReasonRequest("Policy violation confirmed"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([couple.Id], lockHelper.AcquiredCoupleLocks);
        Assert.Contains(target.Id, sessionValidator.InvalidatedUsers);

        var updatedCouple = await db.Couples.SingleAsync(c => c.Id == couple.Id);
        Assert.Equal(CoupleStatus.Disconnected, updatedCouple.Status);
        var members = await db.CoupleMembers.Where(m => m.CoupleId == couple.Id).ToListAsync();
        Assert.All(members, m => Assert.Equal(CoupleMemberStatus.Left, m.Status));
        Assert.True(await db.Notifications.AnyAsync(n => n.UserId == partner.Id));
    }

    [Fact]
    public async Task UpdateRolePermissionsAsync_WhenActorPermissionsReduced_RotatesActorSecurityStamp()
    {
        await using var db = CreateDb(nameof(UpdateRolePermissionsAsync_WhenActorPermissionsReduced_RotatesActorSecurityStamp));
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var initialStamp = admin.SecurityStamp;
        var adminRole = Role.CreateCustom(AuthRoles.Admin, "Administrator", null, now);
        var pUsers = CreatePermission(AuthPolicies.CanManageUsers, "Users", "Admin", now);
        var pRoles = CreatePermission(AuthPolicies.CanManageRoles, "Roles", "Admin", now);
        var pAudit = CreatePermission(AuthPolicies.CanViewAuditLogs, "Audit", "Admin", now);

        db.Users.Add(admin);
        db.Roles.Add(adminRole);
        db.Permissions.AddRange(pUsers, pRoles, pAudit);
        db.UserRoles.Add(UserRole.Create(admin.Id, adminRole.Id, null, now));
        db.RolePermissions.AddRange(
            RolePermission.Create(adminRole.Id, pUsers.Id),
            RolePermission.Create(adminRole.Id, pRoles.Id),
            RolePermission.Create(adminRole.Id, pAudit.Id));
        await db.SaveChangesAsync();

        clock.Advance(TimeSpan.FromMinutes(1));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessionValidator = new StubSessionValidator();
        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            sessionValidator,
            new StubAuraGenerator(),
            new AppSettingReader(db, cache));

        var result = await service.UpdateRolePermissionsAsync(
            admin.Id,
            adminRole.Id,
            new UpdateRolePermissionsRequest([AuthPolicies.CanManageUsers, AuthPolicies.CanManageRoles]),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var reloadedAdmin = await db.Users.SingleAsync(u => u.Id == admin.Id);
        Assert.NotEqual(initialStamp, reloadedAdmin.SecurityStamp);
        Assert.Contains(admin.Id, sessionValidator.InvalidatedUsers);
    }

    [Fact]
    public async Task UpdateRolePermissionsAsync_WhenActorKeepsPermissionViaAnotherRole_DoesNotRotateActorStamp()
    {
        await using var db = CreateDb(nameof(UpdateRolePermissionsAsync_WhenActorKeepsPermissionViaAnotherRole_DoesNotRotateActorStamp));
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var initialStamp = admin.SecurityStamp;
        var adminRole = Role.CreateCustom(AuthRoles.Admin, "Administrator", null, now);
        var managerRole = Role.CreateCustom(AuthRoles.Manager, "Manager", null, now);
        var pAudit = CreatePermission(AuthPolicies.CanViewAuditLogs, "Audit", "Admin", now);

        db.Users.Add(admin);
        db.Roles.AddRange(adminRole, managerRole);
        db.Permissions.Add(pAudit);
        db.UserRoles.AddRange(
            UserRole.Create(admin.Id, adminRole.Id, null, now),
            UserRole.Create(admin.Id, managerRole.Id, null, now));
        db.RolePermissions.AddRange(
            RolePermission.Create(adminRole.Id, pAudit.Id),
            RolePermission.Create(managerRole.Id, pAudit.Id));
        await db.SaveChangesAsync();

        clock.Advance(TimeSpan.FromMinutes(1));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessionValidator = new StubSessionValidator();
        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            sessionValidator,
            new StubAuraGenerator(),
            new AppSettingReader(db, cache));

        var result = await service.UpdateRolePermissionsAsync(
            admin.Id,
            managerRole.Id,
            new UpdateRolePermissionsRequest([]),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var reloadedAdmin = await db.Users.SingleAsync(u => u.Id == admin.Id);
        Assert.Equal(initialStamp, reloadedAdmin.SecurityStamp);
        Assert.DoesNotContain(admin.Id, sessionValidator.InvalidatedUsers);
    }

    [Fact]
    public async Task CreateCustomRoleAsync_WhenDbThrowsUniqueConstraintConflict_Returns409Conflict()
    {
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"{nameof(CreateCustomRoleAsync_WhenDbThrowsUniqueConstraintConflict_Returns409Conflict)}_{Guid.NewGuid():N}")
            .AddInterceptors(new ThrowOnSaveInterceptor(() => new DbUpdateException("UX_Roles_Code")))
            .Options;
        await using var db = new DatingWebDbContext(opts);
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            new StubSessionValidator(),
            new StubAuraGenerator(),
            new AppSettingReader(db, cache),
            dbExceptionMapper: new ConflictDbExceptionMapper());

        var result = await service.CreateCustomRoleAsync(
            Guid.NewGuid(),
            new CreateCustomRoleRequest("AUDITOR", "Auditor", null, []),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, result.Status);
        Assert.Equal(ErrorCodes.AdminRoleCodeDuplicate, result.Error?.Code);
    }

    [Fact]
    public async Task UpdateRolePermissionsAsync_WhenDbThrowsConflict_Returns409ConflictWithoutInvalidatingSessions()
    {
        var dbName = $"{nameof(UpdateRolePermissionsAsync_WhenDbThrowsConflict_Returns409ConflictWithoutInvalidatingSessions)}_{Guid.NewGuid():N}";
        var seedOpts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var admin = User.Create("admin@test.com", "ADMIN@TEST.COM", "admin", "ADMIN", "hash", now);
        var role = Role.CreateCustom("AUDITOR", "Auditor", null, now);
        var perm = CreatePermission(AuthPolicies.CanViewAuditLogs, "Audit", "Admin", now);

        await using (var setupDb = new DatingWebDbContext(seedOpts))
        {
            setupDb.Users.Add(admin);
            setupDb.Roles.Add(role);
            setupDb.Permissions.Add(perm);
            setupDb.UserRoles.Add(UserRole.Create(admin.Id, role.Id, null, now));
            await setupDb.SaveChangesAsync();
        }

        var conflictOpts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName)
            .AddInterceptors(new ThrowOnSaveInterceptor(() => new DbUpdateException("PK_RolePermissions duplicate")))
            .Options;
        await using var db = new DatingWebDbContext(conflictOpts);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessionValidator = new StubSessionValidator();

        var service = new AdminService(
            db,
            new PagingOptions(),
            clock,
            new AuditWriter(db, clock),
            new NotificationWriter(db, clock),
            sessionValidator,
            new StubAuraGenerator(),
            new AppSettingReader(db, cache),
            dbExceptionMapper: new ConflictDbExceptionMapper());

        var result = await service.UpdateRolePermissionsAsync(
            admin.Id,
            role.Id,
            new UpdateRolePermissionsRequest([AuthPolicies.CanViewAuditLogs]),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, result.Status);
        Assert.Equal(ErrorCodes.CommonConflict, result.Error?.Code);
        Assert.Empty(sessionValidator.InvalidatedUsers);
    }
}
