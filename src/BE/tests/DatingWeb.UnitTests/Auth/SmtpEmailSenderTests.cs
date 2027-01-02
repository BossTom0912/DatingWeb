using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Auth;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Persistence;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;

namespace DatingWeb.UnitTests.Auth;

public class SmtpEmailSenderTests
{
    [Theory]
    [InlineData(null, "[redacted]")]
    [InlineData("", "[redacted]")]
    [InlineData("   ", "[redacted]")]
    [InlineData("not-an-email", "***")]
    [InlineData("@example.com", "***")]
    [InlineData("user@", "***")]
    [InlineData("a@b@example.com", "***")]
    [InlineData("a@example.com", "***@example.com")]
    [InlineData("ab@example.com", "a***@example.com")]
    [InlineData("user@example.com", "u***@example.com")]
    [InlineData("  Alice.Smith+otp@Sub.Domain.Org  ", "A***@Sub.Domain.Org")]
    public void MaskEmail_HandlesStandardAndEdgeCasesWithoutExposingRawEmail(string? rawEmail, string expectedMasked)
    {
        var masked = SmtpEmailSender.MaskEmail(rawEmail);

        Assert.Equal(expectedMasked, masked);

        if (!string.IsNullOrWhiteSpace(rawEmail) && rawEmail.Contains('@'))
        {
            Assert.DoesNotContain(rawEmail.Trim(), masked, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void EmailVerificationOptions_SmtpTimeoutSeconds_DefaultsTo15_AndClampsBounds()
    {
        var defaults = new EmailVerificationOptions();

        Assert.Equal(15, defaults.SmtpTimeoutSeconds);
        Assert.Equal(15, EmailVerificationOptions.DefaultSmtpTimeoutSeconds);
        Assert.Equal(1, EmailVerificationOptions.MinSmtpTimeoutSeconds);
        Assert.Equal(120, EmailVerificationOptions.MaxSmtpTimeoutSeconds);
        Assert.Equal(587, defaults.SmtpPort);
        Assert.True(defaults.UseSsl);

        Assert.Equal(15, SmtpEmailSender.ResolveTimeoutSeconds(0));
        Assert.Equal(15, SmtpEmailSender.ResolveTimeoutSeconds(-10));
        Assert.Equal(1, SmtpEmailSender.ResolveTimeoutSeconds(1));
        Assert.Equal(45, SmtpEmailSender.ResolveTimeoutSeconds(45));
        Assert.Equal(120, SmtpEmailSender.ResolveTimeoutSeconds(120));
        Assert.Equal(120, SmtpEmailSender.ResolveTimeoutSeconds(121));
        Assert.Equal(120, SmtpEmailSender.ResolveTimeoutSeconds(15000));
        Assert.Equal(120, SmtpEmailSender.ResolveTimeoutSeconds(int.MaxValue));
    }

    [Fact]
    public void EmailVerificationOptions_StartupValidation_AllowsDefaultsWithEmptySmtpCredentials()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=DatingWebOptionsTest;Trusted_Connection=True;",
                ["EmailVerification:SmtpHost"] = string.Empty,
                ["EmailVerification:SmtpUserName"] = string.Empty,
                ["EmailVerification:SmtpPassword"] = string.Empty,
                ["EmailVerification:SenderEmail"] = string.Empty
            })
            .Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<EmailVerificationOptions>>().Value;
        Assert.Equal(587, options.SmtpPort);
        Assert.Equal(15, options.SmtpTimeoutSeconds);
        Assert.Equal(6, options.CodeLength);
    }

