using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Profile;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA27_RateLimitingAndSecurityIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const string SimulatedSocketIpHeader = "X-Test-Simulated-Socket-Ip";

    // Minimal valid 1x1 PNG image (passes magic-byte and MIME validation in FileStorageService).
    private static readonly byte[] ValidOnePixelPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private readonly SqlServerDatabaseFixture _fixture;

    public QA27_RateLimitingAndSecurityIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed class SimulatedSocketIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                // Runs BEFORE app.UseForwardedHeaders() in Program.cs to simulate the raw TCP peer IP on Kestrel.
                app.Use(async (context, middlewareNext) =>
                {
                    if (context.Request.Headers.TryGetValue(SimulatedSocketIpHeader, out var rawIpValues)
                        && IPAddress.TryParse(rawIpValues.ToString(), out var parsedPeerIp))
                    {
                        context.Connection.RemoteIpAddress = parsedPeerIp;
                    }

                    await middlewareNext();
                });

                next(app);
            };
        }
    }

    private sealed class SecurityHardeningWebApplicationFactory : CustomWebApplicationFactory
    {
        private readonly Dictionary<string, string?> _configOverrides;
        private readonly string? _environmentName;
        private readonly string? _connectionStringOverride;

        public SecurityHardeningWebApplicationFactory(
            SqlServerDatabaseFixture dbFixture,
            Dictionary<string, string?>? configOverrides = null,
            string? environmentName = null,
            string? connectionStringOverride = null)
            : base(dbFixture)
        {
            _configOverrides = configOverrides ?? [];
            _environmentName = environmentName;
            _connectionStringOverride = connectionStringOverride;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            if (!string.IsNullOrWhiteSpace(_environmentName))
            {
                builder.UseEnvironment(_environmentName);
            }

            builder.ConfigureAppConfiguration((_, config) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:AuthLogin:PermitLimit"] = "3",
                    ["RateLimiting:AuthLogin:WindowSeconds"] = "60",
                    ["RateLimiting:AuthOtp:PermitLimit"] = "2",
                    ["RateLimiting:AuthOtp:WindowSeconds"] = "60",
                    ["RateLimiting:AuraLookup:PermitLimit"] = "4",
                    ["RateLimiting:AuraLookup:WindowSeconds"] = "60",
                    ["RateLimiting:FileUpload:PermitLimit"] = "3",
                    ["RateLimiting:FileUpload:WindowSeconds"] = "60",
                    ["ReverseProxy:Enabled"] = "true",
                    ["ReverseProxy:ForwardLimit"] = "1",
                    ["ReadinessHealth:DatabaseTimeoutSeconds"] = "3",
                    ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning"
                };

                foreach (var kvp in _configOverrides)
                {
                    settings[kvp.Key] = kvp.Value;
                }

                config.AddInMemoryCollection(settings);
            });

            builder.ConfigureServices(services =>
            {
                services.AddTransient<IStartupFilter, SimulatedSocketIpStartupFilter>();

                if (!string.IsNullOrWhiteSpace(_connectionStringOverride))
                {
                    var dbContextDescriptors = services.Where(d =>
                        d.ServiceType == typeof(DbContextOptions<DatingWebDbContext>) ||
                        d.ServiceType == typeof(DbContextOptions) ||
                        d.ServiceType == typeof(DatingWebDbContext)).ToList();

                    foreach (var descriptor in dbContextDescriptors)
                    {
                        services.Remove(descriptor);
                    }

                    services.AddDbContext<DatingWebDbContext>(options =>
                    {
                        options.UseSqlServer(_connectionStringOverride);
                    });

                    // Remove background worker on deliberately broken SQL host so background polling does not spam error logs.
                    var workerDescriptors = services.Where(d =>
                        d.ImplementationType == typeof(CoupleDisconnectionExpiryWorker)).ToList();
                    foreach (var descriptor in workerDescriptors)
                    {
                        services.Remove(descriptor);
                    }
                }
            });
        }
    }

    private sealed record RegisteredUserContext(
        Guid UserId,
        string Email,
        string AuraId,
        string AccessToken);

    private static async Task<RegisteredUserContext> RegisterAndVerifyUserAsync(
        SecurityHardeningWebApplicationFactory factory,
        string tag,
        string simulatedClientIp)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, simulatedClientIp);

        var unique = Guid.NewGuid().ToString("N")[..8];
        var email = $"qa27_{tag}_{unique}@example.com";
        var userName = $"qa27_{tag}_{unique}";
        const string password = "StrongPassword123!";

        var registerRes = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, userName, password, $"QA27 {tag}"));
        Assert.Equal(HttpStatusCode.Created, registerRes.StatusCode);

        var otp = factory.EmailSender.GetLastVerificationCode(email);
        Assert.False(string.IsNullOrWhiteSpace(otp));

        var verifyRes = await client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, otp!));
        Assert.Equal(HttpStatusCode.OK, verifyRes.StatusCode);

        var verifyBody = await verifyRes.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.NotNull(verifyBody?.Data);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", verifyBody!.Data!.AccessToken);

        var profileRes = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, profileRes.StatusCode);
        var profileBody = await profileRes.Content.ReadFromJsonAsync<ApiResponse<CurrentProfileResponse>>();
        Assert.NotNull(profileBody?.Data);

        return new RegisteredUserContext(
            verifyBody.Data.User.Id,
            email,
            profileBody!.Data!.AuraId,
            verifyBody.Data.AccessToken);
    }

    private static async Task AssertRateLimitedResponseAsync(HttpResponseMessage response, int maxExpectedWindowSeconds = 60)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);

        Assert.True(response.Headers.TryGetValues("Retry-After", out var retryValues), "Missing Retry-After header on 429 response.");
        var rawRetryAfter = Assert.Single(retryValues);
        Assert.True(int.TryParse(rawRetryAfter, NumberStyles.None, CultureInfo.InvariantCulture, out var retrySeconds));
        Assert.InRange(retrySeconds, 1, maxExpectedWindowSeconds);

        var envelope = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.NotNull(envelope);
        Assert.False(envelope!.IsSuccess);
        Assert.Contains(envelope.Errors, err => err.Code == ErrorCodes.CommonRateLimited);
    }

    private static void AssertSecurityHeadersPresent(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("X-Content-Type-Options", out var xcto));
        Assert.Equal("nosniff", Assert.Single(xcto));

        Assert.True(response.Headers.TryGetValues("X-Frame-Options", out var xfo));
        Assert.Equal("DENY", Assert.Single(xfo));

        Assert.True(response.Headers.TryGetValues("Referrer-Policy", out var referrer));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(referrer));

        Assert.True(response.Headers.TryGetValues("Permissions-Policy", out var permissions));
        Assert.Equal("geolocation=(), microphone=(), camera=()", Assert.Single(permissions));

        Assert.False(response.Headers.Contains("Server"), "Server header must not be exposed.");
    }

    [Fact]
    public async Task QA27_Adv01_RateLimitBurst_AuthLoginAndAuthOtp_Enforces429JsonAndRetryAfter()
    {
        _fixture.AssertAvailable();

        using var factory = new SecurityHardeningWebApplicationFactory(_fixture);
        using var loginClient = factory.CreateClient();
        loginClient.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, "198.51.100.11");

        // Burst 15 consecutive POST /api/auth/login requests against 3 req / 60s policy
        for (var i = 1; i <= 15; i++)
        {
            var res = await loginClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest("nonexistent_adv01@example.com", "WrongPass123!"));

            if (i <= 3)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }
            else
            {
                await AssertRateLimitedResponseAsync(res, maxExpectedWindowSeconds: 60);
            }
        }

        // POST /api/auth/refresh shares the same "auth-login" bucket for this IP -> immediately 429
        var refreshRes = await loginClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest("dummy-refresh-token"));
        await AssertRateLimitedResponseAsync(refreshRes, maxExpectedWindowSeconds: 60);

        // Policy "auth-otp" is isolated from "auth-login" and enforces its own 2 req / 60s budget across OTP endpoints
        using var otpClient = factory.CreateClient();
        otpClient.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, "198.51.100.12");

        var forgot1 = await otpClient.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest("nobody_otp1@example.com"));
        Assert.Equal(HttpStatusCode.OK, forgot1.StatusCode);

        var reset2 = await otpClient.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest("nobody_otp1@example.com", "123456", "NewValidPass123!"));
        Assert.Equal(HttpStatusCode.BadRequest, reset2.StatusCode);

        var register3 = await otpClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("nobody_otp3@example.com", "nobody_otp3", "NewValidPass123!", "Otp 3"));
        await AssertRateLimitedResponseAsync(register3, maxExpectedWindowSeconds: 60);

        var verify4 = await otpClient.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest("nobody_otp3@example.com", "123456"));
        await AssertRateLimitedResponseAsync(verify4, maxExpectedWindowSeconds: 60);

        var resend5 = await otpClient.PostAsJsonAsync(
            "/api/auth/resend-email-verification",
            new ResendEmailVerificationRequest("nobody_otp3@example.com"));
        await AssertRateLimitedResponseAsync(resend5, maxExpectedWindowSeconds: 60);
    }

    [Fact]
    public async Task QA27_Adv02_IpSpoofingBypass_UntrustedXForwardedForIgnored_AndTrustedProxyHonoredWithForwardLimit()
    {
        _fixture.AssertAvailable();

        using var factory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["ReverseProxy:Enabled"] = "true",
                ["ReverseProxy:ForwardLimit"] = "1",
                ["ReverseProxy:KnownProxies:0"] = "172.18.0.10",
                ["RateLimiting:AuthLogin:PermitLimit"] = "3",
                ["RateLimiting:AuthLogin:WindowSeconds"] = "60"
            });

        using var client = factory.CreateClient();

        // 1. Direct attacker at untrusted public IP 203.0.113.50 exhausts 3 permits
        for (var i = 1; i <= 3; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest("spoof_target@example.com", "WrongPass123!"))
            };
            req.Headers.Add(SimulatedSocketIpHeader, "203.0.113.50");

            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // 2. Attacker rotates spoofed X-Forwarded-For headers on every request from untrusted IP 203.0.113.50 -> STILL 429!
        var spoofedForwardedHeaders = new[]
        {
            "8.8.8.8",
            "1.1.1.1",
            "8.8.8.8, 1.1.1.1",
            "9.9.9.9",
            "192.0.2.44"
        };

        foreach (var spoofedHeader in spoofedForwardedHeaders)
        {
            using var spoofReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest("spoof_target@example.com", "WrongPass123!"))
            };
            spoofReq.Headers.Add(SimulatedSocketIpHeader, "203.0.113.50");
            spoofReq.Headers.TryAddWithoutValidation("X-Forwarded-For", spoofedHeader);

            var spoofRes = await client.SendAsync(spoofReq);
            await AssertRateLimitedResponseAsync(spoofRes);
        }

        // 3. Trusted reverse proxy (172.18.0.10 in KnownProxies): Client A (198.51.100.77) exhausts 3 permits
        for (var i = 1; i <= 3; i++)
        {
            using var proxyReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest("proxy_client_a@example.com", "WrongPass123!"))
            };
            proxyReq.Headers.Add(SimulatedSocketIpHeader, "172.18.0.10");
            proxyReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.77");

            var proxyRes = await client.SendAsync(proxyReq);
            Assert.Equal(HttpStatusCode.Unauthorized, proxyRes.StatusCode);
        }

        // Client A attempts chained X-Forwarded-For spoofing ("6.6.6.6, 198.51.100.77") behind trusted Nginx:
        // ForwardLimit = 1 processes only the rightmost hop appended by Nginx (198.51.100.77), keeping Client A blocked 429!
        using (var chainedSpoofReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("proxy_client_a@example.com", "WrongPass123!"))
        })
        {
            chainedSpoofReq.Headers.Add(SimulatedSocketIpHeader, "172.18.0.10");
            chainedSpoofReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "6.6.6.6, 198.51.100.77");

            var chainedSpoofRes = await client.SendAsync(chainedSpoofReq);
            await AssertRateLimitedResponseAsync(chainedSpoofRes);
        }

        // Meanwhile Client B (198.51.100.88) arriving through the same trusted proxy 172.18.0.10 is NOT affected!
        using (var clientBReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("proxy_client_b@example.com", "WrongPass123!"))
        })
        {
            clientBReq.Headers.Add(SimulatedSocketIpHeader, "172.18.0.10");
            clientBReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.88");

            var clientBRes = await client.SendAsync(clientBReq);
            Assert.Equal(HttpStatusCode.Unauthorized, clientBRes.StatusCode);
        }
    }

    [Fact]
    public async Task QA27_Adv02b_KnownNetworksCidr_PropagatesTrustedClientIpToSqlAuditLogs_AndIgnoresOutsideSubnet()
    {
        _fixture.AssertAvailable();

        using var factory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["ReverseProxy:Enabled"] = "true",
                ["ReverseProxy:ForwardLimit"] = "1",
                ["ReverseProxy:KnownNetworks:0"] = "172.20.0.0/16",
                ["RateLimiting:AuthOtp:PermitLimit"] = "20"
            });

        // 1. Request arriving from inside trusted Docker bridge subnet 172.20.0.0/16 (172.20.5.9)
        var userViaTrustedNetwork = await RegisterAndVerifyUserAsync(factory, "cidrTrusted", "198.51.100.201");
        using var client = factory.CreateClient();

        using (var trustedForgotReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password")
        {
            Content = JsonContent.Create(new ForgotPasswordRequest(userViaTrustedNetwork.Email))
        })
        {
            trustedForgotReq.Headers.Add(SimulatedSocketIpHeader, "172.20.5.9");
            trustedForgotReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.210");

            var res = await client.SendAsync(trustedForgotReq);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var audit = await db.AuditLogs
                .AsNoTracking()
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync(a =>
                    a.ActorUserId == userViaTrustedNetwork.UserId
                    && a.Action == "AUTH_PASSWORD_RESET_REQUESTED");

            Assert.NotNull(audit);
            Assert.Equal("198.51.100.210", audit!.IpAddress);
        }

        // 2. Request arriving from outside 172.20.0.0/16 (e.g. 172.21.5.9) with spoofed X-Forwarded-For -> records raw peer IP 172.21.5.9!
        var userViaUntrustedNetwork = await RegisterAndVerifyUserAsync(factory, "cidrUntrusted", "198.51.100.202");
        using (var untrustedForgotReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password")
        {
            Content = JsonContent.Create(new ForgotPasswordRequest(userViaUntrustedNetwork.Email))
        })
        {
            untrustedForgotReq.Headers.Add(SimulatedSocketIpHeader, "172.21.5.9");
            untrustedForgotReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "8.8.8.8");

            var res = await client.SendAsync(untrustedForgotReq);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var audit = await db.AuditLogs
                .AsNoTracking()
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync(a =>
                    a.ActorUserId == userViaUntrustedNetwork.UserId
                    && a.Action == "AUTH_PASSWORD_RESET_REQUESTED");

            Assert.NotNull(audit);
            Assert.Equal("172.21.5.9", audit!.IpAddress);
        }
    }

    [Fact]
    public async Task QA27_Adv03_AuraIdEnumeration_PartitionsByUserId_DoesNotBlockOtherUserOnSameNatIp()
    {
        _fixture.AssertAvailable();

        using var factory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["RateLimiting:AuthOtp:PermitLimit"] = "20",
                ["RateLimiting:AuraLookup:PermitLimit"] = "4",
                ["RateLimiting:AuraLookup:WindowSeconds"] = "60"
            });

        // Register User A and User B sharing the exact same NAT/Wi-Fi IP 203.0.113.200
        const string sharedNatIp = "203.0.113.200";
        var userA = await RegisterAndVerifyUserAsync(factory, "auraA", sharedNatIp);
        var userB = await RegisterAndVerifyUserAsync(factory, "auraB", sharedNatIp);

        using var clientA = factory.CreateClient();
        clientA.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, sharedNatIp);
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);

        // User A blasts 30 Aura ID lookups in rapid succession
        for (var i = 1; i <= 30; i++)
        {
            var res = await clientA.GetAsync($"/api/users/by-aura/AURA-ZZZ{i:D3}");
            if (i <= 4)
            {
                Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
            }
            else
            {
                await AssertRateLimitedResponseAsync(res);
            }
        }

        // User B on the exact same NAT IP 203.0.113.200 can still look up User A's real Aura ID (200 OK)!
        using var clientB = factory.CreateClient();
        clientB.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, sharedNatIp);
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userB.AccessToken);

        var userBLookup = await clientB.GetAsync($"/api/users/by-aura/{userA.AuraId}");
        Assert.Equal(HttpStatusCode.OK, userBLookup.StatusCode);
        var lookupPayload = await userBLookup.Content.ReadFromJsonAsync<ApiResponse<AuraLookupResponse>>();
        Assert.True(lookupPayload?.IsSuccess);
        Assert.Equal(userA.AuraId, lookupPayload!.Data!.AuraId);
    }

    [Fact]
    public async Task QA27_Adv04_UploadFlooding_BlocksAt429BeforeWritingToDisk_LeavesZeroOrphanFiles()
    {
        _fixture.AssertAvailable();

        using var factory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["RateLimiting:AuthOtp:PermitLimit"] = "10",
                ["RateLimiting:FileUpload:PermitLimit"] = "3",
                ["RateLimiting:FileUpload:WindowSeconds"] = "60"
            });

        var uploader = await RegisterAndVerifyUserAsync(factory, "upload", "198.51.100.55");

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, "198.51.100.55");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uploader.AccessToken);

        Guid firstUploadedFileId = Guid.Empty;

        // First 3 uploads succeed (201 Created)
        for (var i = 1; i <= 3; i++)
        {
            using var form = BuildMultipartPngForm($"photo_{i}.png", "MemoryImage");
            var uploadRes = await client.PostAsync("/api/files", form);
            Assert.Equal(HttpStatusCode.Created, uploadRes.StatusCode);

            var body = await uploadRes.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>();
            Assert.NotNull(body?.Data);
            if (i == 1)
            {
                firstUploadedFileId = body!.Data!.Id;
            }
        }

        var filesOnDiskAfterValidUploads = Directory
            .GetFiles(factory.FileStorageRootPath, "*", SearchOption.AllDirectories)
            .Length;
        Assert.Equal(3, filesOnDiskAfterValidUploads);

        // Next 8 flooded uploads are rejected with 429 BEFORE touching disk or DB
        for (var i = 4; i <= 11; i++)
        {
            using var floodForm = BuildMultipartPngForm($"flood_{i}.png", "MemoryImage");
            var floodRes = await client.PostAsync("/api/files", floodForm);
            await AssertRateLimitedResponseAsync(floodRes);
        }

        var allDiskFilesAfterFlood = Directory
            .GetFiles(factory.FileStorageRootPath, "*", SearchOption.AllDirectories);
        Assert.Equal(3, allDiskFilesAfterFlood.Length);
        Assert.DoesNotContain(allDiskFilesAfterFlood, path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var dbFileCount = await db.Files.CountAsync(f => f.OwnerUserId == uploader.UserId);
            Assert.Equal(3, dbFileCount);
        }

        // Downloading existing file content (GET /api/files/{id}/content) remains unaffected (200 OK)
        var downloadRes = await client.GetAsync($"/api/files/{firstUploadedFileId:D}/content");
        Assert.Equal(HttpStatusCode.OK, downloadRes.StatusCode);
    }

    [Fact]
    public async Task QA27_Adv05_StorageFaultReadiness_Healthy200_MissingOrReadOnlyDirReturns503WhileLivenessStays200_ZeroPathLeak()
    {
        _fixture.AssertAvailable();

        // 1. Healthy baseline: both /api/health and /api/health/ready return 200 OK
        using (var healthyFactory = new SecurityHardeningWebApplicationFactory(_fixture))
        using (var healthyClient = healthyFactory.CreateClient())
        {
            var liveRes = await healthyClient.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, liveRes.StatusCode);

            var readyRes = await healthyClient.GetAsync("/api/health/ready");
            Assert.Equal(HttpStatusCode.OK, readyRes.StatusCode);

            var readyBody = await readyRes.Content.ReadFromJsonAsync<ApiResponse<ReadinessHealthResponse>>();
            Assert.NotNull(readyBody?.Data);
            Assert.True(readyBody!.IsSuccess);
            Assert.Equal(ReadinessHealthStatuses.Ready, readyBody.Data!.Status);
            Assert.Contains(readyBody.Data.Checks, c => c.Name == ReadinessCheckNames.Database && c.Status == ReadinessHealthStatuses.Healthy);
            Assert.Contains(readyBody.Data.Checks, c => c.Name == ReadinessCheckNames.FileStorage && c.Status == ReadinessHealthStatuses.Healthy);

            // Probe temp file must be cleaned up immediately
            Assert.Empty(Directory.GetFiles(healthyFactory.FileStorageRootPath, ".health-probe-*"));
        }

        // 2. Non-existent storage path -> /api/health returns 200 OK, /api/health/ready returns 503 with zero path/exception leak
        var missingStorageDir = Path.Combine(
            Path.GetTempPath(),
            $"DatingWeb_ConfidentialMissingPath_{Guid.NewGuid():N}");

        using (var missingDirFactory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["FileStorage:LocalRootPath"] = missingStorageDir
            }))
        using (var missingDirClient = missingDirFactory.CreateClient())
        {
            var liveRes = await missingDirClient.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, liveRes.StatusCode);

            var readyRes = await missingDirClient.GetAsync("/api/health/ready");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, readyRes.StatusCode);
            AssertSecurityHeadersPresent(readyRes);

            var rawJson = await readyRes.Content.ReadAsStringAsync();
            Assert.DoesNotContain("DatingWeb_ConfidentialMissingPath_", rawJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(missingStorageDir, rawJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Exception", rawJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("StackTrace", rawJson, StringComparison.OrdinalIgnoreCase);

            var parsed = await readyRes.Content.ReadFromJsonAsync<ApiResponse<ReadinessHealthResponse>>();
            Assert.NotNull(parsed?.Data);
            Assert.False(parsed!.IsSuccess);
            Assert.Equal(ReadinessHealthStatuses.Unhealthy, parsed.Data!.Status);
            Assert.Contains(parsed.Data.Checks, c => c.Name == ReadinessCheckNames.Database && c.Status == ReadinessHealthStatuses.Healthy);
            Assert.Contains(parsed.Data.Checks, c => c.Name == ReadinessCheckNames.FileStorage && c.Status == ReadinessHealthStatuses.Unhealthy);

            // Ensure readiness probe did NOT create the missing directory
            Assert.False(Directory.Exists(missingStorageDir));
        }

        // 3. Existing directory with write access denied (read-only mount simulation on Windows NTFS)
        if (OperatingSystem.IsWindows())
        {
            var readOnlyDir = Path.Combine(Path.GetTempPath(), $"DatingWeb_ReadOnlyMount_{Guid.NewGuid():N}");
            Directory.CreateDirectory(readOnlyDir);
            var currentIdentity = WindowsIdentity.GetCurrent().User;
            FileSystemAccessRule? denyRule = null;

            try
            {
                if (currentIdentity is not null)
                {
                    var dirInfo = new DirectoryInfo(readOnlyDir);
                    var security = dirInfo.GetAccessControl();
                    denyRule = new FileSystemAccessRule(
                        currentIdentity,
                        FileSystemRights.CreateFiles | FileSystemRights.WriteData,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Deny);
                    security.AddAccessRule(denyRule);
                    dirInfo.SetAccessControl(security);

                    using var roFactory = new SecurityHardeningWebApplicationFactory(
                        _fixture,
                        new Dictionary<string, string?>
                        {
                            ["FileStorage:LocalRootPath"] = readOnlyDir
                        });
                    using var roClient = roFactory.CreateClient();

                    var liveRes = await roClient.GetAsync("/api/health");
                    Assert.Equal(HttpStatusCode.OK, liveRes.StatusCode);

                    var readyRes = await roClient.GetAsync("/api/health/ready");
                    Assert.Equal(HttpStatusCode.ServiceUnavailable, readyRes.StatusCode);

                    var rawJson = await readyRes.Content.ReadAsStringAsync();
                    Assert.DoesNotContain("DatingWeb_ReadOnlyMount_", rawJson, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("UnauthorizedAccessException", rawJson, StringComparison.OrdinalIgnoreCase);
                }
            }
            finally
            {
                try
                {
                    if (denyRule is not null)
                    {
                        var dirInfo = new DirectoryInfo(readOnlyDir);
                        var security = dirInfo.GetAccessControl();
                        security.RemoveAccessRule(denyRule);
                        dirInfo.SetAccessControl(security);
                    }

                    if (Directory.Exists(readOnlyDir))
                    {
                        Directory.Delete(readOnlyDir, recursive: true);
                    }
                }
                catch
                {
                    // Best-effort ACL & temp folder cleanup
                }
            }
        }
    }

    [Fact]
    public async Task QA27_Adv06_SqlDownReadiness_Returns503Within4Seconds_ZeroSecretOrServerNameLeak()
    {
        _fixture.AssertAvailable();

        const string unreachableConnString =
            "Server=127.0.0.1,65431;Database=DatingWeb_SecretProdDb;User Id=sa;Password=TopSecretSqlPassword_Adv06!;Encrypt=False;Connect Timeout=15;";

        using var sqlDownFactory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["ReadinessHealth:DatabaseTimeoutSeconds"] = "3"
            },
            connectionStringOverride: unreachableConnString);

        using var client = sqlDownFactory.CreateClient();

        // Liveness still responds 200 OK immediately
        var liveSw = Stopwatch.StartNew();
        var liveRes = await client.GetAsync("/api/health");
        liveSw.Stop();
        Assert.Equal(HttpStatusCode.OK, liveRes.StatusCode);
        Assert.True(liveSw.Elapsed < TimeSpan.FromSeconds(2));

        // Readiness must return 503 within <= 4 seconds (3s timeout budget) and leak zero secrets
        var readySw = Stopwatch.StartNew();
        var readyRes = await client.GetAsync("/api/health/ready");
        readySw.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, readyRes.StatusCode);
        Assert.True(
            readySw.Elapsed <= TimeSpan.FromSeconds(4),
            $"Expected /api/health/ready to fail within <= 4s, but took {readySw.Elapsed.TotalSeconds:F2}s.");

        var rawBody = await readyRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("TopSecretSqlPassword_Adv06!", rawBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DatingWeb_SecretProdDb", rawBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("65431", rawBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", rawBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SqlException", rawBody, StringComparison.OrdinalIgnoreCase);

        var envelope = await readyRes.Content.ReadFromJsonAsync<ApiResponse<ReadinessHealthResponse>>();
        Assert.NotNull(envelope?.Data);
        Assert.False(envelope!.IsSuccess);
        Assert.Equal(ReadinessHealthStatuses.Unhealthy, envelope.Data!.Status);
        Assert.Contains(envelope.Data.Checks, c => c.Name == ReadinessCheckNames.Database && c.Status == ReadinessHealthStatuses.Unhealthy);
        Assert.Contains(envelope.Data.Checks, c => c.Name == ReadinessCheckNames.FileStorage && c.Status == ReadinessHealthStatuses.Healthy);
    }

    [Fact]
    public async Task QA27_Adv07_SecurityHeadersAcross200_401_404_429_KestrelNoServerHeader_ProdHstsAndDataProtection()
    {
        _fixture.AssertAvailable();

        using (var factory = new SecurityHardeningWebApplicationFactory(
            _fixture,
            new Dictionary<string, string?>
            {
                ["RateLimiting:AuthLogin:PermitLimit"] = "1",
                ["RateLimiting:AuthLogin:WindowSeconds"] = "60"
            }))
        {
            // Verify Kestrel options explicitly disable AddServerHeader
            var kestrelOptions = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;
            Assert.False(kestrelOptions.AddServerHeader);

            using var client = factory.CreateClient();
            client.DefaultRequestHeaders.Add(SimulatedSocketIpHeader, "198.51.100.120");

            // 200 OK
            var res200 = await client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, res200.StatusCode);
            AssertSecurityHeadersPresent(res200);

            // 401 Unauthorized
            var res401 = await client.GetAsync("/api/me");
            Assert.Equal(HttpStatusCode.Unauthorized, res401.StatusCode);
            AssertSecurityHeadersPresent(res401);

            // 404 NotFound
            var res404 = await client.GetAsync("/api/non-existent-endpoint-adv07");
            Assert.Equal(HttpStatusCode.NotFound, res404.StatusCode);
            AssertSecurityHeadersPresent(res404);

            // 429 TooManyRequests (1st request consumes permit -> 2nd triggers 429; also verify CORS exposes Retry-After)
            _ = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("hdr@example.com", "WrongPass123!"));
            using var cors429Req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest("hdr@example.com", "WrongPass123!"))
            };
            cors429Req.Headers.Add("Origin", "http://localhost:3000");
            var res429 = await client.SendAsync(cors429Req);
            Assert.Equal(HttpStatusCode.TooManyRequests, res429.StatusCode);
            AssertSecurityHeadersPresent(res429);
            Assert.True(res429.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposedHeaders));
            Assert.Contains("Retry-After", string.Join(",", exposedHeaders), StringComparison.OrdinalIgnoreCase);
        }

        // Production environment verification: HSTS behind trusted reverse proxy + DataProtection key persistence across restart
        var sharedProdDpKeysPath = Path.Combine(Path.GetTempPath(), $"DatingWeb_ProdKeys_Adv07_{Guid.NewGuid():N}");
        try
        {
            string ciphertext;

            using (var prodFactory1 = new SecurityHardeningWebApplicationFactory(
                _fixture,
                new Dictionary<string, string?>
                {
                    ["ReverseProxy:Enabled"] = "true",
                    ["ReverseProxy:ForwardLimit"] = "1",
                    ["ReverseProxy:KnownProxies:0"] = "172.18.0.10",
                    ["DataProtection:KeysPath"] = sharedProdDpKeysPath,
                    ["DataProtection:ApplicationName"] = "DatingWeb"
                },
                environmentName: Environments.Production))
            {
                using var prodClient = prodFactory1.CreateClient(new WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                    BaseAddress = new Uri("http://aura.datingweb.vn")
                });

                // Trusted Nginx forwards X-Forwarded-Proto: https -> ForwardedHeaders upgrades scheme -> UseHsts() emits Strict-Transport-Security!
                using var prodReq = new HttpRequestMessage(HttpMethod.Get, "/api/health");
                prodReq.Headers.Add(SimulatedSocketIpHeader, "172.18.0.10");
                prodReq.Headers.Add("X-Forwarded-Proto", "https");
                prodReq.Headers.Add("X-Forwarded-For", "198.51.100.250");

                var prodRes = await prodClient.SendAsync(prodReq);
                Assert.Equal(HttpStatusCode.OK, prodRes.StatusCode);
                AssertSecurityHeadersPresent(prodRes);
                Assert.True(
                    prodRes.Headers.Contains("Strict-Transport-Security"),
                    "Expected Strict-Transport-Security header in Production when scheme is HTTPS.");

                // Swagger must be disabled in Production
                using var swaggerReq = new HttpRequestMessage(HttpMethod.Get, "/swagger/v1/swagger.json");
                swaggerReq.Headers.Add(SimulatedSocketIpHeader, "172.18.0.10");
                swaggerReq.Headers.Add("X-Forwarded-Proto", "https");
                var swaggerRes = await prodClient.SendAsync(swaggerReq);
                Assert.Equal(HttpStatusCode.NotFound, swaggerRes.StatusCode);

                var protector1 = prodFactory1.Services
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("QA27.ProductionRestart");
                ciphertext = protector1.Protect("persisted-production-secret");
            }

            Assert.True(Directory.Exists(sharedProdDpKeysPath));
            Assert.NotEmpty(Directory.GetFiles(sharedProdDpKeysPath, "key-*.xml"));

            // Simulate container restart with a brand new Production WebApplicationFactory pointing to the same KeysPath
            using (var prodFactory2 = new SecurityHardeningWebApplicationFactory(
                _fixture,
                new Dictionary<string, string?>
                {
                    ["DataProtection:KeysPath"] = sharedProdDpKeysPath,
                    ["DataProtection:ApplicationName"] = "DatingWeb"
                },
                environmentName: Environments.Production))
            {
                var protector2 = prodFactory2.Services
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("QA27.ProductionRestart");
                var recovered = protector2.Unprotect(ciphertext);
                Assert.Equal("persisted-production-secret", recovered);
            }
        }
        finally
        {
            if (Directory.Exists(sharedProdDpKeysPath))
            {
                Directory.Delete(sharedProdDpKeysPath, recursive: true);
            }
        }
    }

    private static MultipartFormDataContent BuildMultipartPngForm(string fileName, string purpose)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ValidOnePixelPngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "File", fileName);
        form.Add(new StringContent(purpose), "Purpose");
        return form;
    }
}
