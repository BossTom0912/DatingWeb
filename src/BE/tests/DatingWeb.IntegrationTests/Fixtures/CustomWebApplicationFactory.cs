using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;

namespace DatingWeb.IntegrationTests.Fixtures;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private const string TestJwtKey = "SuperSecretIntegrationTestingKeyMustBeLongEnough1234567890!";
    private const string TestJwtIssuer = "DatingWeb.IntegrationTests";
    private const string TestJwtAudience = "DatingWeb.IntegrationTests";

    private readonly SqlServerDatabaseFixture _dbFixture;
    public string FileStorageRootPath { get; } = Path.Combine(Path.GetTempPath(), $"DatingWeb_TestFiles_{Guid.NewGuid():N}");
    public string DataProtectionKeysRootPath { get; } = Path.Combine(Path.GetTempPath(), $"DatingWeb_TestDpKeys_{Guid.NewGuid():N}");
    public FakeTimeProvider FakeTime { get; } = new(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
    public TestEmailSender EmailSender { get; } = new();

    public CustomWebApplicationFactory(SqlServerDatabaseFixture dbFixture)
    {
        _dbFixture = dbFixture;
        Directory.CreateDirectory(FileStorageRootPath);
        Directory.CreateDirectory(DataProtectionKeysRootPath);

        // Set environment variables for the test process so Program.cs picks them up immediately
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestJwtKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", TestJwtIssuer);
        Environment.SetEnvironmentVariable("Jwt__Audience", TestJwtAudience);
        Environment.SetEnvironmentVariable("Jwt__AccessTokenMinutes", "15");
        Environment.SetEnvironmentVariable("Jwt__RefreshTokenDays", "30");
        Environment.SetEnvironmentVariable("Jwt__ClockSkewSeconds", "60");

        Environment.SetEnvironmentVariable("EmailVerification__SmtpHost", "localhost");
        Environment.SetEnvironmentVariable("EmailVerification__SmtpPort", "587");
        Environment.SetEnvironmentVariable("EmailVerification__SmtpUserName", "testuser");
        Environment.SetEnvironmentVariable("EmailVerification__SmtpPassword", "testpass");
        Environment.SetEnvironmentVariable("EmailVerification__SenderEmail", "noreply@example.com");
        Environment.SetEnvironmentVariable("EmailVerification__SenderName", "Aura of Intimacy");

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _dbFixture.ConnectionString);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _dbFixture.ConnectionString,
                ["Jwt:Issuer"] = TestJwtIssuer,
                ["Jwt:Audience"] = TestJwtAudience,
                ["Jwt:SigningKey"] = TestJwtKey,
                ["Jwt:AccessTokenMinutes"] = "15",
                ["Jwt:RefreshTokenDays"] = "30",
                ["Jwt:ClockSkewSeconds"] = "60",
                ["EmailVerification:SmtpHost"] = "localhost",
                ["EmailVerification:SmtpPort"] = "587",
                ["EmailVerification:SmtpUserName"] = "testuser",
                ["EmailVerification:SmtpPassword"] = "testpass",
                ["EmailVerification:SenderEmail"] = "noreply@example.com",
                ["EmailVerification:SenderName"] = "Aura of Intimacy",
                ["FileStorage:Provider"] = "Local",
                ["FileStorage:LocalRootPath"] = FileStorageRootPath,
                ["DataProtection:KeysPath"] = DataProtectionKeysRootPath,
                ["RateLimiting:Enabled"] = "false"
            });
        });

        builder.ConfigureServices(services =>
        {
            // Remove existing DbContext registrations
            var dbContextDescriptors = services.Where(d =>
                d.ServiceType == typeof(DbContextOptions<DatingWebDbContext>) ||
                d.ServiceType == typeof(DbContextOptions) ||
                d.ServiceType == typeof(DatingWebDbContext)).ToList();

            foreach (var d in dbContextDescriptors)
            {
                services.Remove(d);
            }

            services.AddDbContext<DatingWebDbContext>(options =>
            {
                options.UseSqlServer(_dbFixture.ConnectionString);
            });

            // Configure JwtOptions
            services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new JwtOptions
            {
                SigningKey = TestJwtKey,
                Issuer = TestJwtIssuer,
                Audience = TestJwtAudience,
                AccessTokenMinutes = 15,
                RefreshTokenDays = 30,
                ClockSkewSeconds = 60
            }));

            // PostConfigure JwtBearerOptions for authentication
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtKey));
                options.TokenValidationParameters.IssuerSigningKey = key;
                options.TokenValidationParameters.ValidIssuer = TestJwtIssuer;
                options.TokenValidationParameters.ValidAudience = TestJwtAudience;
            });

            // Replace TimeProvider with FakeTimeProvider
            var timeProviderDescriptors = services.Where(d => d.ServiceType == typeof(TimeProvider)).ToList();
            foreach (var d in timeProviderDescriptors)
            {
                services.Remove(d);
            }
            services.AddSingleton<TimeProvider>(FakeTime);

            // Replace IEmailSender with TestEmailSender
            var emailSenderDescriptors = services.Where(d => d.ServiceType == typeof(IEmailSender)).ToList();
            foreach (var d in emailSenderDescriptors)
            {
                services.Remove(d);
            }
            services.AddSingleton<IEmailSender>(EmailSender);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                if (Directory.Exists(FileStorageRootPath))
                {
                    Directory.Delete(FileStorageRootPath, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup of temp test file storage
            }

            try
            {
                if (Directory.Exists(DataProtectionKeysRootPath))
                {
                    Directory.Delete(DataProtectionKeysRootPath, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup of temp test DataProtection keys
            }
        }
    }
}
