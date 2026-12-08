using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA26_PasswordFlowsIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA26_PasswordFlowsIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record UserSession(
        Guid UserId,
        string Email,
        string UserName,
        string Password,
        string AccessToken,
        string RefreshToken);

    private sealed class SpyRealtimeCoupleNotifier : IRealtimeCoupleNotifier
    {
        private readonly IRealtimeCoupleNotifier? _inner;
        public ConcurrentQueue<(Guid[] UserIds, string EventType, object? Payload)> DispatchedEvents { get; } = new();

        public SpyRealtimeCoupleNotifier(IRealtimeCoupleNotifier? inner = null)
        {
            _inner = inner;
        }

        public async Task NotifyUsersAsync(
            IEnumerable<Guid> userIds,
            string eventType,
            object? payload = null,
            CancellationToken cancellationToken = default)
        {
            var targets = userIds.ToArray();
            DispatchedEvents.Enqueue((targets, eventType, payload));

            if (_inner is not null)
            {
                await _inner.NotifyUsersAsync(targets, eventType, payload, cancellationToken);
            }
        }
    }

    private sealed class ToggleableResetEmailSender : IEmailSender
    {
        private readonly TestEmailSender _inner = new();
        public bool FailPasswordResetDelivery { get; set; }

        public Task SendEmailVerificationCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
            => _inner.SendEmailVerificationCodeAsync(recipientEmail, displayName, code, expiresAt, cancellationToken);

        public Task SendPasswordResetCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            if (FailPasswordResetDelivery)
            {
                throw new InvalidOperationException("Simulated SMTP 503 failure during password reset.");
            }

            return _inner.SendPasswordResetCodeAsync(recipientEmail, displayName, code, expiresAt, cancellationToken);
        }

        public string? GetLastVerificationCode(string email) => _inner.GetLastVerificationCode(email);
        public string? GetLastPasswordResetCode(string email) => _inner.GetLastPasswordResetCode(email);
        public int GetPasswordResetCodeCount(string email) => _inner.GetPasswordResetCodeCount(email);
    }

    private sealed class PasswordTestWebApplicationFactory : CustomWebApplicationFactory
    {
        public SpyRealtimeCoupleNotifier RealtimeSpy { get; } = new();
        private readonly IEmailSender? _customEmailSender;

        public PasswordTestWebApplicationFactory(
            SqlServerDatabaseFixture dbFixture,
            IEmailSender? customEmailSender = null)
            : base(dbFixture)
        {
            _customEmailSender = customEmailSender;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            builder.ConfigureServices(services =>
            {
                var notifierDescriptors = services
                    .Where(d => d.ServiceType == typeof(IRealtimeCoupleNotifier))
                    .ToList();
                foreach (var descriptor in notifierDescriptors)
                {
                    services.Remove(descriptor);
                }
                services.AddSingleton<IRealtimeCoupleNotifier>(RealtimeSpy);

                if (_customEmailSender is not null)
                {
                    var emailDescriptors = services
                        .Where(d => d.ServiceType == typeof(IEmailSender))
                        .ToList();
                    foreach (var descriptor in emailDescriptors)
                    {
                        services.Remove(descriptor);
                    }
                    services.AddSingleton(_customEmailSender);
                }
            });
        }
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string accessToken, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    private static void AssertAuditLogHasCorrelationAndNoSecrets(
        AuditLog audit,
        params string[] forbiddenSecrets)
    {
        Assert.True(
            audit.CorrelationId.HasValue && audit.CorrelationId.Value != Guid.Empty,
            $"AuditLog '{audit.Action}' must carry a non-empty CorrelationId.");

        var oldJson = audit.OldValueJson ?? string.Empty;
        var newJson = audit.NewValueJson ?? string.Empty;

        foreach (var secret in forbiddenSecrets.Where(s => !string.IsNullOrEmpty(s)))
        {
            Assert.DoesNotContain(secret, oldJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, newJson, StringComparison.Ordinal);
        }
    }

    private static async Task<UserSession> RegisterAndVerifyUserAsync(
        HttpClient client,
        Func<string, string?> getVerificationCode,
        string prefix,
        string password = "InitialPassword@123!")
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{suffix}@example.com";
        var userName = $"{prefix}_{suffix}";

        var regResp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, userName, password, $"QA26 {prefix} {suffix}"));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var otp = getVerificationCode(email);
        Assert.False(string.IsNullOrWhiteSpace(otp));

        var verifyResp = await client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, otp!));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);

        var auth = (await verifyResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;
        return new UserSession(auth.User.Id, email, userName, password, auth.AccessToken, auth.RefreshToken);
    }

    [Fact]
    public async Task QA26_ForgotAndResetPassword_EndToEnd_RotatesStampRevokesAllRefreshTokensInvalidatesJwtEmitsSignalRAndRedactsAudits()
    {
        _fixture.AssertAvailable();

        using var factory = new PasswordTestWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterAndVerifyUserAsync(
            client,
            email => factory.EmailSender.GetLastVerificationCode(email),
            "qa26_reset");

        // Login from a 2nd device so user has 2 active RefreshTokens & 2 active JWT access tokens
        var secondLoginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(user.Email, user.Password));
        Assert.Equal(HttpStatusCode.OK, secondLoginResp.StatusCode);
        var secondAuth = (await secondLoginResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        string initialSecurityStamp;
        string oldPasswordHash;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var dbUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.UserId);
            initialSecurityStamp = dbUser.SecurityStamp;
            oldPasswordHash = dbUser.PasswordHash;
            var activeRtCount = await db.RefreshTokens.CountAsync(rt => rt.UserId == user.UserId && rt.RevokedAt == null);
            Assert.Equal(2, activeRtCount);
        }

        // 1. POST /api/auth/forgot-password (OTP #1), then advance past 60s cooldown and request OTP #2 to verify superseding (ADV-C1B1-10)
        var forgot1Resp = await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(user.Email));
        Assert.Equal(HttpStatusCode.OK, forgot1Resp.StatusCode);
        var supersededOtp = factory.EmailSender.GetLastPasswordResetCode(user.Email)!;

        factory.FakeTime.Advance(TimeSpan.FromSeconds(65));

        var forgotResp = await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(user.Email));
        Assert.Equal(HttpStatusCode.OK, forgotResp.StatusCode);
        var forgotPayload = await forgotResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetDispatchResponse>>();
        Assert.NotNull(forgotPayload?.Data);
        Assert.True(forgotPayload!.IsSuccess);
        Assert.Equal(15, forgotPayload.Data!.ExpiresInMinutes);
        Assert.Equal(60, forgotPayload.Data.ResendCooldownSeconds);

        var resetOtp = factory.EmailSender.GetLastPasswordResetCode(user.Email);
        Assert.NotNull(resetOtp);
        Assert.Equal(6, resetOtp!.Length);

        // Verify password boundary rejections on reset-password (ADV-C1B1-07 a/b/d)
        var wsReset = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(user.Email, resetOtp!, "        "));
        Assert.Equal(HttpStatusCode.BadRequest, wsReset.StatusCode);
        Assert.Equal(
            ErrorCodes.ValidationRequired,
            (await wsReset.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>())?.Errors.FirstOrDefault()?.Code);

        var shortReset = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(user.Email, resetOtp!, "Short1!"));
        Assert.Equal(HttpStatusCode.BadRequest, shortReset.StatusCode);
        Assert.Equal(
            ErrorCodes.ValidationMinLength,
            (await shortReset.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>())?.Errors.FirstOrDefault()?.Code);

        var longReset = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(user.Email, resetOtp!, new string('Z', 129)));
        Assert.Equal(HttpStatusCode.BadRequest, longReset.StatusCode);
        Assert.Equal(
            ErrorCodes.ValidationMaxLength,
            (await longReset.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>())?.Errors.FirstOrDefault()?.Code);

        // Superseded OTP #1 cannot be used once OTP #2 was issued
        if (supersededOtp != resetOtp)
        {
            var oldOtpResp = await client.PostAsJsonAsync(
                "/api/auth/reset-password",
                new ResetPasswordRequest(user.Email, supersededOtp, "SupersededAttempt@123!"));
            Assert.Equal(HttpStatusCode.BadRequest, oldOtpResp.StatusCode);
            Assert.Equal(
                ErrorCodes.AuthPasswordResetCodeInvalid,
                (await oldOtpResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>())?.Errors.FirstOrDefault()?.Code);
        }

        // Verify DB row in app.PasswordResetTokens has hashed code (never plaintext) and AuditLog has CorrelationId & no raw OTP (ADV-C1B1-09)
        string activeTokenCodeHash;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var tokenRows = await db.PasswordResetTokens.AsNoTracking()
                .Where(t => t.UserId == user.UserId)
                .OrderBy(t => t.CreatedAt)
                .ToListAsync();
            Assert.Equal(2, tokenRows.Count);
            Assert.NotNull(tokenRows[0].UsedAt); // OTP #1 marked invalidated
            var activeTokenRow = tokenRows[1];
            activeTokenCodeHash = activeTokenRow.CodeHash;
            Assert.NotEqual(resetOtp, activeTokenRow.CodeHash);
            Assert.Null(activeTokenRow.UsedAt);

            var reqAudits = await db.AuditLogs.AsNoTracking()
                .Where(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_RESET_REQUESTED")
                .ToListAsync();
            Assert.Equal(2, reqAudits.Count);
            foreach (var reqAudit in reqAudits)
            {
                AssertAuditLogHasCorrelationAndNoSecrets(
                    reqAudit,
                    user.Password,
                    oldPasswordHash,
                    supersededOtp,
                    resetOtp!,
                    tokenRows[0].CodeHash,
                    activeTokenRow.CodeHash);
            }
        }

        // 2. POST /api/auth/reset-password
        const string newPassword = "NewSecurePassword@2026!";
        var resetResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(user.Email, resetOtp!, newPassword));
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
        var resetBody = await resetResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
        Assert.True(resetBody?.IsSuccess);

        // 3. Replaying same OTP must fail with AUTH_PASSWORD_RESET_CODE_INVALID (ADV-C1B1-05)
        var replayResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(user.Email, resetOtp!, "ReplayAttemptPass@999!"));
        Assert.Equal(HttpStatusCode.BadRequest, replayResp.StatusCode);
        var replayBody = await replayResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, replayBody?.Errors.FirstOrDefault()?.Code);

        // 4. Verify SQL Server state: UsedAt marked, SecurityStamp rotated, 100% RefreshTokens revoked with PasswordReset, redacted AuditLog (ADV-C1B1-06 & ADV-C1B1-09)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var updatedUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.UserId);
            Assert.NotEqual(initialSecurityStamp, updatedUser.SecurityStamp);

            var tokenRows = await db.PasswordResetTokens.AsNoTracking().Where(t => t.UserId == user.UserId).ToListAsync();
            Assert.All(tokenRows, t => Assert.NotNull(t.UsedAt));

            var refreshTokens = await db.RefreshTokens.AsNoTracking().Where(rt => rt.UserId == user.UserId).ToListAsync();
            Assert.Equal(2, refreshTokens.Count);
            Assert.All(refreshTokens, rt =>
            {
                Assert.NotNull(rt.RevokedAt);
                Assert.Equal(RefreshTokenRevocationReasons.PasswordReset, rt.RevokedReason);
            });

            var compAudit = await db.AuditLogs.AsNoTracking()
                .SingleAsync(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_RESET_COMPLETED");
            AssertAuditLogHasCorrelationAndNoSecrets(
                compAudit,
                user.Password,
                newPassword,
                oldPasswordHash,
                updatedUser.PasswordHash,
                resetOtp!,
                activeTokenCodeHash);
        }

        // 5. Verify SignalR SessionRevoked push (ADV-C1B1-06)
        Assert.Contains(
            factory.RealtimeSpy.DispatchedEvents,
            ev => ev.EventType == RealtimeCoupleEvents.SessionRevoked && ev.UserIds.Contains(user.UserId));

        // 6. Both old JWT access tokens (REST & SignalR negotiate) fail with 401, and both revoked RefreshTokens fail with exact 409 AUTH_REFRESH_TOKEN_REUSED (ADV-C1B1-06)
        foreach (var staleAccessToken in new[] { user.AccessToken, secondAuth.AccessToken })
        {
            using var meReq = Authed(HttpMethod.Get, "/api/me", staleAccessToken);
            var meResp = await client.SendAsync(meReq);
            Assert.Equal(HttpStatusCode.Unauthorized, meResp.StatusCode);

            using var hubReq = new HttpRequestMessage(
                HttpMethod.Post,
                $"/hubs/couple-sync/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(staleAccessToken)}");
            var hubResp = await client.SendAsync(hubReq);
            Assert.Equal(HttpStatusCode.Unauthorized, hubResp.StatusCode);
        }

        foreach (var staleRefreshToken in new[] { user.RefreshToken, secondAuth.RefreshToken })
        {
            var rfResp = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(staleRefreshToken));
            Assert.Equal(HttpStatusCode.Conflict, rfResp.StatusCode);
            var rfBody = await rfResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
            Assert.Equal(ErrorCodes.AuthRefreshTokenReused, rfBody?.Errors.FirstOrDefault()?.Code);
        }

        // 7. Old password cannot login; new password logs in cleanly
        var oldLoginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, user.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, oldLoginResp.StatusCode);

        var newLoginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, newPassword));
        Assert.Equal(HttpStatusCode.OK, newLoginResp.StatusCode);
    }

    [Fact]
    public async Task QA26_ForgotPassword_AntiEnumeration_SequentialCooldown_SmtpRollbackOldOtpStillValid_Expiry_AndMaxFailedAttempts()
    {
        _fixture.AssertAvailable();

        var toggleEmail = new ToggleableResetEmailSender();
        using var factory = new PasswordTestWebApplicationFactory(_fixture, toggleEmail);
        using var client = factory.CreateClient();

        var activeUser = await RegisterAndVerifyUserAsync(
            client,
            email => toggleEmail.GetLastVerificationCode(email),
            "qa26_active");

        var smtpRecoveryUser = await RegisterAndVerifyUserAsync(
            client,
            email => toggleEmail.GetLastVerificationCode(email),
            "qa26_smtp503");

        var lockedUser = await RegisterAndVerifyUserAsync(
            client,
            email => toggleEmail.GetLastVerificationCode(email),
            "qa26_locked");

        var deletedUser = await RegisterAndVerifyUserAsync(
            client,
            email => toggleEmail.GetLastVerificationCode(email),
            "qa26_deleted");

        // Create an unconfirmed registration in PendingRegistrations
        var pendingRegEmail = $"qa26_pending_{Guid.NewGuid():N}@example.com";
        var regPending = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(pendingRegEmail, $"pend_{Guid.NewGuid().ToString("N")[..8]}", "ValidPass@123!", "Pending Reg"));
        Assert.Equal(HttpStatusCode.Created, regPending.StatusCode);

        // Lock, soft-delete, AND seed a direct app.Users row with EmailConfirmed == false (ADV-C1B1-01)
        var unconfirmedDbUserEmail = $"qa26_dbunconf_{Guid.NewGuid():N}@example.com";
        Guid unconfirmedDbUserId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var now = factory.FakeTime.GetUtcNow().UtcDateTime;

            var lUser = await db.Users.SingleAsync(u => u.Id == lockedUser.UserId);
            lUser.Lock("QA26 lock test", activeUser.UserId, now);

            var dUser = await db.Users.SingleAsync(u => u.Id == deletedUser.UserId);
            dUser.SoftDeleteByAdmin("QA26 delete test", activeUser.UserId, now);

            var unconfirmedDbUser = User.Create(
                unconfirmedDbUserEmail,
                unconfirmedDbUserEmail.ToUpperInvariant(),
                $"dbunconf_{Guid.NewGuid().ToString("N")[..8]}",
                $"DBUNCONF_{Guid.NewGuid().ToString("N")[..8]}".ToUpperInvariant(),
                "legacy_hash",
                now);
            unconfirmedDbUserId = unconfirmedDbUser.Id;
            db.Users.Add(unconfirmedDbUser);

            await db.SaveChangesAsync();
        }

        // 1. ADV-C1B1-02: Fire 5 consecutive sequential forgot-password requests within 10s (2s step) for activeUser
        var sequentialResponses = new List<PasswordResetDispatchResponse>();
        for (var i = 0; i < 5; i++)
        {
            if (i > 0)
            {
                factory.FakeTime.Advance(TimeSpan.FromSeconds(2));
            }

            var seqResp = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(activeUser.Email));
            Assert.Equal(HttpStatusCode.OK, seqResp.StatusCode);
            var seqBody = await seqResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetDispatchResponse>>();
            Assert.True(seqBody?.IsSuccess);
            Assert.NotNull(seqBody!.Data);
            sequentialResponses.Add(seqBody.Data!);
        }

        var baselineData = sequentialResponses[0];
        Assert.All(sequentialResponses, item =>
        {
            Assert.Equal(baselineData.Message, item.Message);
            Assert.Equal(15, item.ExpiresInMinutes);
            Assert.Equal(60, item.ResendCooldownSeconds);
        });
        Assert.Equal(1, toggleEmail.GetPasswordResetCodeCount(activeUser.Email));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            Assert.Equal(1, await db.PasswordResetTokens.CountAsync(t => t.UserId == activeUser.UserId));
        }

        // 2. ADV-C1B1-01: Anti-Enumeration across all 5 negative email states + direct SQL Server 0-row assertion
        var unknownEmail = $"qa26_ghost_{Guid.NewGuid():N}@example.com";
        var respUnknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(unknownEmail));
        var respPendingReg = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(pendingRegEmail));
        var respDbUnconfirmed = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(unconfirmedDbUserEmail));
        var respLocked = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(lockedUser.Email));
        var respDeleted = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(deletedUser.Email));

        foreach (var resp in new[] { respUnknown, respPendingReg, respDbUnconfirmed, respLocked, respDeleted })
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetDispatchResponse>>();
            Assert.True(body?.IsSuccess);
            Assert.Equal(baselineData.Message, body!.Data!.Message);
            Assert.Equal(baselineData.ExpiresInMinutes, body.Data.ExpiresInMinutes);
            Assert.Equal(baselineData.ResendCooldownSeconds, body.Data.ResendCooldownSeconds);
        }

        Assert.Equal(0, toggleEmail.GetPasswordResetCodeCount(unknownEmail));
        Assert.Equal(0, toggleEmail.GetPasswordResetCodeCount(pendingRegEmail));
        Assert.Equal(0, toggleEmail.GetPasswordResetCodeCount(unconfirmedDbUserEmail));
        Assert.Equal(0, toggleEmail.GetPasswordResetCodeCount(lockedUser.Email));
        Assert.Equal(0, toggleEmail.GetPasswordResetCodeCount(deletedUser.Email));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var negativeEmailsNormalized = new[]
            {
                unknownEmail.ToUpperInvariant(),
                pendingRegEmail.ToUpperInvariant(),
                unconfirmedDbUserEmail.ToUpperInvariant(),
                lockedUser.Email.ToUpperInvariant(),
                deletedUser.Email.ToUpperInvariant()
            };
            var negativeUserIds = new[] { lockedUser.UserId, deletedUser.UserId, unconfirmedDbUserId };

            var negativeTokenRowCount = await db.PasswordResetTokens.CountAsync(t =>
                negativeEmailsNormalized.Contains(t.NormalizedEmail) || negativeUserIds.Contains(t.UserId));
            Assert.Equal(0, negativeTokenRowCount);
        }

        // 3. ADV-C1B1-08: Request OTP for smtpRecoveryUser, advance past 60s cooldown (still < 15m expiry),
        //    simulate SMTP 503 failure, and PROVE the original OTP still resets the password with 200 OK!
        var smtpUserForgot1 = await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(smtpRecoveryUser.Email));
        Assert.Equal(HttpStatusCode.OK, smtpUserForgot1.StatusCode);
        var preOutageOtp = toggleEmail.GetLastPasswordResetCode(smtpRecoveryUser.Email)!;

        factory.FakeTime.Advance(TimeSpan.FromSeconds(65));
        toggleEmail.FailPasswordResetDelivery = true;

        var smtpFailResp = await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(smtpRecoveryUser.Email));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, smtpFailResp.StatusCode);
        var smtpFailBody = await smtpFailResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetDispatchResponse>>();
        Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, smtpFailBody?.Errors.FirstOrDefault()?.Code);

        toggleEmail.FailPasswordResetDelivery = false;
        const string recoveredPassword = "RecoveredAfterSmtp503@2026!";
        var resetWithPreservedOtpResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(smtpRecoveryUser.Email, preOutageOtp, recoveredPassword));
        Assert.Equal(HttpStatusCode.OK, resetWithPreservedOtpResp.StatusCode);

        var recoveredLoginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(smtpRecoveryUser.Email, recoveredPassword));
        Assert.Equal(HttpStatusCode.OK, recoveredLoginResp.StatusCode);

        // 4. ADV-C1B1-04: Advance past 15-minute expiry for activeUser's OTP #1 -> returns AUTH_PASSWORD_RESET_CODE_EXPIRED
        var activeOtp1 = toggleEmail.GetLastPasswordResetCode(activeUser.Email)!;
        factory.FakeTime.Advance(TimeSpan.FromMinutes(15));

        var expiredResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(activeUser.Email, activeOtp1, "AfterExpiryPass@123!"));
        Assert.Equal(HttpStatusCode.BadRequest, expiredResp.StatusCode);
        var expiredBody = await expiredResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
        Assert.Equal(ErrorCodes.AuthPasswordResetCodeExpired, expiredBody?.Errors.FirstOrDefault()?.Code);

        // 5. ADV-C1B1-03: Request OTP #2 for activeUser, exhaust MaxFailedAttempts (5) -> locks out OTP #2 even with right code on attempt #6
        var forgot2 = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(activeUser.Email));
        Assert.Equal(HttpStatusCode.OK, forgot2.StatusCode);
        var otp2 = toggleEmail.GetLastPasswordResetCode(activeUser.Email)!;
        var wrongOtp = otp2 == "111111" ? "222222" : "111111";

        for (var i = 1; i <= 4; i++)
        {
            var wrongResp = await client.PostAsJsonAsync(
                "/api/auth/reset-password",
                new ResetPasswordRequest(activeUser.Email, wrongOtp, "AttemptPass@123!"));
            Assert.Equal(HttpStatusCode.BadRequest, wrongResp.StatusCode);
            var wrongBody = await wrongResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
            Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, wrongBody?.Errors.FirstOrDefault()?.Code);
        }

        var fifthResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(activeUser.Email, wrongOtp, "AttemptPass@123!"));
        Assert.Equal(HttpStatusCode.BadRequest, fifthResp.StatusCode);
        var fifthBody = await fifthResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
        Assert.Equal(ErrorCodes.AuthPasswordResetTooManyAttempts, fifthBody?.Errors.FirstOrDefault()?.Code);

        var sixthRightCodeResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(activeUser.Email, otp2, "AttemptPass@123!"));
        Assert.Equal(HttpStatusCode.BadRequest, sixthRightCodeResp.StatusCode);
        var sixthBody = await sixthRightCodeResp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
        Assert.Equal(ErrorCodes.AuthPasswordResetTooManyAttempts, sixthBody?.Errors.FirstOrDefault()?.Code);
    }

    [Fact]
    public async Task QA26_ChangePassword_EnforcesAuthBolaAndPasswordBoundaries_SupportsUnicodeSqlPayload_RevokesSessionsAndRedactsAudit()
    {
        _fixture.AssertAvailable();

        using var factory = new PasswordTestWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterAndVerifyUserAsync(
            client,
            email => factory.EmailSender.GetLastVerificationCode(email),
            "qa26_change");

        var victimUser = await RegisterAndVerifyUserAsync(
            client,
            email => factory.EmailSender.GetLastVerificationCode(email),
            "qa26_victim");

        var attackerUser = await RegisterAndVerifyUserAsync(
            client,
            email => factory.EmailSender.GetLastVerificationCode(email),
            "qa26_attacker");

        // Open 2 additional device sessions for user -> 3 active RefreshTokens total
        var login2 = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, user.Password));
        var login3 = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, user.Password));
        Assert.Equal(HttpStatusCode.OK, login2.StatusCode);
        Assert.Equal(HttpStatusCode.OK, login3.StatusCode);
        var auth2 = (await login2.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;
        var auth3 = (await login3.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        string oldPasswordHash;
        string victimOriginalHash;
        string victimOriginalStamp;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            oldPasswordHash = (await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.UserId)).PasswordHash;
            var victimDb = await db.Users.AsNoTracking().SingleAsync(u => u.Id == victimUser.UserId);
            victimOriginalHash = victimDb.PasswordHash;
            victimOriginalStamp = victimDb.SecurityStamp;
        }

        // 1. ADV-C1B1-10: Anonymous request rejected with 401; tampered body userId cannot modify victim's account (BOLA)
        var anonResp = await client.PostAsJsonAsync(
            "/api/auth/change-password",
            new ChangePasswordRequest(user.Password, "NewValidPass@123!"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        using (var bolaReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password"))
        {
            bolaReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", attackerUser.AccessToken);
            bolaReq.Content = new StringContent(
                $$"""{"userId":"{{victimUser.UserId}}","currentPassword":"{{attackerUser.Password}}","newPassword":"AttackerChanged@123!"}""",
                Encoding.UTF8,
                "application/json");
            var bolaResp = await client.SendAsync(bolaReq);
            Assert.Equal(HttpStatusCode.OK, bolaResp.StatusCode);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var victimAfter = await db.Users.AsNoTracking().SingleAsync(u => u.Id == victimUser.UserId);
            Assert.Equal(victimOriginalHash, victimAfter.PasswordHash);
            Assert.Equal(victimOriginalStamp, victimAfter.SecurityStamp);
        }

        // 2. Wrong CurrentPassword -> 400 AUTH_CURRENT_PASSWORD_INVALID
        using (var wrongCurrReq = Authed(
            HttpMethod.Post,
            "/api/auth/change-password",
            user.AccessToken,
            new ChangePasswordRequest("WrongCurrent@999!", "NewValidPass@123!")))
        {
            var resp = await client.SendAsync(wrongCurrReq);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<ChangePasswordResponse>>();
            Assert.Equal(ErrorCodes.AuthCurrentPasswordInvalid, body?.Errors.FirstOrDefault()?.Code);
        }

        // 3. ADV-C1B1-07 (a): Whitespace-only NewPassword -> 400 VALIDATION_REQUIRED
        using (var wsReq = Authed(
            HttpMethod.Post,
            "/api/auth/change-password",
            user.AccessToken,
            new ChangePasswordRequest(user.Password, "        ")))
        {
            var resp = await client.SendAsync(wsReq);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<ChangePasswordResponse>>();
            Assert.Equal(ErrorCodes.ValidationRequired, body?.Errors.FirstOrDefault()?.Code);
        }

        // 4. ADV-C1B1-07 (b): Shorter than 8 chars NewPassword -> 400 VALIDATION_MIN_LENGTH
        using (var shortReq = Authed(
            HttpMethod.Post,
            "/api/auth/change-password",
            user.AccessToken,
            new ChangePasswordRequest(user.Password, "Short1!")))
        {
            var resp = await client.SendAsync(shortReq);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<ChangePasswordResponse>>();
            Assert.Equal(ErrorCodes.ValidationMinLength, body?.Errors.FirstOrDefault()?.Code);
        }

        // 5. ADV-C1B1-07 (c): Same NewPassword as CurrentPassword -> 400 AUTH_NEW_PASSWORD_SAME_AS_CURRENT
        using (var samePassReq = Authed(
            HttpMethod.Post,
            "/api/auth/change-password",
            user.AccessToken,
            new ChangePasswordRequest(user.Password, user.Password)))
        {
            var resp = await client.SendAsync(samePassReq);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<ChangePasswordResponse>>();
            Assert.Equal(ErrorCodes.AuthNewPasswordSameAsCurrent, body?.Errors.FirstOrDefault()?.Code);
        }

        // 6. ADV-C1B1-07 (d): Longer than 128 chars NewPassword -> 400 VALIDATION_MAX_LENGTH
        using (var longReq = Authed(
            HttpMethod.Post,
            "/api/auth/change-password",
            user.AccessToken,
            new ChangePasswordRequest(user.Password, new string('X', 129))))
        {
            var resp = await client.SendAsync(longReq);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<ChangePasswordResponse>>();
            Assert.Equal(ErrorCodes.ValidationMaxLength, body?.Errors.FirstOrDefault()?.Code);
        }

        // 7. ADV-C1B1-07 (e): Valid password with Vietnamese Unicode, emoji & SQL injection payload -> 200 OK & relogin 200 OK
        const string changedUnicodeSqlPayloadPassword = "ÁnhTrăng💖' OR 1=1--2026!";
        using (var okReq = Authed(
            HttpMethod.Post,
            "/api/auth/change-password",
            user.AccessToken,
            new ChangePasswordRequest(user.Password, changedUnicodeSqlPayloadPassword)))
        {
            var resp = await client.SendAsync(okReq);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<ChangePasswordResponse>>();
            Assert.True(body?.IsSuccess);
            Assert.Equal(3, body!.Data!.RevokedRefreshTokenCount);
        }

        // Verify SQL Server state: RefreshTokens revoked with PasswordChanged & AuditLog has CorrelationId + zero secrets (ADV-C1B1-06 & ADV-C1B1-09)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var updatedUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.UserId);

            var rts = await db.RefreshTokens.AsNoTracking().Where(rt => rt.UserId == user.UserId).ToListAsync();
            Assert.Equal(3, rts.Count);
            Assert.All(rts, rt =>
            {
                Assert.NotNull(rt.RevokedAt);
                Assert.Equal(RefreshTokenRevocationReasons.PasswordChanged, rt.RevokedReason);
            });

            var audit = await db.AuditLogs.AsNoTracking()
                .SingleAsync(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_CHANGED");
            AssertAuditLogHasCorrelationAndNoSecrets(
                audit,
                user.Password,
                changedUnicodeSqlPayloadPassword,
                oldPasswordHash,
                updatedUser.PasswordHash);
        }

        Assert.Contains(
            factory.RealtimeSpy.DispatchedEvents,
            ev => ev.EventType == RealtimeCoupleEvents.SessionRevoked && ev.UserIds.Contains(user.UserId));

        // Caller's old JWT and other devices' JWTs fail with 401; all 3 revoked RefreshTokens fail with exact 409 AUTH_REFRESH_TOKEN_REUSED (ADV-C1B1-06)
        using (var staleMe1 = Authed(HttpMethod.Get, "/api/me", user.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(staleMe1)).StatusCode);
        }
        using (var staleMe2 = Authed(HttpMethod.Get, "/api/me", auth2.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(staleMe2)).StatusCode);
        }

        foreach (var staleRefreshToken in new[] { user.RefreshToken, auth2.RefreshToken, auth3.RefreshToken })
        {
            var staleRefresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(staleRefreshToken));
            Assert.Equal(HttpStatusCode.Conflict, staleRefresh.StatusCode);
            var staleRefreshBody = await staleRefresh.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
            Assert.Equal(ErrorCodes.AuthRefreshTokenReused, staleRefreshBody?.Errors.FirstOrDefault()?.Code);
        }

        // Relogin with Unicode + emoji + SQL payload password succeeds cleanly with 200 OK
        var relogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, changedUnicodeSqlPayloadPassword));
        Assert.Equal(HttpStatusCode.OK, relogin.StatusCode);
    }

    [Fact]
    public async Task QA26_Concurrency_BarrierRaces_ForgotPasswordCooldownAndSingleUseResetOtp_OnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new PasswordTestWebApplicationFactory(_fixture);
        using var setupClient = factory.CreateClient();

        var user = await RegisterAndVerifyUserAsync(
            setupClient,
            email => factory.EmailSender.GetLastVerificationCode(email),
            "qa26_race");

        // --- RACE A: 6 simultaneous POST /api/auth/forgot-password requests ---
        const int parallelForgotWorkers = 6;
        var forgotReadyCount = 0;
        var forgotStartGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var forgotClients = Enumerable.Range(0, parallelForgotWorkers).Select(_ => factory.CreateClient()).ToArray();
        try
        {
            var forgotTasks = forgotClients.Select(async workerClient =>
            {
                if (Interlocked.Increment(ref forgotReadyCount) == parallelForgotWorkers)
                {
                    forgotStartGate.TrySetResult();
                }

                await forgotStartGate.Task;
                return await workerClient.PostAsJsonAsync(
                    "/api/auth/forgot-password",
                    new ForgotPasswordRequest(user.Email));
            }).ToArray();

            var forgotResponses = await Task.WhenAll(forgotTasks);

            // Every request returns 200 OK (no 500s, no cooldown leak), and sp_getapplock ensured ONLY 1 email & 1 token row were created!
            Assert.All(forgotResponses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Equal(1, factory.EmailSender.GetPasswordResetCodeCount(user.Email));

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
                Assert.Equal(1, await db.PasswordResetTokens.CountAsync(t => t.UserId == user.UserId));
            }

            // --- RACE B (ADV-C1B1-05): 6 simultaneous POST /api/auth/reset-password requests with the SAME valid OTP ---
            var otp = factory.EmailSender.GetLastPasswordResetCode(user.Email)!;
            const int parallelResetWorkers = 6;
            var resetReadyCount = 0;
            var resetStartGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var resetTasks = forgotClients.Select(async (workerClient, index) =>
            {
                var candidatePassword = $"RaceWinnerPass_{index}@2026!";
                if (Interlocked.Increment(ref resetReadyCount) == parallelResetWorkers)
                {
                    resetStartGate.TrySetResult();
                }

                await resetStartGate.Task;
                var resp = await workerClient.PostAsJsonAsync(
                    "/api/auth/reset-password",
                    new ResetPasswordRequest(user.Email, otp, candidatePassword));
                var body = await resp.Content.ReadFromJsonAsync<ApiResponse<PasswordResetResponse>>();
                return (Index: index, CandidatePassword: candidatePassword, Status: resp.StatusCode, Body: body);
            }).ToArray();

            var resetResults = await Task.WhenAll(resetTasks);

            var winners = resetResults.Where(r => r.Status == HttpStatusCode.OK).ToArray();
            var losers = resetResults.Where(r => r.Status != HttpStatusCode.OK).ToArray();

            // Exactly 1 winner (200 OK) and 5 deterministic losers (400 AUTH_PASSWORD_RESET_CODE_INVALID), 0 HTTP 500s
            Assert.Single(winners);
            Assert.Equal(parallelResetWorkers - 1, losers.Length);
            Assert.All(losers, loser =>
            {
                Assert.Equal(HttpStatusCode.BadRequest, loser.Status);
                Assert.Equal(ErrorCodes.AuthPasswordResetCodeInvalid, loser.Body?.Errors.FirstOrDefault()?.Code);
            });

            // Only the single winner's password authenticates
            var winLogin = await setupClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(user.Email, winners[0].CandidatePassword));
            Assert.Equal(HttpStatusCode.OK, winLogin.StatusCode);

            foreach (var loser in losers)
            {
                var loseLogin = await setupClient.PostAsJsonAsync(
                    "/api/auth/login",
                    new LoginRequest(user.Email, loser.CandidatePassword));
                Assert.Equal(HttpStatusCode.Unauthorized, loseLogin.StatusCode);
            }

            // Exactly 1 AUTH_PASSWORD_RESET_COMPLETED audit log with non-empty CorrelationId and 1 SessionRevoked notification
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
                var completedAudit = await db.AuditLogs.AsNoTracking()
                    .SingleAsync(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_RESET_COMPLETED");
                AssertAuditLogHasCorrelationAndNoSecrets(
                    completedAudit,
                    user.Password,
                    winners[0].CandidatePassword,
                    otp);
            }

            var sessionRevokedPushes = factory.RealtimeSpy.DispatchedEvents
                .Count(ev => ev.EventType == RealtimeCoupleEvents.SessionRevoked && ev.UserIds.Contains(user.UserId));
            Assert.Equal(1, sessionRevokedPushes);
        }
        finally
        {
            foreach (var c in forgotClients)
            {
                c.Dispose();
            }
        }
    }
}