    [Theory]
    [InlineData("EmailVerification:SmtpPort", "0")]
    [InlineData("EmailVerification:SmtpPort", "65536")]
    [InlineData("EmailVerification:SmtpTimeoutSeconds", "0")]
    [InlineData("EmailVerification:SmtpTimeoutSeconds", "121")]
    [InlineData("EmailVerification:CodeLength", "3")]
    [InlineData("EmailVerification:CodeLength", "9")]
    [InlineData("EmailVerification:CodeExpiryMinutes", "0")]
    [InlineData("EmailVerification:ResendCooldownSeconds", "0")]
    [InlineData("EmailVerification:MaxFailedAttempts", "0")]
    public void EmailVerificationOptions_StartupValidation_RejectsInvalidSettings(string settingKey, string invalidValue)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=DatingWebOptionsTest;Trusted_Connection=True;",
                [settingKey] = invalidValue
            })
            .Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<EmailVerificationOptions>>().Value);
    }

    [Theory]
    [InlineData(587, true, SecureSocketOptions.StartTls)]
    [InlineData(465, true, SecureSocketOptions.SslOnConnect)]
    [InlineData(2525, true, SecureSocketOptions.StartTls)]
    [InlineData(587, false, SecureSocketOptions.None)]
    [InlineData(465, false, SecureSocketOptions.None)]
    public void ResolveSecureSocketOptions_SupportsStartTlsImplicitSslAndPlaintext(
        int port,
        bool useSsl,
        SecureSocketOptions expected)
    {
        var resolved = SmtpEmailSender.ResolveSecureSocketOptions(port, useSsl);

        Assert.Equal(expected, resolved);
    }

    [Theory]
    [InlineData("", "mailer", "secret", "noreply@test.local")]
    [InlineData("smtp.test.local", "", "secret", "noreply@test.local")]
    [InlineData("smtp.test.local", "mailer", "", "noreply@test.local")]
    [InlineData("smtp.test.local", "mailer", "secret", "")]
    public async Task SendMethods_WithIncompleteSmtpSettings_ThrowInvalidOperationException(
        string host,
        string userName,
        string password,
        string senderEmail)
    {
        var logger = new CapturingLogger<SmtpEmailSender>();
        var sender = new SmtpEmailSender(
            Options.Create(new EmailVerificationOptions
            {
                SmtpHost = host,
                SmtpUserName = userName,
                SmtpPassword = password,
                SenderEmail = senderEmail
            }),
            logger);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendEmailVerificationCodeAsync(
                "user@example.com",
                "Alice",
                "123456",
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendPasswordResetCodeAsync(
                "user@example.com",
                "Alice",
                "654321",
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));
    }

    [Fact]
    public async Task SendEmailVerificationCodeAsync_DeliversUtf8MimeMessageViaMailKit_AndStripsPasswordWhitespace()
    {
        await using var server = new FakeSmtpServer(FakeSmtpBehavior.AcceptAll);
        var logger = new CapturingLogger<SmtpEmailSender>();
        var sender = CreateSender(
            server.Port,
            logger,
            smtpPassword: "abcd efgh ijkl mnop",
            timeoutSeconds: 10);

        await sender.SendEmailVerificationCodeAsync(
            "recipient.user@example.com",
            "Nguyễn Văn A",
            "482910",
            new DateTime(2027, 1, 2, 15, 30, 0, DateTimeKind.Utc),
            CancellationToken.None);

        Assert.Equal("abcd efgh ijkl mnop".Replace(" ", string.Empty, StringComparison.Ordinal), server.LastAuthenticatedPassword);
        Assert.Contains(server.Commands, cmd => cmd.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(server.Commands, cmd => cmd.Contains("recipient.user@example.com", StringComparison.OrdinalIgnoreCase));

        using var mimeStream = new MemoryStream(Encoding.UTF8.GetBytes(server.LastMessageData));
        using var parsedMessage = MimeMessage.Load(mimeStream);
        Assert.Equal("Mã xác nhận tài khoản Aura of Intimacy", parsedMessage.Subject);
        Assert.Contains("482910", parsedMessage.TextBody, StringComparison.Ordinal);
        Assert.Contains("15:30 UTC", parsedMessage.TextBody, StringComparison.Ordinal);
        Assert.Contains("Nguyễn Văn A", parsedMessage.TextBody, StringComparison.Ordinal);
        Assert.Contains("Aura of Intimacy", parsedMessage.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendPasswordResetCodeAsync_DeliversUtf8MimeMessageViaMailKit()
    {
        await using var server = new FakeSmtpServer(FakeSmtpBehavior.AcceptAll);
        var logger = new CapturingLogger<SmtpEmailSender>();
        var sender = CreateSender(server.Port, logger, timeoutSeconds: 10);

        await sender.SendPasswordResetCodeAsync(
            "reset.user@example.com",
            "Bob",
            "918273",
            new DateTime(2027, 1, 2, 18, 45, 30, DateTimeKind.Utc),
            CancellationToken.None);

        Assert.Contains(server.Commands, cmd => cmd.Contains("reset.user@example.com", StringComparison.OrdinalIgnoreCase));

        using var mimeStream = new MemoryStream(Encoding.UTF8.GetBytes(server.LastMessageData));
        using var parsedMessage = MimeMessage.Load(mimeStream);
        Assert.Equal("Mã đặt lại mật khẩu Aura of Intimacy", parsedMessage.Subject);
        Assert.Contains("918273", parsedMessage.TextBody, StringComparison.Ordinal);
        Assert.Contains("2027-01-02 18:45:30 UTC", parsedMessage.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendEmailVerificationCodeAsync_WhenCallerCancels_ThrowsOperationCanceledAndLogsOnlyMaskedEmail()
    {
        await using var server = new FakeSmtpServer(FakeSmtpBehavior.StallAfterGreeting);
        var logger = new CapturingLogger<SmtpEmailSender>();
        const string rawEmail = "cancel.target@example.com";
        const string secretPassword = "super-secret-smtp-password";
        const string otpCode = "739204";

        var sender = CreateSender(server.Port, logger, smtpPassword: secretPassword, timeoutSeconds: 30);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.SendEmailVerificationCodeAsync(
                rawEmail,
                "Cancel User",
                otpCode,
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                cts.Token));

        AssertLogsContainMaskedAndNeverRawSecrets(
            logger,
            expectedLevel: LogLevel.Debug,
            expectedMaskedEmail: "c***@example.com",
            rawEmail: rawEmail,
            smtpPassword: secretPassword,
            otpCode: otpCode);
    }

    [Fact]
    public async Task SendEmailVerificationCodeAsync_WhenServerStalls_ThrowsTimeoutExceptionAndLogsMaskedEmail()
    {
        await using var server = new FakeSmtpServer(FakeSmtpBehavior.StallWithoutGreeting);
        var logger = new CapturingLogger<SmtpEmailSender>();
        const string rawEmail = "timeout.target@example.com";
        const string secretPassword = "super-secret-smtp-password";
        const string otpCode = "554433";

        var sender = CreateSender(server.Port, logger, smtpPassword: secretPassword, timeoutSeconds: 1);

        var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
            sender.SendEmailVerificationCodeAsync(
                rawEmail,
                "Timeout User",
                otpCode,
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));

        Assert.Contains("timed out after 1s", exception.Message, StringComparison.Ordinal);
        AssertExceptionNeverExposesRawSecrets(exception, rawEmail, secretPassword, otpCode);
        AssertLogsContainMaskedAndNeverRawSecrets(
            logger,
            expectedLevel: LogLevel.Error,
            expectedMaskedEmail: "t***@example.com",
            rawEmail: rawEmail,
            smtpPassword: secretPassword,
            otpCode: otpCode);
    }

    [Fact]
    public async Task SendEmailVerificationCodeAsync_WhenSmtpAuthFails_LogsMaskedEmailAndNeverPasswordOrOtp()
    {
        await using var server = new FakeSmtpServer(FakeSmtpBehavior.RejectAuth);
        var logger = new CapturingLogger<SmtpEmailSender>();
        const string rawEmail = "authfail.user@example.com";
        const string secretPassword = "auth-fail-secret-password";
        const string otpCode = "819283";

        var sender = CreateSender(server.Port, logger, smtpPassword: secretPassword, timeoutSeconds: 10);

        await Assert.ThrowsAsync<AuthenticationException>(() =>
            sender.SendEmailVerificationCodeAsync(
                rawEmail,
                "Auth Fail",
                otpCode,
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));

        AssertLogsContainMaskedAndNeverRawSecrets(
            logger,
            expectedLevel: LogLevel.Error,
            expectedMaskedEmail: "a***@example.com",
            rawEmail: rawEmail,
            smtpPassword: secretPassword,
            otpCode: otpCode);
    }

    [Fact]
    public async Task SendPasswordResetCodeAsync_WhenRemoteServerEchoesRawEmailInError_ScrubsRawPiiFromLogsAndThrownException()
    {
        await using var server = new FakeSmtpServer(FakeSmtpBehavior.RejectRcptEchoingEmail);
        var logger = new CapturingLogger<SmtpEmailSender>();
        const string rawEmail = "sensitive.person@example.com";
        const string secretPassword = "rcpt-fail-secret-password";
        const string otpCode = "667788";

        var sender = CreateSender(server.Port, logger, smtpPassword: secretPassword, timeoutSeconds: 10);

        var thrown = await Assert.ThrowsAsync<SmtpCommandException>(() =>
            sender.SendPasswordResetCodeAsync(
                rawEmail,
                "Sensitive Person",
                otpCode,
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));

        Assert.Null(thrown.InnerException);
        Assert.Null(thrown.Mailbox);
        Assert.Contains("s***@example.com", thrown.Message, StringComparison.Ordinal);
        AssertExceptionNeverExposesRawSecrets(thrown, rawEmail, secretPassword, otpCode);
        AssertLogsContainMaskedAndNeverRawSecrets(
            logger,
            expectedLevel: LogLevel.Error,
            expectedMaskedEmail: "s***@example.com",
            rawEmail: rawEmail,
            smtpPassword: secretPassword,
            otpCode: otpCode);
    }

    [Fact]
    public async Task SendEmailVerificationCodeAsync_WhenDisconnectFailsEchoingSensitiveData_LogsScrubbedDebugWithoutRawException()
    {
        const string rawEmail = "disconnect.user@example.com";
        const string secretPassword = "disconnect-secret-password";
        const string otpCode = "994411";

        await using var server = new FakeSmtpServer(FakeSmtpBehavior.AcceptAll);
        var logger = new CapturingLogger<SmtpEmailSender>();
        var sender = CreateSender(
            server.Port,
            logger,
            smtpPassword: secretPassword,
            timeoutSeconds: 10,
            clientFactory: () => new ThrowingDisconnectSmtpClient(
                new SmtpProtocolException(
                    $"QUIT failed for <{rawEmail}> password={secretPassword} otp={otpCode}",
                    new IOException($"Inner disconnect leak {rawEmail} {secretPassword} {otpCode}"))));

        await sender.SendEmailVerificationCodeAsync(
            rawEmail,
            "Disconnect User",
            otpCode,
            new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
            CancellationToken.None);

        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Debug
            && entry.Message.Contains("SMTP disconnect after verification delivery failed", StringComparison.Ordinal)
            && entry.Message.Contains("d***@example.com", StringComparison.Ordinal)
            && entry.Message.Contains("[redacted]", StringComparison.Ordinal)
            && entry.Exception is null);
        Assert.All(logger.Entries, entry => Assert.Null(entry.Exception));
        AssertLogsContainMaskedAndNeverRawSecrets(
            logger,
            expectedLevel: LogLevel.Debug,
            expectedMaskedEmail: "d***@example.com",
            rawEmail: rawEmail,
            smtpPassword: secretPassword,
            otpCode: otpCode);
    }

    [Fact]
    public async Task SendEmailVerificationCodeAsync_WhenTimeoutExceptionContainsSensitiveData_ThrowsSanitizedTimeoutWithoutRawInnerException()
    {
        const string rawEmail = "timeout.secret@example.com";
        const string secretPassword = "timeout-secret-password";
        const string otpCode = "773311";

        var logger = new CapturingLogger<SmtpEmailSender>();
        var sender = CreateSender(
            port: 2525,
            logger,
            smtpPassword: secretPassword,
            timeoutSeconds: 5,
            clientFactory: () => new ThrowingConnectSmtpClient(
                new TimeoutException(
                    $"Remote server timed out for <{rawEmail}> password={secretPassword} otp={otpCode}",
                    new IOException($"Inner leak {rawEmail} {secretPassword} {otpCode}"))));

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() =>
            sender.SendEmailVerificationCodeAsync(
                rawEmail,
                "Timeout Secret User",
                otpCode,
                new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc),
                CancellationToken.None));

        Assert.Null(thrown.InnerException);
        Assert.Contains("timed out after 5s", thrown.Message, StringComparison.Ordinal);
        AssertExceptionNeverExposesRawSecrets(thrown, rawEmail, secretPassword, otpCode);
        AssertLogsContainMaskedAndNeverRawSecrets(
            logger,
            expectedLevel: LogLevel.Error,
            expectedMaskedEmail: "t***@example.com",
            rawEmail: rawEmail,
            smtpPassword: secretPassword,
            otpCode: otpCode);
    }

    [Fact]
    public async Task AuthService_WhenSmtpRejectsRecipientEchoingPii_LogsZeroRawSecretsInAuthAndSmtpLoggers()
    {
        const string rawEmail = "auth.leak.check@example.com";
        const string secretPassword = "auth-smtp-secret-password";
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

        var dbOptions = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"AuthSmtpScrub_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new DatingWebDbContext(dbOptions);

        // 1. RegisterAsync -> SmtpEmailSender -> RejectRcptEchoingEmail
        await using (var registerServer = new FakeSmtpServer(FakeSmtpBehavior.RejectRcptEchoingEmail))
        {
            var smtpLogger = new CapturingLogger<SmtpEmailSender>();
            var authLogger = new CapturingLogger<AuthService>();
            var authService = CreateAuthServiceWithSmtp(
                db,
                new FakeTimeProvider(now),
                registerServer.Port,
                secretPassword,
                smtpLogger,
                authLogger);

            var registerResult = await authService.RegisterAsync(
                new RegisterRequest(rawEmail, "auth_scrub_user", "StrongPass@123", "Scrub User"),
                CancellationToken.None);

            Assert.False(registerResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.ServiceUnavailable, registerResult.Status);
            Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, registerResult.Error?.Code);

            Assert.Contains(authLogger.Entries, entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("SmtpCommandException", StringComparison.Ordinal)
                && entry.Exception is null);
            AssertLoggerNeverExposesRawSecrets(authLogger, rawEmail, secretPassword, otpCode: null);
            AssertLogsContainMaskedAndNeverRawSecrets(
                smtpLogger,
                expectedLevel: LogLevel.Error,
                expectedMaskedEmail: "a***@example.com",
                rawEmail: rawEmail,
                smtpPassword: secretPassword,
                otpCode: string.Empty);
        }

        // 2. ResendEmailVerificationAsync -> SmtpEmailSender -> RejectRcptEchoingEmail
        var pending = PendingRegistration.Create(
            rawEmail,
            rawEmail.ToUpperInvariant(),
            "auth_scrub_user",
            "AUTH_SCRUB_USER",
            "Scrub User",
            "hashed-password",
            "hashed-code",
            now.UtcDateTime.AddMinutes(10),
            now.UtcDateTime.AddMinutes(-2));
        db.PendingRegistrations.Add(pending);
        await db.SaveChangesAsync();

        await using (var resendServer = new FakeSmtpServer(FakeSmtpBehavior.RejectRcptEchoingEmail))
        {
            var smtpLogger = new CapturingLogger<SmtpEmailSender>();
            var authLogger = new CapturingLogger<AuthService>();
            var authService = CreateAuthServiceWithSmtp(
                db,
                new FakeTimeProvider(now),
                resendServer.Port,
                secretPassword,
                smtpLogger,
                authLogger);

            var resendResult = await authService.ResendEmailVerificationAsync(
                new ResendEmailVerificationRequest(rawEmail),
                CancellationToken.None);

            Assert.False(resendResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.ServiceUnavailable, resendResult.Status);
            Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, resendResult.Error?.Code);

            Assert.Contains(authLogger.Entries, entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("SmtpCommandException", StringComparison.Ordinal)
                && entry.Exception is null);
            AssertLoggerNeverExposesRawSecrets(authLogger, rawEmail, secretPassword, otpCode: null);
            AssertLogsContainMaskedAndNeverRawSecrets(
                smtpLogger,
                expectedLevel: LogLevel.Error,
                expectedMaskedEmail: "a***@example.com",
                rawEmail: rawEmail,
                smtpPassword: secretPassword,
                otpCode: string.Empty);
        }

        // 3. ForgotPasswordAsync -> SmtpEmailSender -> RejectRcptEchoingEmail
        var user = User.Create(
            rawEmail,
            rawEmail.ToUpperInvariant(),
            "auth_scrub_user",
            "AUTH_SCRUB_USER",
            "hashed-password",
            now.UtcDateTime);
        user.ConfirmEmail(now.UtcDateTime);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        await using (var resetServer = new FakeSmtpServer(FakeSmtpBehavior.RejectRcptEchoingEmail))
        {
            var smtpLogger = new CapturingLogger<SmtpEmailSender>();
            var authLogger = new CapturingLogger<AuthService>();
            var authService = CreateAuthServiceWithSmtp(
                db,
                new FakeTimeProvider(now),
                resetServer.Port,
                secretPassword,
                smtpLogger,
                authLogger);

            var forgotResult = await authService.ForgotPasswordAsync(
                new ForgotPasswordRequest(rawEmail),
                CancellationToken.None);

            Assert.False(forgotResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.ServiceUnavailable, forgotResult.Status);
            Assert.Equal(ErrorCodes.AuthEmailDeliveryUnavailable, forgotResult.Error?.Code);

            Assert.Contains(authLogger.Entries, entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("SmtpCommandException", StringComparison.Ordinal)
                && entry.Exception is null);
            AssertLoggerNeverExposesRawSecrets(authLogger, rawEmail, secretPassword, otpCode: null);
            AssertLogsContainMaskedAndNeverRawSecrets(
                smtpLogger,
                expectedLevel: LogLevel.Error,
                expectedMaskedEmail: "a***@example.com",
                rawEmail: rawEmail,
                smtpPassword: secretPassword,
                otpCode: string.Empty);
        }
    }

    private static AuthService CreateAuthServiceWithSmtp(
        DatingWebDbContext db,
        FakeTimeProvider clock,
        int smtpPort,
        string smtpPassword,
        ILogger<SmtpEmailSender> smtpLogger,
        ILogger<AuthService> authLogger)
    {
        var jwtOptions = Options.Create(new JwtOptions
        {
            Issuer = "DatingWeb.Test",
            Audience = "DatingWeb.TestClient",
            SigningKey = "super-secret-signing-key-for-unit-tests-1234567890",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 30,
            ClockSkewSeconds = 60
        });
        var emailOptions = Options.Create(new EmailVerificationOptions
        {
            SmtpHost = "127.0.0.1",
            SmtpPort = smtpPort,
            UseSsl = false,
            SmtpUserName = "mailer@test.local",
            SmtpPassword = smtpPassword,
            SenderEmail = "noreply@test.local",
            SenderName = "Aura of Intimacy",
            SmtpTimeoutSeconds = 10
        });
        var smtpSender = new SmtpEmailSender(emailOptions, smtpLogger);

        return new AuthService(
            db,
            new PasswordHashService(new PasswordHasher<User>()),
            new TokenService(jwtOptions),
            new StubAuraIdGenerator(),
            jwtOptions,
            Options.Create(new AuthOptions()),
            emailOptions,
            smtpSender,
            new PasswordHasher<PendingRegistration>(),
            timeProvider: clock,
            logger: authLogger);
    }

    private sealed class StubAuraIdGenerator : IAuraIdGenerator
    {
        public Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken)
            => Task.FromResult<string?>("AURA-SCRUB1");
    }

    private static void AssertExceptionNeverExposesRawSecrets(
        Exception exception,
        string rawEmail,
        string smtpPassword,
        string? otpCode)
    {
        var fullText = exception.ToString();
        Assert.DoesNotContain(rawEmail, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(smtpPassword, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(rawEmail, fullText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(smtpPassword, fullText, StringComparison.Ordinal);

        if (!string.IsNullOrEmpty(otpCode))
        {
            Assert.DoesNotContain(otpCode, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(otpCode, fullText, StringComparison.Ordinal);
        }

        if (exception.InnerException is not null)
        {
            AssertExceptionNeverExposesRawSecrets(exception.InnerException, rawEmail, smtpPassword, otpCode);
        }
    }

    private static void AssertLoggerNeverExposesRawSecrets<T>(
        CapturingLogger<T> logger,
        string rawEmail,
        string smtpPassword,
        string? otpCode)
    {
        Assert.NotEmpty(logger.Entries);

        foreach (var entry in logger.Entries)
        {
            Assert.DoesNotContain(rawEmail, entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(smtpPassword, entry.Message, StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(otpCode))
            {
                Assert.DoesNotContain(otpCode, entry.Message, StringComparison.Ordinal);
            }

            if (entry.Exception is not null)
            {
                AssertExceptionNeverExposesRawSecrets(entry.Exception, rawEmail, smtpPassword, otpCode);
            }
        }
    }

    private static SmtpEmailSender CreateSender(
        int port,
        ILogger<SmtpEmailSender> logger,
        string smtpPassword = "smtp-test-password",
        int timeoutSeconds = 15,
        Func<SmtpClient>? clientFactory = null)
    {
        return new SmtpEmailSender(
            Options.Create(new EmailVerificationOptions
            {
                SmtpHost = "127.0.0.1",
                SmtpPort = port,
                UseSsl = false,
                SmtpUserName = "mailer@test.local",
                SmtpPassword = smtpPassword,
                SenderEmail = "noreply@test.local",
                SenderName = "Aura of Intimacy",
                SmtpTimeoutSeconds = timeoutSeconds
            }),
            logger,
            clientFactory);
    }

    private sealed class ThrowingDisconnectSmtpClient(Exception exceptionToThrow) : SmtpClient
    {
        public override Task DisconnectAsync(bool quit, CancellationToken cancellationToken = default)
            => Task.FromException(exceptionToThrow);
    }

    private sealed class ThrowingConnectSmtpClient(Exception exceptionToThrow) : SmtpClient
    {
        public override Task ConnectAsync(
            string host,
            int port,
            SecureSocketOptions options = SecureSocketOptions.Auto,
            CancellationToken cancellationToken = default)
            => Task.FromException(exceptionToThrow);
    }

    private static void AssertLogsContainMaskedAndNeverRawSecrets(
        CapturingLogger<SmtpEmailSender> logger,
        LogLevel expectedLevel,
        string expectedMaskedEmail,
        string rawEmail,
        string smtpPassword,
        string otpCode)
    {
        Assert.NotEmpty(logger.Entries);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == expectedLevel
            && entry.Message.Contains(expectedMaskedEmail, StringComparison.Ordinal));

        foreach (var entry in logger.Entries)
        {
            Assert.DoesNotContain(rawEmail, entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(smtpPassword, entry.Message, StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(otpCode))
            {
                Assert.DoesNotContain(otpCode, entry.Message, StringComparison.Ordinal);
            }

            if (entry.Exception is not null)
            {
                var exceptionString = entry.Exception.ToString();
                Assert.DoesNotContain(rawEmail, exceptionString, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(smtpPassword, exceptionString, StringComparison.Ordinal);
                if (!string.IsNullOrEmpty(otpCode))
                {
                    Assert.DoesNotContain(otpCode, exceptionString, StringComparison.Ordinal);
                }
            }
        }
    }

    private sealed record CapturedLogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<CapturedLogEntry> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Enqueue(new CapturedLogEntry(logLevel, formatter(state, exception), exception));
        }
    }

    private enum FakeSmtpBehavior
    {
        AcceptAll,
        StallWithoutGreeting,
        StallAfterGreeting,
        RejectAuth,
        RejectRcptEchoingEmail
    }

    private sealed class FakeSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly FakeSmtpBehavior _behavior;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;

        public int Port { get; }
        public ConcurrentQueue<string> Commands { get; } = new();
        public string? LastAuthenticatedPassword { get; private set; }
        public string LastMessageData { get; private set; } = string.Empty;

        public FakeSmtpServer(FakeSmtpBehavior behavior)
        {
            _behavior = behavior;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(RunAsync);
        }

        private async Task RunAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                if (_behavior == FakeSmtpBehavior.StallWithoutGreeting)
                {
                    await Task.Delay(Timeout.Infinite, _cts.Token);
                    return;
                }

                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                await using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true)
                {
                    NewLine = "\r\n",
                    AutoFlush = true
                };

                await writer.WriteLineAsync("220 localhost ESMTP FakeSmtp");

                if (_behavior == FakeSmtpBehavior.StallAfterGreeting)
                {
                    await Task.Delay(Timeout.Infinite, _cts.Token);
                    return;
                }

                while (!_cts.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(_cts.Token);
                    if (line is null)
                    {
                        break;
                    }

                    Commands.Enqueue(line);

                    if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)
                        || line.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("250-localhost");
                        await writer.WriteLineAsync("250 AUTH PLAIN");
                    }
                    else if (line.StartsWith("AUTH PLAIN", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                        var encoded = parts.Length == 3
                            ? parts[2]
                            : await reader.ReadLineAsync(_cts.Token) ?? string.Empty;

                        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                        var segments = decoded.Split('\0');
                        LastAuthenticatedPassword = segments.Length >= 3 ? segments[2] : string.Empty;

                        if (_behavior == FakeSmtpBehavior.RejectAuth)
                        {
                            await writer.WriteLineAsync("535 5.7.8 Authentication credentials invalid");
                        }
                        else
                        {
                            await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                        }
                    }
                    else if (line.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("250 2.1.0 OK");
                    }
                    else if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_behavior == FakeSmtpBehavior.RejectRcptEchoingEmail)
                        {
                            var rcpt = line["RCPT TO:".Length..].Trim();
                            await writer.WriteLineAsync($"550 5.1.1 {rcpt}: Recipient address rejected");
                        }
                        else
                        {
                            await writer.WriteLineAsync("250 2.1.5 OK");
                        }
                    }
                    else if (string.Equals(line, "DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("354 Start mail input; end with <CRLF>.<CRLF>");
                        var bodyBuilder = new StringBuilder();
                        while (!_cts.IsCancellationRequested)
                        {
                            var dataLine = await reader.ReadLineAsync(_cts.Token);
                            if (dataLine is null || string.Equals(dataLine, ".", StringComparison.Ordinal))
                            {
                                break;
                            }

                            bodyBuilder.AppendLine(dataLine);
                        }

                        LastMessageData = bodyBuilder.ToString();
                        await writer.WriteLineAsync("250 2.0.0 OK");
                    }
                    else if (string.Equals(line, "QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("221 2.0.0 Bye");
                        break;
                    }
                    else
                    {
                        await writer.WriteLineAsync("250 OK");
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try
            {
                await _acceptLoop;
            }
            catch
            {
                // Ignore background teardown errors in test server.
            }

            _cts.Dispose();
        }
    }
}
