using System.IdentityModel.Tokens.Jwt;
using DatingWeb.Api.Controllers;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class PasswordFlowsUnitTests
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
            return Task.FromResult<string?>($"AURA-PWD{_counter:D3}");
        }
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public bool ShouldFail { get; set; }
        public List<(string Email, string DisplayName, string Code, DateTime ExpiresAt)> SentVerificationEmails { get; } = [];
        public List<(string Email, string DisplayName, string Code, DateTime ExpiresAt)> SentPasswordResetEmails { get; } = [];

        public Task SendEmailVerificationCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            if (ShouldFail)
            {
                throw new InvalidOperationException("Simulated SMTP outage.");
            }

            SentVerificationEmails.Add((recipientEmail, displayName, code, expiresAt));
            return Task.CompletedTask;
        }

        public Task SendPasswordResetCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            if (ShouldFail)
            {
                throw new InvalidOperationException("Simulated SMTP outage.");
            }

            SentPasswordResetEmails.Add((recipientEmail, displayName, code, expiresAt));
            return Task.CompletedTask;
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

    private sealed class StubCurrentUserService : ICurrentUserService
    {
        public Guid? UserId { get; init; }
        public string? Email { get; init; }
        public string? UserName { get; init; }
        public bool IsAuthenticated => UserId.HasValue;
        public IReadOnlyCollection<string> Roles { get; init; } = [];
        public IReadOnlyCollection<string> Permissions { get; init; } = [];
    }

    private static JwtOptions CreateJwtOptions(int securityStampCacheSeconds = 60) => new()
    {
        Issuer = "DatingWeb.UnitTest",
        Audience = "DatingWeb.UnitTestClient",
        SigningKey = "super-secret-signing-key-for-password-unit-tests-123456",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 30,
        ClockSkewSeconds = 60,
        SecurityStampCacheSeconds = securityStampCacheSeconds
    };

    private static EmailVerificationOptions CreateConfiguredSmtpOptions() => new()
    {
        SmtpHost = "smtp.test.local",
        SmtpPort = 587,
        UseSsl = true,
        SmtpUserName = "mailer",
        SmtpPassword = "smtp-unit-test-password",
        SenderEmail = "noreply@test.local",
        SenderName = "Aura of Intimacy"
    };

    private static (
        AuthService Service,
        RecordingEmailSender EmailSender,
        RecordingRealtimeNotifier Notifier,
        UserSessionSecurityValidator Validator,
        PasswordHashService PasswordHasher,
        TokenService TokenService)
        CreateSut(
            DatingWebDbContext db,
            FakeTimeProvider clock,
            EmailVerificationOptions? smtpOptions = null,
            PasswordResetOptions? resetOptions = null,
            AuthOptions? authOptions = null)
    {
        var emailSender = new RecordingEmailSender();
        var notifier = new RecordingRealtimeNotifier();
        var jwtOptions = Options.Create(CreateJwtOptions());
        var cache = new MemoryCache(new MemoryCacheOptions());
        var validator = new UserSessionSecurityValidator(db, cache, jwtOptions);
        var passwordHasher = new PasswordHashService(new PasswordHasher<User>());
        var tokenService = new TokenService(jwtOptions);
        var auditWriter = new AuditWriter(db, clock);

        var service = new AuthService(
            db,
            passwordHasher,
            tokenService,
            new StubAuraIdGenerator(),
            jwtOptions,
            Options.Create(authOptions ?? new AuthOptions()),
            Options.Create(smtpOptions ?? CreateConfiguredSmtpOptions()),
            emailSender,
            new PasswordHasher<PendingRegistration>(),
            clock,
            validator,
            appSettingReader: null,
            Options.Create(resetOptions ?? new PasswordResetOptions()),
            new PasswordHasher<PasswordResetToken>(),
            auditWriter,
            notifier);

        return (service, emailSender, notifier, validator, passwordHasher, tokenService);
    }

    private static async Task<User> SeedConfirmedUserAsync(
        DatingWebDbContext db,
        PasswordHashService passwordHasher,
        string email,
        string userName,
        string displayName,
        string rawPassword,
        DateTime now)
    {
        var user = User.Create(
            email,
            email.Trim().ToUpperInvariant(),
            userName,
            userName.Trim().ToUpperInvariant(),
            string.Empty,
            now);
        user.SetPasswordHash(passwordHasher.HashPassword(user, rawPassword));
        user.ConfirmEmail(now);

        var profile = UserProfile.Create(user.Id, displayName, $"AURA-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", now);

        db.Users.Add(user);
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public void DomainEntities_PasswordResetTokenAndRefreshToken_EnforceStateInvariants()
    {
        var createdAt = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
        var expiresAt = createdAt.AddMinutes(15);
        var userId = Guid.NewGuid();

        var token = PasswordResetToken.Create(userId, "USER@EXAMPLE.COM", string.Empty, expiresAt, createdAt);
        Assert.NotEqual(Guid.Empty, token.Id);
        Assert.Equal(userId, token.UserId);
        Assert.Equal("USER@EXAMPLE.COM", token.NormalizedEmail);
        Assert.Equal(expiresAt, token.ExpiresAt);
        Assert.Equal(createdAt, token.LastCodeSentAt);
        Assert.Equal(createdAt, token.CreatedAt);
        Assert.Equal(0, token.FailedAttemptCount);
        Assert.Null(token.UsedAt);

        token.SetCodeHash("hashed_otp_value");
        Assert.Equal("hashed_otp_value", token.CodeHash);

        token.RecordFailedAttempt();
        token.RecordFailedAttempt();
        Assert.Equal(2, token.FailedAttemptCount);

        var firstUsedAt = createdAt.AddMinutes(2);
        token.MarkUsed(firstUsedAt);
        token.MarkUsed(createdAt.AddMinutes(5)); // Idempotent: preserves original UsedAt
        Assert.Equal(firstUsedAt, token.UsedAt);

        var refresh = RefreshToken.Create(userId, "rt_hash", createdAt.AddDays(30), "Chrome", "127.0.0.1", createdAt);
        Assert.False(refresh.IsRevoked());
        Assert.Null(refresh.RevokedReason);

        var revokedAt = createdAt.AddMinutes(3);
        refresh.Revoke(revokedAt, RefreshTokenRevocationReasons.PasswordReset);
        refresh.Revoke(createdAt.AddMinutes(10), RefreshTokenRevocationReasons.PasswordChanged);

        Assert.True(refresh.IsRevoked());
        Assert.Equal(revokedAt, refresh.RevokedAt);
        Assert.Equal(RefreshTokenRevocationReasons.PasswordReset, refresh.RevokedReason);
    }

    [Theory]
    [InlineData(3, 15, 60, 5)]
    [InlineData(9, 15, 60, 5)]
    [InlineData(6, 0, 60, 5)]
    [InlineData(6, 15, 0, 5)]
    [InlineData(6, 15, 60, 0)]
    public void PasswordResetOptions_InvalidConfiguration_FailsValidateOnStart(
        int codeLength,
        int expiryMinutes,
        int cooldownSeconds,
        int maxAttempts)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=DatingWeb_Test_Opt;Trusted_Connection=True;",
                ["FileStorage:Provider"] = "Local",
                ["FileStorage:LocalRootPath"] = "App_Data/Uploads",
                ["FileStorage:MaxAvatarBytes"] = "1024",
                ["FileStorage:MaxMemoryImageBytes"] = "1024",
                ["FileStorage:MaxDatePlanCoverBytes"] = "1024",
                ["FileStorage:MaxCoupleHeroBackgroundBytes"] = "1024",
                ["FileStorage:MaxSupportAttachmentBytes"] = "1024",
                ["FileStorage:MaxImagesPerMemory"] = "5",
                ["FileStorage:AllowedExtensions:0"] = ".jpg",
                ["FileStorage:AllowedContentTypes:0"] = "image/jpeg",
                ["PasswordReset:CodeLength"] = codeLength.ToString(),
                ["PasswordReset:CodeExpiryMinutes"] = expiryMinutes.ToString(),
                ["PasswordReset:ResendCooldownSeconds"] = cooldownSeconds.ToString(),
                ["PasswordReset:MaxFailedAttempts"] = maxAttempts.ToString()
            })
            .Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(config);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<PasswordResetOptions>>().Value);
    }

    [Theory]
    [InlineData(0, 128)]
    [InlineData(-3, 128)]
    [InlineData(12, 8)]
    public void AuthOptions_InvalidPasswordBounds_FailsValidateOnStart(int minLength, int maxLength)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=DatingWeb_Test_Opt;Trusted_Connection=True;",
                ["FileStorage:Provider"] = "Local",
                ["FileStorage:LocalRootPath"] = "App_Data/Uploads",
                ["FileStorage:MaxAvatarBytes"] = "1024",
                ["FileStorage:MaxMemoryImageBytes"] = "1024",
                ["FileStorage:MaxDatePlanCoverBytes"] = "1024",
                ["FileStorage:MaxCoupleHeroBackgroundBytes"] = "1024",
                ["FileStorage:MaxSupportAttachmentBytes"] = "1024",
                ["FileStorage:MaxImagesPerMemory"] = "5",
                ["FileStorage:AllowedExtensions:0"] = ".jpg",
                ["FileStorage:AllowedContentTypes:0"] = "image/jpeg",
                ["Auth:PasswordMinLength"] = minLength.ToString(),
                ["Auth:PasswordMaxLength"] = maxLength.ToString()
            })
            .Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(config);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<AuthOptions>>().Value);
    }

    [Fact]
    public async Task SmtpEmailSender_SendPasswordResetCodeAsync_WithoutSmtpConfig_ThrowsInvalidOperationException()
    {
        var sender = new SmtpEmailSender(
            Options.Create(new EmailVerificationOptions()),
            NullLogger<SmtpEmailSender>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendPasswordResetCodeAsync(
                "user@example.com",
                "User",
                "123456",
                new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));
    }

    [Fact]
    public async Task ForgotPasswordAsync_InvalidEmailFormats_Returns400ValidationErrors_AndSendsNoEmail()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero));
        var (sut, emailSender, _, _, _, _) = CreateSut(db, clock);

        var emptyRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest(""), CancellationToken.None);
        Assert.False(emptyRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, emptyRes.Status);
        Assert.Equal(ErrorCodes.ValidationRequired, emptyRes.Error!.Code);

        var wsRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("   "), CancellationToken.None);
        Assert.False(wsRes.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationRequired, wsRes.Error!.Code);

        var tooLongEmail = $"{new string('a', 246)}@example.com";
        var maxLenRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest(tooLongEmail), CancellationToken.None);
        Assert.False(maxLenRes.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationMaxLength, maxLenRes.Error!.Code);

        var badFmtRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("not-an-email"), CancellationToken.None);
        Assert.False(badFmtRes.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat, badFmtRes.Error!.Code);

        Assert.Empty(emailSender.SentPasswordResetEmails);
        Assert.Equal(0, await db.PasswordResetTokens.CountAsync());
    }

    [Fact]
    public async Task ForgotPasswordAsync_WhenSmtpNotConfigured_Returns503SmtpNotConfigured()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero));
        var (sut, emailSender, _, _, _, _) = CreateSut(db, clock, smtpOptions: new EmailVerificationOptions());

        var res = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("anyone@example.com"), CancellationToken.None);
        Assert.False(res.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ServiceUnavailable, res.Status);
        Assert.Equal(ErrorCodes.AuthEmailSmtpNotConfigured, res.Error!.Code);
        Assert.Empty(emailSender.SentPasswordResetEmails);
    }

    [Fact]
    public async Task ForgotPasswordAsync_AntiEnumeration_NonExistentDeletedLockedAndUnconfirmed_ReturnIdentical200WithZeroSideEffects()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (sut, emailSender, _, _, hasher, _) = CreateSut(db, clock);

        var activeUser = await SeedConfirmedUserAsync(db, hasher, "active@example.com", "active_u", "Active User", "OldPass@123", now);

        var unconfirmedUser = User.Create("unconfirmed@example.com", "UNCONFIRMED@EXAMPLE.COM", "unconf_u", "UNCONF_U", "hash", now);
        var lockedUser = await SeedConfirmedUserAsync(db, hasher, "locked@example.com", "locked_u", "Locked User", "OldPass@123", now);
        lockedUser.Lock("Policy violation", activeUser.Id, now);

        var deletedUser = await SeedConfirmedUserAsync(db, hasher, "deleted@example.com", "deleted_u", "Deleted User", "OldPass@123", now);
        deletedUser.SoftDeleteByAdmin("Requested deletion", activeUser.Id, now);

        db.Users.Add(unconfirmedUser);
        await db.SaveChangesAsync();

        var activeRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("active@example.com"), CancellationToken.None);
        Assert.True(activeRes.IsSuccess);
        Assert.Single(emailSender.SentPasswordResetEmails);

        var unknownRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("ghost@example.com"), CancellationToken.None);
        var unconfirmedRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("unconfirmed@example.com"), CancellationToken.None);
        var lockedRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("locked@example.com"), CancellationToken.None);
        var deletedRes = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("deleted@example.com"), CancellationToken.None);

        foreach (var candidate in new[] { unknownRes, unconfirmedRes, lockedRes, deletedRes })
        {
            Assert.True(candidate.IsSuccess);
            Assert.Equal(activeRes.Value!.Message, candidate.Value!.Message);
            Assert.Equal(activeRes.Value.ExpiresInMinutes, candidate.Value.ExpiresInMinutes);
            Assert.Equal(activeRes.Value.ResendCooldownSeconds, candidate.Value.ResendCooldownSeconds);
        }

        // Only the 1 active confirmed user got an email, token, or audit log
        Assert.Single(emailSender.SentPasswordResetEmails);
        Assert.Equal(1, await db.PasswordResetTokens.CountAsync());
        Assert.Equal(1, await db.AuditLogs.CountAsync());
    }

    [Fact]
    public async Task ForgotPasswordAsync_EnforcesSilentCooldown_InvalidatesOlderTokensAfterCooldown_PreservesStateOnSmtpFailure_AndRedactsAudit()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (sut, emailSender, _, _, hasher, _) = CreateSut(db, clock);

        var user = await SeedConfirmedUserAsync(db, hasher, "alice@example.com", "alice", "Alice", "InitialPass@123", now);

        // 1. First request sends OTP #1 and writes redacted AuditLog
        var first = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("  Alice@example.com  "), CancellationToken.None);
        Assert.True(first.IsSuccess);
        Assert.Equal(15, first.Value!.ExpiresInMinutes);
        Assert.Equal(60, first.Value.ResendCooldownSeconds);
        Assert.Single(emailSender.SentPasswordResetEmails);

        var otp1 = emailSender.SentPasswordResetEmails[0].Code;
        Assert.Equal(6, otp1.Length);
        Assert.All(otp1, c => Assert.True(char.IsAsciiDigit(c)));

        var token1 = await db.PasswordResetTokens.SingleAsync();
        Assert.NotEqual(otp1, token1.CodeHash);
        Assert.Null(token1.UsedAt);

        var audit1 = await db.AuditLogs.SingleAsync();
        Assert.Equal("AUTH_PASSWORD_RESET_REQUESTED", audit1.Action);
        Assert.Equal(user.Id, audit1.ActorUserId);
        Assert.DoesNotContain(otp1, audit1.NewValueJson ?? string.Empty);
        Assert.DoesNotContain(token1.CodeHash, audit1.NewValueJson ?? string.Empty);

        // 2. Request within 60s cooldown -> silent 200 OK, NO 2nd email, NO 2nd token, token1 remains active
        clock.Advance(TimeSpan.FromSeconds(45));
        var duringCooldown = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("alice@example.com"), CancellationToken.None);
        Assert.True(duringCooldown.IsSuccess);
        Assert.Equal(first.Value.Message, duringCooldown.Value!.Message);
        Assert.Single(emailSender.SentPasswordResetEmails);
        Assert.Equal(1, await db.PasswordResetTokens.CountAsync());
        Assert.Null((await db.PasswordResetTokens.SingleAsync()).UsedAt);

        // 3. Cooldown elapses (61s total), but SMTP fails -> 503 and token1 is STILL active and valid!
        clock.Advance(TimeSpan.FromSeconds(16));
        emailSender.ShouldFail = true;
        var smtpFail = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("alice@example.com"), CancellationToken.None);
        Assert.False(smtpFail.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ServiceUnavailable, smtpFail.Status);
        Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, smtpFail.Error!.Code);
        Assert.Equal(1, await db.PasswordResetTokens.CountAsync());
        Assert.Null((await db.PasswordResetTokens.SingleAsync()).UsedAt);

        // 4. SMTP recovers -> sends OTP #2, marks token1 as UsedAt != null, stores token2
        emailSender.ShouldFail = false;
        var second = await sut.ForgotPasswordAsync(new ForgotPasswordRequest("alice@example.com"), CancellationToken.None);
        Assert.True(second.IsSuccess);
        Assert.Equal(2, emailSender.SentPasswordResetEmails.Count);
        var otp2 = emailSender.SentPasswordResetEmails[1].Code;

        var allTokens = await db.PasswordResetTokens.OrderBy(t => t.CreatedAt).ToListAsync();
        Assert.Equal(2, allTokens.Count);
        Assert.NotNull(allTokens[0].UsedAt);
        Assert.Null(allTokens[1].UsedAt);

        // Old otp1 fails (assuming otp1 != otp2), new otp2 succeeds
        if (otp1 != otp2)
        {
            var oldCodeAttempt = await sut.ResetPasswordAsync(
                new ResetPasswordRequest("alice@example.com", otp1, "UpdatedPass@456"),
                CancellationToken.None);
            Assert.False(oldCodeAttempt.IsSuccess);
            Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, oldCodeAttempt.Error!.Code);
        }

        var newCodeAttempt = await sut.ResetPasswordAsync(
            new ResetPasswordRequest("alice@example.com", otp2, "UpdatedPass@456"),
            CancellationToken.None);
        Assert.True(newCodeAttempt.IsSuccess);
    }

    [Fact]
    public async Task ResetPasswordAsync_ValidationExpiryMaxAttemptsAndFullSuccessLifecycle()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (sut, emailSender, notifier, validator, hasher, tokenService) = CreateSut(db, clock);

        var user = await SeedConfirmedUserAsync(db, hasher, "bob@example.com", "bob", "Bob", "OldPassword@123", now);

        // Seed 2 active RefreshTokens and cache current JWT SecurityStamp
        var loginRes1 = await sut.LoginAsync(new LoginRequest("bob@example.com", "OldPassword@123"), "iPhone", "10.0.0.1", CancellationToken.None);
        var loginRes2 = await sut.LoginAsync(new LoginRequest("bob@example.com", "OldPassword@123"), "MacBook", "10.0.0.2", CancellationToken.None);
        Assert.True(loginRes1.IsSuccess && loginRes2.IsSuccess);

        var oldJwt = new JwtSecurityTokenHandler().ReadJwtToken(loginRes1.Value!.AccessToken);
        var oldStamp = oldJwt.Claims.Single(c => c.Type == AuthClaimTypes.SecurityStamp).Value;
        Assert.True(await validator.IsSessionValidAsync(user.Id, oldStamp));

        // 1. Input validations on ResetPasswordAsync
        var badCodeRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", "12AB56", "NewPassword@123"), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat, badCodeRes.Error!.Code);

        var wsPassRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", "123456", "          "), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationRequired, wsPassRes.Error!.Code);

        var shortPassRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", "123456", "Short1!"), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationMinLength, shortPassRes.Error!.Code);

        var longPassRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", "123456", new string('P', 129)), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationMaxLength, longPassRes.Error!.Code);

        // 2. Reset without active token -> AUTH_PASSWORD_RESET_CODE_INVALID (same as unknown email)
        var noTokenRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", "123456", "NewPassword@123"), CancellationToken.None);
        var unknownEmailRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("nobody@example.com", "123456", "NewPassword@123"), CancellationToken.None);
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, noTokenRes.Error!.Code);
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, unknownEmailRes.Error!.Code);

        // 3. Request OTP #1, advance past 15 minutes -> AUTH_PASSWORD_RESET_CODE_EXPIRED
        await sut.ForgotPasswordAsync(new ForgotPasswordRequest("bob@example.com"), CancellationToken.None);
        var expiredOtp = emailSender.SentPasswordResetEmails.Last().Code;
        clock.Advance(TimeSpan.FromMinutes(15).Add(TimeSpan.FromSeconds(1)));

        var expiredRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", expiredOtp, "NewPassword@123"), CancellationToken.None);
        Assert.False(expiredRes.IsSuccess);
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeExpired, expiredRes.Error!.Code);

        // 4. Request OTP #2, fail 5 times -> attempts 1..4 return INVALID, attempt 5 returns TOO_MANY_ATTEMPTS, attempt 6 with right OTP STILL returns TOO_MANY_ATTEMPTS
        await sut.ForgotPasswordAsync(new ForgotPasswordRequest("bob@example.com"), CancellationToken.None);
        var bruteTargetOtp = emailSender.SentPasswordResetEmails.Last().Code;
        var wrongOtp = bruteTargetOtp == "000000" ? "999999" : "000000";

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var wrongRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", wrongOtp, "NewPassword@123"), CancellationToken.None);
            Assert.False(wrongRes.IsSuccess);
            Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, wrongRes.Error!.Code);
        }

        var fifthWrongRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", wrongOtp, "NewPassword@123"), CancellationToken.None);
        Assert.False(fifthWrongRes.IsSuccess);
        Assert.Equal(ErrorCodes.AuthPasswordResetTooManyAttempts, fifthWrongRes.Error!.Code);

        var sixthRightRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", bruteTargetOtp, "NewPassword@123"), CancellationToken.None);
        Assert.False(sixthRightRes.IsSuccess);
        Assert.Equal(ErrorCodes.AuthPasswordResetTooManyAttempts, sixthRightRes.Error!.Code);

        // 5. Advance past 60s cooldown, request OTP #3, and complete reset successfully
        clock.Advance(TimeSpan.FromSeconds(65));
        await sut.ForgotPasswordAsync(new ForgotPasswordRequest("bob@example.com"), CancellationToken.None);
        var validOtp = emailSender.SentPasswordResetEmails.Last().Code;
        const string newPassword = "ResetNewPassword@789!";

        var resetOk = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", validOtp, newPassword), CancellationToken.None);
        Assert.True(resetOk.IsSuccess);

        // Verify replay of same OTP is rejected
        var replayRes = await sut.ResetPasswordAsync(new ResetPasswordRequest("bob@example.com", validOtp, "AnotherPassword@999!"), CancellationToken.None);
        Assert.False(replayRes.IsSuccess);
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, replayRes.Error!.Code);

        // Verify SecurityStamp rotated & cached session immediately invalidated
        Assert.NotEqual(oldStamp, user.SecurityStamp);
        Assert.False(await validator.IsSessionValidAsync(user.Id, oldStamp));
        Assert.True(await validator.IsSessionValidAsync(user.Id, user.SecurityStamp));

        // Verify 100% RefreshTokens revoked with RevokedReason == "PasswordReset"
        var refreshTokens = await db.RefreshTokens.Where(t => t.UserId == user.Id).ToListAsync();
        Assert.Equal(2, refreshTokens.Count);
        Assert.All(refreshTokens, t =>
        {
            Assert.NotNull(t.RevokedAt);
            Assert.Equal(RefreshTokenRevocationReasons.PasswordReset, t.RevokedReason);
        });

        // Verify AuditLog AUTH_PASSWORD_RESET_COMPLETED contains NO password, hash, or OTP
        var completedAudit = await db.AuditLogs.SingleAsync(a => a.Action == "AUTH_PASSWORD_RESET_COMPLETED");
        Assert.Equal(user.Id, completedAudit.ActorUserId);
        Assert.DoesNotContain(newPassword, completedAudit.NewValueJson ?? string.Empty);
        Assert.DoesNotContain("OldPassword@123", completedAudit.NewValueJson ?? string.Empty);
        Assert.DoesNotContain(validOtp, completedAudit.NewValueJson ?? string.Empty);
        Assert.DoesNotContain(user.PasswordHash, completedAudit.NewValueJson ?? string.Empty);

        // Verify SignalR SessionRevoked emitted
        Assert.Single(notifier.Events);
        Assert.Equal(RealtimeCoupleEvents.SessionRevoked, notifier.Events[0].EventType);
        Assert.Equal([user.Id], notifier.Events[0].UserIds);

        // Verify old password cannot login, new password can login
        Assert.False((await sut.LoginAsync(new LoginRequest("bob@example.com", "OldPassword@123"), null, null, CancellationToken.None)).IsSuccess);
        Assert.True((await sut.LoginAsync(new LoginRequest("bob@example.com", newPassword), null, null, CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task ChangePasswordAsync_ValidatesCurrentAndNewPassword_RotatesStampRevokesTokensRedactsAuditAndNotifiesSignalR()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (sut, emailSender, notifier, validator, hasher, _) = CreateSut(db, clock);

        const string currentPassword = "CurrentPassword@123!";
        const string newPassword = "BrandNewPassword@456!";
        var user = await SeedConfirmedUserAsync(db, hasher, "carol@example.com", "carol", "Carol", currentPassword, now);

        var session1 = await sut.LoginAsync(new LoginRequest("carol@example.com", currentPassword), "Device1", "10.0.0.1", CancellationToken.None);
        var session2 = await sut.LoginAsync(new LoginRequest("carol@example.com", currentPassword), "Device2", "10.0.0.2", CancellationToken.None);
        Assert.True(session1.IsSuccess && session2.IsSuccess);

        // Also create an unused PasswordResetToken before changing password -> should be invalidated when password changes
        await sut.ForgotPasswordAsync(new ForgotPasswordRequest("carol@example.com"), CancellationToken.None);
        var preChangeResetOtp = emailSender.SentPasswordResetEmails.Single().Code;

        var oldStamp = user.SecurityStamp;
        Assert.True(await validator.IsSessionValidAsync(user.Id, oldStamp));

        // 1. Blank current password -> 400 VALIDATION_REQUIRED
        var blankCurr = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest("", newPassword), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationRequired, blankCurr.Error!.Code);

        // 2. Wrong current password -> 400 AUTH_CURRENT_PASSWORD_INVALID (even if newPassword == wrong current password!)
        var wrongCurr = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest("WrongPass@999!", "WrongPass@999!"), CancellationToken.None);
        Assert.False(wrongCurr.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, wrongCurr.Status);
        Assert.Equal(ErrorCodes.AuthCurrentPasswordInvalid, wrongCurr.Error!.Code);

        // 3. Whitespace-only, too short, or too long newPassword -> 400 validation errors
        var wsNew = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest(currentPassword, "        "), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationRequired, wsNew.Error!.Code);

        var shortNew = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest(currentPassword, "Short1!"), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationMinLength, shortNew.Error!.Code);

        var longNew = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest(currentPassword, new string('X', 129)), CancellationToken.None);
        Assert.Equal(ErrorCodes.ValidationMaxLength, longNew.Error!.Code);

        // 4. Same new password as current -> 400 AUTH_NEW_PASSWORD_SAME_AS_CURRENT
        var samePass = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest(currentPassword, currentPassword), CancellationToken.None);
        Assert.False(samePass.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, samePass.Status);
        Assert.Equal(ErrorCodes.AuthNewPasswordSameAsCurrent, samePass.Error!.Code);

        // 5. Successful password change
        var ok = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest(currentPassword, newPassword), CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Equal(2, ok.Value!.RevokedRefreshTokenCount);

        // SecurityStamp rotated & cache invalidated
        Assert.NotEqual(oldStamp, user.SecurityStamp);
        Assert.False(await validator.IsSessionValidAsync(user.Id, oldStamp));
        Assert.True(await validator.IsSessionValidAsync(user.Id, user.SecurityStamp));

        // 100% active RefreshTokens revoked with RevokedReason == "PasswordChanged"
        var tokens = await db.RefreshTokens.Where(t => t.UserId == user.Id).ToListAsync();
        Assert.Equal(2, tokens.Count);
        Assert.All(tokens, t =>
        {
            Assert.NotNull(t.RevokedAt);
            Assert.Equal(RefreshTokenRevocationReasons.PasswordChanged, t.RevokedReason);
        });

        // Pre-existing unused PasswordResetToken was also invalidated
        var resetAttemptAfterChange = await sut.ResetPasswordAsync(
            new ResetPasswordRequest("carol@example.com", preChangeResetOtp, "HijackPass@999!"),
            CancellationToken.None);
        Assert.False(resetAttemptAfterChange.IsSuccess);
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, resetAttemptAfterChange.Error!.Code);

        // AuditLog AUTH_PASSWORD_CHANGED has zero leaked secrets
        var audit = await db.AuditLogs.SingleAsync(a => a.Action == "AUTH_PASSWORD_CHANGED");
        Assert.Equal(user.Id, audit.ActorUserId);
        Assert.DoesNotContain(currentPassword, audit.NewValueJson ?? string.Empty);
        Assert.DoesNotContain(newPassword, audit.NewValueJson ?? string.Empty);
        Assert.DoesNotContain(user.PasswordHash, audit.NewValueJson ?? string.Empty);

        // SignalR SessionRevoked emitted
        Assert.Single(notifier.Events);
        Assert.Equal(RealtimeCoupleEvents.SessionRevoked, notifier.Events[0].EventType);
        Assert.Equal([user.Id], notifier.Events[0].UserIds);

        // 6. Locked user cannot change password
        user.Lock("Security hold", Guid.NewGuid(), clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();
        var lockedChange = await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest(newPassword, "AnotherPass@789!"), CancellationToken.None);
        Assert.False(lockedChange.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Unauthorized, lockedChange.Status);
        Assert.Equal(ErrorCodes.AuthUserLocked, lockedChange.Error!.Code);
    }

    [Fact]
    public async Task AuthController_ChangePassword_UsesAuthenticatedUserIdAndReturns401WhenUnauthenticated()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var (service, _, _, _, hasher, _) = CreateSut(db, clock);

        var user = await SeedConfirmedUserAsync(db, hasher, "dave@example.com", "dave", "Dave", "DaveOldPass@123", now);

        var unauthController = new AuthController(service, new StubCurrentUserService { UserId = null });
        var unauthAction = await unauthController.ChangePassword(
            new ChangePasswordRequest("DaveOldPass@123", "DaveNewPass@456"),
            CancellationToken.None);

        var unauthorizedObj = Assert.IsType<UnauthorizedObjectResult>(unauthAction.Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauthorizedObj.StatusCode);
        var failEnvelope = Assert.IsType<ApiResponse<ChangePasswordResponse>>(unauthorizedObj.Value);
        Assert.False(failEnvelope.IsSuccess);
        Assert.Equal(ErrorCodes.AuthAccessTokenInvalid, failEnvelope.Errors.Single().Code);

        var authController = new AuthController(service, new StubCurrentUserService { UserId = user.Id });
        var okAction = await authController.ChangePassword(
            new ChangePasswordRequest("DaveOldPass@123", "DaveNewPass@456"),
            CancellationToken.None);

        var okObj = Assert.IsType<OkObjectResult>(okAction.Result);
        var okEnvelope = Assert.IsType<ApiResponse<ChangePasswordResponse>>(okObj.Value);
        Assert.True(okEnvelope.IsSuccess);
        Assert.True(hasher.VerifyPassword(user, user.PasswordHash, "DaveNewPass@456"));
    }
}
