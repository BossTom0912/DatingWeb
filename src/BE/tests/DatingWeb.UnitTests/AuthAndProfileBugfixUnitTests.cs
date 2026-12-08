using System.IdentityModel.Tokens.Jwt;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Profile;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class AuthAndProfileBugfixUnitTests
{
    private static DatingWebDbContext CreateDb(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private sealed class StubAuraIdGenerator : IAuraIdGenerator
    {
        private int _counter;

        public Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken)
        {
            _counter++;
            return Task.FromResult<string?>($"AURA-TST{_counter:D3}");
        }
    }

    private sealed class StubEmailSender : IEmailSender
    {
        public bool ShouldFail { get; set; }
        public int SendCount { get; private set; }
        public string? LastCode { get; private set; }

        public Task SendEmailVerificationCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            SendCount++;
            if (ShouldFail)
            {
                throw new InvalidOperationException("Simulated SMTP 503 outage.");
            }

            LastCode = code;
            return Task.CompletedTask;
        }

        public Task SendPasswordResetCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            return SendEmailVerificationCodeAsync(recipientEmail, displayName, code, expiresAt, cancellationToken);
        }
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeCoupleNotifier
    {
        public List<(IReadOnlyCollection<Guid> UserIds, string EventType, object? Payload)> Events { get; } = [];

        public Task NotifyUsersAsync(
            IEnumerable<Guid> userIds,
            string eventType,
            object? payload = null,
            CancellationToken cancellationToken = default)
        {
            Events.Add((userIds.ToArray(), eventType, payload));
            return Task.CompletedTask;
        }
    }

    private static JwtOptions CreateJwtOptions(int securityStampCacheSeconds = 0) => new()
    {
        Issuer = "DatingWeb.Test",
        Audience = "DatingWeb.TestClient",
        SigningKey = "super-secret-signing-key-for-unit-tests-1234567890",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 30,
        ClockSkewSeconds = 60,
        SecurityStampCacheSeconds = securityStampCacheSeconds
    };

    private static (AuthService Service, StubEmailSender EmailSender, UserSessionSecurityValidator Validator)
        CreateAuthSut(DatingWebDbContext db, FakeTimeProvider clock, int securityStampCacheSeconds = 0)
    {
        var emailSender = new StubEmailSender();
        var jwtOptions = Options.Create(CreateJwtOptions(securityStampCacheSeconds));
        var cache = new MemoryCache(new MemoryCacheOptions());
        var validator = new UserSessionSecurityValidator(db, cache, jwtOptions);

        var service = new AuthService(
            db,
            new PasswordHashService(new PasswordHasher<User>()),
            new TokenService(jwtOptions),
            new StubAuraIdGenerator(),
            jwtOptions,
            Options.Create(new AuthOptions()),
            Options.Create(new EmailVerificationOptions
            {
                SmtpHost = "smtp.test.local",
                SmtpPort = 587,
                UseSsl = true,
                SmtpUserName = "mailer",
                SmtpPassword = "smtp-test-password",
                SenderEmail = "noreply@test.local",
                SenderName = "DatingWeb Test"
            }),
            emailSender,
            new PasswordHasher<PendingRegistration>(),
            clock,
            validator);

        return (service, emailSender, validator);
    }

    private static void SeedUserRole(DatingWebDbContext db, DateTime now)
    {
        if (db.Roles.Any(r => r.Code == AuthRoles.User))
        {
            return;
        }

        var role = new Role();
        db.Roles.Add(role);
        db.Entry(role).Property(r => r.Code).CurrentValue = AuthRoles.User;
        db.Entry(role).Property(r => r.Name).CurrentValue = "Customer User";
        db.Entry(role).Property(r => r.IsSystemRole).CurrentValue = true;
        db.Entry(role).Property(r => r.CreatedAt).CurrentValue = now;
        db.SaveChanges();
    }

    private static User CreateConfirmedUser(string email, string userName, DateTime now)
    {
        var user = User.Create(
            email,
            email.ToUpperInvariant(),
            userName,
            userName.ToUpperInvariant(),
            "hash",
            now);
        user.ConfirmEmail(now);
        return user;
    }

    [Fact]
    public async Task RegisterAsync_ExceedingSqlColumnMaxLengths_ReturnsValidationMaxLength()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var (sut, emailSender, _) = CreateAuthSut(db, clock);

        var longEmail = $"{new string('a', 246)}@example.com"; // 258 > 256
        var emailRes = await sut.RegisterAsync(
            new RegisterRequest(longEmail, "valid_user", "StrongPass@123", "Valid Name"),
            CancellationToken.None);
        Assert.False(emailRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, emailRes.Status);
        Assert.Equal(ErrorCodes.ValidationMaxLength, emailRes.Error!.Code);
        Assert.Equal("email", emailRes.Error.Field, ignoreCase: true);

        var longUserName = new string('u', 101); // > 100
        var userRes = await sut.RegisterAsync(
            new RegisterRequest("valid@example.com", longUserName, "StrongPass@123", "Valid Name"),
            CancellationToken.None);
        Assert.False(userRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, userRes.Status);
        Assert.Equal(ErrorCodes.ValidationMaxLength, userRes.Error!.Code);
        Assert.Equal("userName", userRes.Error.Field, ignoreCase: true);

        var longDisplayName = new string('d', 121); // > 120
        var displayRes = await sut.RegisterAsync(
            new RegisterRequest("valid@example.com", "valid_user", "StrongPass@123", longDisplayName),
            CancellationToken.None);
        Assert.False(displayRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, displayRes.Status);
        Assert.Equal(ErrorCodes.ValidationMaxLength, displayRes.Error!.Code);
        Assert.Equal("displayName", displayRes.Error.Field, ignoreCase: true);

        Assert.Equal(0, emailSender.SendCount);
    }

    [Fact]
    public async Task RegisterAsync_ReattemptSameEmail_EnforcesCooldownAndReplacesOtpAfterCooldown()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        SeedUserRole(db, clock.GetUtcNow().UtcDateTime);
        var (sut, emailSender, _) = CreateAuthSut(db, clock);

        var first = await sut.RegisterAsync(
            new RegisterRequest("guest@example.com", "guest_one", "StrongPass@123", "Guest One"),
            CancellationToken.None);
        Assert.True(first.IsSuccess);
        var code1 = emailSender.LastCode!;

        // 30s later (< 60s ResendCooldownSeconds) -> 409 cooldown, SMTP not called again
        clock.Advance(TimeSpan.FromSeconds(30));
        var tooSoon = await sut.RegisterAsync(
            new RegisterRequest("guest@example.com", "guest_two", "StrongPass@123", "Guest Two"),
            CancellationToken.None);
        Assert.False(tooSoon.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, tooSoon.Status);
        Assert.Equal(ErrorCodes.AuthEmailOtpResendTooSoon, tooSoon.Error!.Code);
        Assert.Equal(1, emailSender.SendCount);

        // 31s later (61s total, cooldown elapsed) -> succeeds, updates PendingRegistration & issues code2
        clock.Advance(TimeSpan.FromSeconds(31));
        var second = await sut.RegisterAsync(
            new RegisterRequest("guest@example.com", "guest_two", "StrongPass@456", "Guest Two"),
            CancellationToken.None);
        Assert.True(second.IsSuccess);
        Assert.Equal(2, emailSender.SendCount);
        var code2 = emailSender.LastCode!;
        Assert.NotEqual(code1, code2);

        // Old code1 is invalidated, new code2 verifies into updated profile/userName
        var wrongVerify = await sut.VerifyEmailAsync(new VerifyEmailRequest("guest@example.com", code1), null, null, CancellationToken.None);
        Assert.False(wrongVerify.IsSuccess);
        Assert.Equal(ErrorCodes.AuthEmailOtpInvalid, wrongVerify.Error!.Code);

        var rightVerify = await sut.VerifyEmailAsync(new VerifyEmailRequest("guest@example.com", code2), null, null, CancellationToken.None);
        Assert.True(rightVerify.IsSuccess);
        Assert.Equal("guest_two", rightVerify.Value!.User.UserName);
        Assert.Equal("Guest Two", rightVerify.Value.User.DisplayName);
    }

    [Fact]
    public async Task RegisterAndResend_WhenSmtpFails_PreservesOldOtpCooldownAndUnconfirmedUser()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        SeedUserRole(db, clock.GetUtcNow().UtcDateTime);
        var (sut, emailSender, _) = CreateAuthSut(db, clock);

        // Scenario A: Legacy unconfirmed User exists, SMTP fails on RegisterAsync -> must NOT discard User or insert PendingRegistration
        var legacyUnconfirmed = User.Create(
            "legacy@example.com",
            "LEGACY@EXAMPLE.COM",
            "legacy_user",
            "LEGACY_USER",
            "hash",
            clock.GetUtcNow().UtcDateTime);
        var originalStamp = legacyUnconfirmed.SecurityStamp;
        db.Users.Add(legacyUnconfirmed);
        await db.SaveChangesAsync();

        emailSender.ShouldFail = true;
        var failedReg = await sut.RegisterAsync(
            new RegisterRequest("legacy@example.com", "legacy_new", "StrongPass@123", "Legacy New"),
            CancellationToken.None);
        Assert.False(failedReg.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ServiceUnavailable, failedReg.Status);
        Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, failedReg.Error!.Code);

        var userAfterFail = await db.Users.SingleAsync(u => u.Id == legacyUnconfirmed.Id);
        Assert.False(userAfterFail.IsDeleted);
        Assert.Equal("LEGACY@EXAMPLE.COM", userAfterFail.NormalizedEmail);
        Assert.Equal(originalStamp, userAfterFail.SecurityStamp);
        Assert.False(await db.PendingRegistrations.AnyAsync(p => p.NormalizedEmail == "LEGACY@EXAMPLE.COM"));

        // Scenario B: Valid registration succeeds, cooldown elapses, Resend fails on SMTP -> old OTP & cooldown preserved
        emailSender.ShouldFail = false;
        var okReg = await sut.RegisterAsync(
            new RegisterRequest("otpkeep@example.com", "otpkeep_user", "StrongPass@123", "Otp Keep"),
            CancellationToken.None);
        Assert.True(okReg.IsSuccess);
        var code1 = emailSender.LastCode!;
        var sentAt1 = (await db.PendingRegistrations.SingleAsync(p => p.NormalizedEmail == "OTPKEEP@EXAMPLE.COM")).LastCodeSentAt;

        clock.Advance(TimeSpan.FromSeconds(65));
        emailSender.ShouldFail = true;
        var failedResend = await sut.ResendEmailVerificationAsync(
            new ResendEmailVerificationRequest("otpkeep@example.com"),
            CancellationToken.None);
        Assert.False(failedResend.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ServiceUnavailable, failedResend.Status);
        Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, failedResend.Error!.Code);

        var pendingAfterFail = await db.PendingRegistrations.SingleAsync(p => p.NormalizedEmail == "OTPKEEP@EXAMPLE.COM");
        Assert.Equal(sentAt1, pendingAfterFail.LastCodeSentAt); // Cooldown not reset to now!

        // Verifying with old OTP still works!
        var verifyWithOldOtp = await sut.VerifyEmailAsync(
            new VerifyEmailRequest("otpkeep@example.com", code1),
            null,
            null,
            CancellationToken.None);
        Assert.True(verifyWithOldOtp.IsSuccess);
    }

    [Fact]
    public async Task LogoutAllAsync_RotatesSecurityStamp_AndValidatorImmediatelyRejectsOldTokenAndLockedOrDeletedUsers()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var user = CreateConfirmedUser("sec@example.com", "sec_user", clock.GetUtcNow().UtcDateTime);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var (sut, _, validator) = CreateAuthSut(db, clock, securityStampCacheSeconds: 60);
        var tokenService = new TokenService(Options.Create(CreateJwtOptions(60)));
        var generated = tokenService.GenerateAccessToken(user, "Sec User", [AuthRoles.User], []);

        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(generated.AccessToken);
        var oldStampClaim = parsed.Claims.Single(c => c.Type == AuthClaimTypes.SecurityStamp).Value;
        Assert.Equal(user.SecurityStamp, oldStampClaim);

        // Populates cache and returns true
        Assert.True(await validator.IsSessionValidAsync(user.Id, oldStampClaim));

        // LogoutAll rotates stamp AND invalidates cache immediately
        var logoutAll = await sut.LogoutAllAsync(user.Id, CancellationToken.None);
        Assert.True(logoutAll.IsSuccess);
        Assert.NotEqual(oldStampClaim, user.SecurityStamp);

        Assert.False(await validator.IsSessionValidAsync(user.Id, oldStampClaim));
        Assert.True(await validator.IsSessionValidAsync(user.Id, user.SecurityStamp));

        // Without cache (default SecurityStampCacheSeconds = 0), locking or soft-deleting user immediately invalidates active session
        var (_, _, uncachedValidator) = CreateAuthSut(db, clock, securityStampCacheSeconds: 0);
        Assert.True(await uncachedValidator.IsSessionValidAsync(user.Id, user.SecurityStamp));

        db.Entry(user).Property(u => u.Status).CurrentValue = UserStatus.Locked;
        await db.SaveChangesAsync();
        Assert.False(await uncachedValidator.IsSessionValidAsync(user.Id, user.SecurityStamp));

        db.Entry(user).Property(u => u.Status).CurrentValue = UserStatus.Active;
        db.Entry(user).Property(u => u.IsDeleted).CurrentValue = true;
        await db.SaveChangesAsync();
        Assert.False(await uncachedValidator.IsSessionValidAsync(user.Id, user.SecurityStamp));
    }

    [Fact]
    public async Task ProfileService_LookupByAuraId_RejectsLockedOrDeletedCallerAndTarget()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var caller = CreateConfirmedUser("caller@example.com", "caller", now);
        var activeTarget = CreateConfirmedUser("act@example.com", "act", now);
        var lockedTarget = CreateConfirmedUser("lock@example.com", "lock", now);
        db.Entry(lockedTarget).Property(u => u.Status).CurrentValue = UserStatus.Locked;
        var deletedTarget = CreateConfirmedUser("del@example.com", "del", now);
        db.Entry(deletedTarget).Property(u => u.IsDeleted).CurrentValue = true;

        db.Users.AddRange(caller, activeTarget, lockedTarget, deletedTarget);
        db.UserProfiles.AddRange(
            UserProfile.Create(caller.Id, "Caller", "AURA-CALL01", now),
            UserProfile.Create(activeTarget.Id, "Active Target", "AURA-ACT001", now),
            UserProfile.Create(lockedTarget.Id, "Locked Target", "AURA-LCK001", now),
            UserProfile.Create(deletedTarget.Id, "Deleted Target", "AURA-DEL001", now));
        await db.SaveChangesAsync();

        var sut = new ProfileService(db, new StubAuraIdGenerator(), Options.Create(new AuthOptions()), clock);

        Assert.True((await sut.LookupByAuraIdAsync(caller.Id, "AURA-ACT001", CancellationToken.None)).IsSuccess);

        var lockedLookup = await sut.LookupByAuraIdAsync(caller.Id, "AURA-LCK001", CancellationToken.None);
        Assert.False(lockedLookup.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, lockedLookup.Status);
        Assert.Equal(ErrorCodes.ProfileAuraIdNotFound, lockedLookup.Error!.Code);

        var deletedLookup = await sut.LookupByAuraIdAsync(caller.Id, "AURA-DEL001", CancellationToken.None);
        Assert.False(deletedLookup.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, deletedLookup.Status);
        Assert.Equal(ErrorCodes.ProfileAuraIdNotFound, deletedLookup.Error!.Code);

        db.Entry(caller).Property(u => u.Status).CurrentValue = UserStatus.Locked;
        await db.SaveChangesAsync();
        var lockedCaller = await sut.LookupByAuraIdAsync(caller.Id, "AURA-ACT001", CancellationToken.None);
        Assert.False(lockedCaller.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Unauthorized, lockedCaller.Status);
        Assert.Equal(ErrorCodes.AuthUserLocked, lockedCaller.Error!.Code);

        db.Entry(caller).Property(u => u.IsDeleted).CurrentValue = true;
        await db.SaveChangesAsync();
        var deletedCaller = await sut.LookupByAuraIdAsync(caller.Id, "AURA-ACT001", CancellationToken.None);
        Assert.False(deletedCaller.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Unauthorized, deletedCaller.Status);
        Assert.Equal(ErrorCodes.AuthUserDeleted, deletedCaller.Error!.Code);
    }

    [Fact]
    public async Task ProfileService_UpdateProfile_ValidatesBirthDateGenderTrimmedBio_AndEmitsCoupleStateChanged()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var userA = CreateConfirmedUser("pa@example.com", "pa", now);
        var userB = CreateConfirmedUser("pb@example.com", "pb", now);
        var profileA = UserProfile.Create(userA.Id, "Alice", "AURA-PA0001", now);
        var profileB = UserProfile.Create(userB.Id, "Bob", "AURA-PB0001", now);
        var avatar = UploadedFile.Create(
            Guid.NewGuid(),
            userA.Id,
            "avatar.png",
            "avatar.png",
            "image/png",
            1024,
            "Local",
            "avatars/avatar.png",
            (byte)FilePurpose.Avatar,
            null,
            null,
            now);

        var couple = Couple.Create(new DateOnly(2025, 1, 1), now);
        db.Users.AddRange(userA, userB);
        db.UserProfiles.AddRange(profileA, profileB);
        db.Files.Add(avatar);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));
        await db.SaveChangesAsync();

        var notifier = new RecordingRealtimeNotifier();
        var sut = new ProfileService(db, new StubAuraIdGenerator(), Options.Create(new AuthOptions()), clock, notifier);

        // Future BirthDate -> 400 VALIDATION_OUT_OF_RANGE
        var futureBirth = await sut.UpdateProfileAsync(
            userA.Id,
            new UpdateProfileRequest("Alice", null, new DateOnly(2026, 12, 6), null, 2),
            CancellationToken.None);
        Assert.False(futureBirth.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, futureBirth.Error!.Code);

        // Invalid Gender -> 400 VALIDATION_OUT_OF_RANGE
        var badGender = await sut.UpdateProfileAsync(
            userA.Id,
            new UpdateProfileRequest("Alice", null, new DateOnly(2000, 1, 1), null, 9),
            CancellationToken.None);
        Assert.False(badGender.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, badGender.Error!.Code);

        // Bio > 500 even after trim -> 400 VALIDATION_MAX_LENGTH
        var tooLongBio = await sut.UpdateProfileAsync(
            userA.Id,
            new UpdateProfileRequest("Alice", new string('x', 501), new DateOnly(2000, 1, 1), null, 2),
            CancellationToken.None);
        Assert.False(tooLongBio.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationMaxLength, tooLongBio.Error!.Code);

        // Padded 500-char Bio succeeds and trims, without changing DisplayName/Avatar -> no CoupleStateChanged
        var paddedBio = $"   {new string('x', 500)}   ";
        var bioOnlyRes = await sut.UpdateProfileAsync(
            userA.Id,
            new UpdateProfileRequest("Alice", paddedBio, new DateOnly(2026, 12, 5), null, 2),
            CancellationToken.None);
        Assert.True(bioOnlyRes.IsSuccess);
        Assert.Equal(500, bioOnlyRes.Value!.Bio!.Length);
        Assert.Empty(notifier.Events);

        // Changing DisplayName emits CoupleStateChanged ONLY to partner (excludes caller userA)
        var renameRes = await sut.UpdateProfileAsync(
            userA.Id,
            new UpdateProfileRequest("Alice Renamed", "Hello", new DateOnly(2000, 1, 1), null, 2),
            CancellationToken.None);
        Assert.True(renameRes.IsSuccess);
        Assert.Single(notifier.Events);
        Assert.Equal(RealtimeCoupleEvents.CoupleStateChanged, notifier.Events[0].EventType);
        Assert.DoesNotContain(userA.Id, notifier.Events[0].UserIds);
        Assert.Equal([userB.Id], notifier.Events[0].UserIds);

        // Changing AvatarFileId emits CoupleStateChanged ONLY to partner again
        var avatarRes = await sut.UpdateProfileAsync(
            userA.Id,
            new UpdateProfileRequest("Alice Renamed", "Hello", new DateOnly(2000, 1, 1), avatar.Id, 2),
            CancellationToken.None);
        Assert.True(avatarRes.IsSuccess);
        Assert.Equal(2, notifier.Events.Count);
        Assert.Equal(RealtimeCoupleEvents.CoupleStateChanged, notifier.Events[1].EventType);
        Assert.DoesNotContain(userA.Id, notifier.Events[1].UserIds);
        Assert.Equal([userB.Id], notifier.Events[1].UserIds);
    }

    [Fact]
    public async Task RegisterAsync_ReclaimsExpiredConflictingUserName_WithoutDeletingUnrelatedExpiredRegistrations()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (sut, _, _) = CreateAuthSut(db, clock);

        var unrelatedExpired = PendingRegistration.Create(
            "unrelated@example.com",
            "UNRELATED@EXAMPLE.COM",
            "unrelated_u",
            "UNRELATED_U",
            "Unrelated",
            "hash",
            "codehash",
            now.AddMinutes(-5),
            now.AddMinutes(-15));

        var conflictingExpired = PendingRegistration.Create(
            "oldowner@example.com",
            "OLDOWNER@EXAMPLE.COM",
            "desired_handle",
            "DESIRED_HANDLE",
            "Old Owner",
            "hash",
            "codehash",
            now.AddMinutes(-2),
            now.AddMinutes(-12));

        db.PendingRegistrations.AddRange(unrelatedExpired, conflictingExpired);
        await db.SaveChangesAsync();

        var reclaimRes = await sut.RegisterAsync(
            new RegisterRequest("newowner@example.com", "desired_handle", "StrongPass@123", "New Owner"),
            CancellationToken.None);
        Assert.True(reclaimRes.IsSuccess);

        // Expired conflicting username was removed and replaced by newowner, while unrelatedExpired was untouched
        Assert.False(await db.PendingRegistrations.AnyAsync(p => p.Id == conflictingExpired.Id));
        Assert.True(await db.PendingRegistrations.AnyAsync(p => p.Id == unrelatedExpired.Id));
        Assert.True(await db.PendingRegistrations.AnyAsync(p =>
            p.NormalizedEmail == "NEWOWNER@EXAMPLE.COM" && p.NormalizedUserName == "DESIRED_HANDLE"));
    }
}
