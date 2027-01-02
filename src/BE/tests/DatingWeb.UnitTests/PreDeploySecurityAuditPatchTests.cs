using System.Reflection;
using System.Text;
using DatingWeb.Api.Controllers;
using DatingWeb.Api.Extensions;
using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Auth;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Admin;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Files;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Profile;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;

namespace DatingWeb.UnitTests;

public class PreDeploySecurityAuditPatchTests
{
    private sealed class StubAuraIdGenerator : IAuraIdGenerator
    {
        public Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken) =>
            Task.FromResult<string?>("AURA-SEC001");
    }

    private sealed class NoopEmailSender : IEmailSender
    {
        public Task SendEmailVerificationCodeAsync(string recipientEmail, string displayName, string code, DateTime expiresAt, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task SendPasswordResetCodeAsync(string recipientEmail, string displayName, string code, DateTime expiresAt, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class CountingPasswordHashService : IPasswordHashService
    {
        private readonly PasswordHashService _inner = new(new PasswordHasher<User>());
        public int VerifyCallCount { get; private set; }

        public string HashPassword(User user, string password) => _inner.HashPassword(user, password);

        public bool VerifyPassword(User user, string passwordHash, string providedPassword)
        {
            VerifyCallCount++;
            return _inner.VerifyPassword(user, passwordHash, providedPassword);
        }
    }

    private sealed class InMemoryFileContentStore : IFileContentStore
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        public string ProviderName => FileStorageProviders.Local;

        public async Task SaveAsync(Stream content, string relativeStorageKey, long expectedSizeBytes, CancellationToken cancellationToken = default)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, cancellationToken);
            _files[relativeStorageKey] = ms.ToArray();
        }

        public Task<Stream?> OpenReadAsync(string relativeStorageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream?>(_files.TryGetValue(relativeStorageKey, out var bytes) ? new MemoryStream(bytes) : null);

        public Task<bool> ExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(_files.ContainsKey(relativeStorageKey));

        public Task DeleteIfExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
        {
            _files.Remove(relativeStorageKey);
            return Task.CompletedTask;
        }
    }

    private static DatingWebDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"SecPatch_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private static AuthService CreateAuthService(
        DatingWebDbContext db,
        FakeTimeProvider clock,
        IPasswordHashService? passwordHashService = null)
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
            CodeLength = 6,
            CodeExpiryMinutes = 10,
            ResendCooldownSeconds = 60,
            MaxFailedAttempts = 5,
            SmtpHost = "smtp.test.local",
            SmtpPort = 587,
            UseSsl = true,
            SmtpUserName = "mailer",
            SmtpPassword = "secret",
            SenderEmail = "noreply@test.local",
            SenderName = "Aura"
        });

        return new AuthService(
            db,
            passwordHashService ?? new PasswordHashService(new PasswordHasher<User>()),
            new TokenService(jwtOptions),
            new StubAuraIdGenerator(),
            jwtOptions,
            Options.Create(new AuthOptions()),
            emailOptions,
            new NoopEmailSender(),
            new PasswordHasher<PendingRegistration>(),
            clock);
    }

    [Theory]
    [InlineData("victim@example.com")]
    [InlineData("bad user")]
    [InlineData("user\tname")]
    [InlineData("user<tag>")]
    [InlineData("user'test")]
    public async Task SecH01_RegisterAsync_RejectsDisallowedUserNameCharacters(string invalidUserName)
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        var sut = CreateAuthService(db, clock);

        var result = await sut.RegisterAsync(
            new RegisterRequest("attacker@example.com", invalidUserName, "Attacker", "StrongPass!123"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, result.Status);
        Assert.Equal(ErrorCodes.ValidationInvalidFormat, result.Error!.Code);
        Assert.Equal(nameof(RegisterRequest.UserName), result.Error.Field);
    }

    [Fact]
    public async Task SecH01_LoginAsync_WithLegacyCrossEmailUserNameCollision_DoesNotThrowAndAuthenticatesTarget()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        var hasher = new PasswordHashService(new PasswordHasher<User>());
        var now = clock.GetUtcNow().UtcDateTime;

        var victim = User.Create("victim@example.com", "VICTIM@EXAMPLE.COM", "victim_handle", "VICTIM_HANDLE", string.Empty, now);
        victim.SetPasswordHash(hasher.HashPassword(victim, "VictimPass!123"));
        victim.ConfirmEmail(now);

        // Simulate legacy database state where another user's UserName collided with victim's Email
        var legacyCollider = User.Create("other@example.com", "OTHER@EXAMPLE.COM", "victim@example.com", "VICTIM@EXAMPLE.COM", string.Empty, now);
        legacyCollider.SetPasswordHash(hasher.HashPassword(legacyCollider, "OtherPass!123"));
        legacyCollider.ConfirmEmail(now);

        db.Users.AddRange(victim, legacyCollider);
        db.UserProfiles.Add(UserProfile.Create(victim.Id, "Victim", "AURA-VIC001", now));
        db.UserProfiles.Add(UserProfile.Create(legacyCollider.Id, "Other", "AURA-OTH001", now));
        await db.SaveChangesAsync();

        var sut = CreateAuthService(db, clock, hasher);

        var emailLogin = await sut.LoginAsync(
            new LoginRequest("victim@example.com", "VictimPass!123"),
            "UnitTest",
            "127.0.0.1",
            CancellationToken.None);

        Assert.True(emailLogin.IsSuccess);
        Assert.Equal(victim.Id, emailLogin.Value!.User.Id);

        var handleLogin = await sut.LoginAsync(
            new LoginRequest("victim_handle", "VictimPass!123"),
            "UnitTest",
            "127.0.0.1",
            CancellationToken.None);

        Assert.True(handleLogin.IsSuccess);
        Assert.Equal(victim.Id, handleLogin.Value!.User.Id);
    }

    [Fact]
    public void SecM01_AuthLockKeys_AreHashedFixedLengthWithinSql255Limit_AndContainNoRawPii()
    {
        var longEmail = $"{new string('a', 240)}@secret-domain.example".ToUpperInvariant();
        var longUser = $"SENSITIVE_USER_{new string('b', 80)}";

        var regEmailKey = AuthService.GetEmailLockKey(longEmail);
        var regUserKey = AuthService.GetUserNameLockKey(longUser);
        var resetEmailKey = AuthService.GetPasswordResetEmailLockKey(longEmail);

        Assert.True(regEmailKey.Length <= 255);
        Assert.True(regUserKey.Length <= 255);
        Assert.True(resetEmailKey.Length <= 255);

        Assert.DoesNotContain("SECRET-DOMAIN", regEmailKey, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SECRET-DOMAIN", resetEmailKey, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SENSITIVE_USER", regUserKey, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(regEmailKey, AuthService.GetEmailLockKey(longEmail));
        Assert.NotEqual(regEmailKey, resetEmailKey);
    }

    [Fact]
    public void SecM02_AuthController_ChangePassword_HasRateLimitingPolicy()
    {
        var method = typeof(AuthController).GetMethod(nameof(AuthController.ChangePassword));
        Assert.NotNull(method);

        var attr = method!.GetCustomAttribute<EnableRateLimitingAttribute>();
        Assert.NotNull(attr);
        Assert.Equal(RateLimitingPolicies.AuthLogin, attr!.PolicyName);
    }

    [Fact]
    public async Task SecM03_LoginAsync_UnknownUser_ExecutesDummyPasswordVerification()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        var countingHasher = new CountingPasswordHashService();
        var sut = CreateAuthService(db, clock, countingHasher);

        var result = await sut.LoginAsync(
            new LoginRequest("nonexistent@example.com", "SomePass!123"),
            "UnitTest",
            "127.0.0.1",
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCodes.AuthInvalidCredentials, result.Error!.Code);
        Assert.Equal(1, countingHasher.VerifyCallCount);
    }

    [Fact]
    public async Task SecM07_LoginAsync_And_LookupByAuraId_RejectOversizedInputsEarly()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        var countingHasher = new CountingPasswordHashService();
        var authSut = CreateAuthService(db, clock, countingHasher);

        var oversizedLogin = new string('x', 257);
        var loginRes = await authSut.LoginAsync(
            new LoginRequest(oversizedLogin, "SomePass!123"),
            "UnitTest",
            "127.0.0.1",
            CancellationToken.None);

        Assert.False(loginRes.IsSuccess);
        Assert.Equal(ErrorCodes.AuthInvalidCredentials, loginRes.Error!.Code);
        Assert.Equal(0, countingHasher.VerifyCallCount);

        var profileSut = new ProfileService(
            db,
            new StubAuraIdGenerator(),
            Options.Create(new AuthOptions()),
            clock);

        var auraRes = await profileSut.LookupByAuraIdAsync(Guid.NewGuid(), new string('A', 65), CancellationToken.None);
        Assert.False(auraRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, auraRes.Status);
        Assert.Equal(ErrorCodes.ValidationMaxLength, auraRes.Error!.Code);
    }

    [Fact]
    public async Task SecM06_FileStorageService_CapsUnattachedUploadsPerUser_AndUnblocksOnceAttached()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var user = User.Create("quota@example.com", "QUOTA@EXAMPLE.COM", "quota_user", "QUOTA_USER", "hash", now);
        user.ConfirmEmail(now);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var options = Options.Create(new FileStorageOptions
        {
            MaxUnattachedFilesPerUser = 2,
            LocalRootPath = Path.Combine(Path.GetTempPath(), $"SecPatchUpload_{Guid.NewGuid():N}")
        });

        var sut = new FileStorageService(
            db,
            new InMemoryFileContentStore(),
            options,
            clock,
            new AuditWriter(db, clock),
            new DbExceptionMapper());

        byte[] minimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

        var first = await sut.UploadAsync(new MemoryStream(minimalPng), "one.png", "image/png", "Avatar", user.Id);
        var second = await sut.UploadAsync(new MemoryStream(minimalPng), "two.png", "image/png", "Avatar", user.Id);
        var third = await sut.UploadAsync(new MemoryStream(minimalPng), "three.png", "image/png", "Avatar", user.Id);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.False(third.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, third.Status);
        Assert.Equal(ErrorCodes.CommonConflict, third.Error!.Code);

        // Once one uploaded file is bound to an entity, uploading becomes allowed again
        var firstEntity = await db.Files.SingleAsync(f => f.Id == first.Value!.Id);
        firstEntity.MarkBound(null, Guid.NewGuid());
        await db.SaveChangesAsync();

        var fourth = await sut.UploadAsync(new MemoryStream(minimalPng), "four.png", "image/png", "Avatar", user.Id);
        Assert.True(fourth.IsSuccess);
    }

    [Theory]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+SUM(A1)", "\"'+SUM(A1)\"")]
    [InlineData("-2+3", "\"'-2+3\"")]
    [InlineData("@cmd", "\"'@cmd\"")]
    [InlineData("\t=1+1", "\"'\t=1+1\"")]
    [InlineData("\r=1+1", "\"'\r=1+1\"")]
    [InlineData("   =1+1", "\"'   =1+1\"")]
    [InlineData("normal \"quoted\" text", "\"normal \"\"quoted\"\" text\"")]
    public void SecL01_AdminService_CsvEscape_NeutralizesLeadingFormulaAndWhitespaceTabCr(string input, string expected)
    {
        Assert.Equal(expected, AdminService.CsvEscape(input));
    }

    [Fact]
    public void SecL04_JwtBearerConfiguration_PinsHmacSha256Algorithm()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "DatingWeb",
                ["Jwt:Audience"] = "DatingWeb.Client",
                ["Jwt:SigningKey"] = "super-secret-signing-key-with-at-least-32-bytes",
                ["Jwt:AccessTokenMinutes"] = "15",
                ["Jwt:RefreshTokenDays"] = "30",
                ["Jwt:ClockSkewSeconds"] = "60"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddDatingWebAuthentication(config);

        using var sp = services.BuildServiceProvider();
        var jwtOptions = sp.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.NotNull(jwtOptions.TokenValidationParameters.ValidAlgorithms);
        var alg = Assert.Single(jwtOptions.TokenValidationParameters.ValidAlgorithms);
        Assert.Equal(SecurityAlgorithms.HmacSha256, alg);
    }

    [Fact]
    public void SecH02_And_SecL04_NginxConfig_DisablesHubAccessLog_AndNarrowsImgSrcCsp()
    {
        var repoRoot = FindRepoRoot();
        var nginxPath = Path.Combine(repoRoot, "src", "FE", "aura-of-intimacy", "nginx.conf");
        Assert.True(File.Exists(nginxPath), $"Expected nginx.conf at {nginxPath}");

        var content = File.ReadAllText(nginxPath, Encoding.UTF8);
        var hubsStart = content.IndexOf("location /hubs/", StringComparison.Ordinal);
        Assert.True(hubsStart >= 0, "Expected location /hubs/ block in nginx.conf");
        var hubsEnd = content.IndexOf('}', hubsStart);
        Assert.True(hubsEnd > hubsStart);

        var hubsBlock = content[hubsStart..hubsEnd];
        Assert.Contains("access_log off;", hubsBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("img-src 'self' blob: data: https:;", content, StringComparison.Ordinal);
        Assert.Contains("img-src 'self' blob: data: https://images.unsplash.com;", content, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing docker-compose.yml.");
    }
}
