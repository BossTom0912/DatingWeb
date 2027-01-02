using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using DatingWeb.Api.Controllers;
using DatingWeb.Api.Extensions;
using DatingWeb.Api.Middleware;
using DatingWeb.Api.Options;
using DatingWeb.Api.Services;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using AppDataProtectionOptions = DatingWeb.Api.Options.DataProtectionOptions;

namespace DatingWeb.UnitTests;

public class SecurityHardeningUnitTests
{
    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "DatingWeb.Api";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubReadinessHealthService : IReadinessHealthService
    {
        public bool NextIsReady { get; set; } = true;
        public ReadinessHealthResponse NextPayload { get; set; } = new(
            ReadinessHealthStatuses.Ready,
            DateTimeOffset.UtcNow,
            [
                new ReadinessHealthCheckItem(ReadinessCheckNames.Database, ReadinessHealthStatuses.Healthy),
                new ReadinessHealthCheckItem(ReadinessCheckNames.FileStorage, ReadinessHealthStatuses.Healthy)
            ]);

        public int CallCount { get; private set; }

        public Task<(bool IsReady, ReadinessHealthResponse Payload)> CheckReadinessAsync(CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult((NextIsReady, NextPayload));
        }
    }

    private static ServiceProvider BuildSecurityServiceProvider(
        Dictionary<string, string?> overrides,
        string? contentRootPath = null,
        string environmentName = "Production")
    {
        var baseSettings = new Dictionary<string, string?>
        {
            ["RateLimiting:Enabled"] = "true",
            ["RateLimiting:AuthLogin:PermitLimit"] = "10",
            ["RateLimiting:AuthLogin:WindowSeconds"] = "60",
            ["RateLimiting:AuthOtp:PermitLimit"] = "5",
            ["RateLimiting:AuthOtp:WindowSeconds"] = "60",
            ["RateLimiting:AuraLookup:PermitLimit"] = "15",
            ["RateLimiting:AuraLookup:WindowSeconds"] = "60",
            ["RateLimiting:FileUpload:PermitLimit"] = "20",
            ["RateLimiting:FileUpload:WindowSeconds"] = "60",
            ["ReverseProxy:Enabled"] = "true",
            ["ReverseProxy:ForwardLimit"] = "1",
            ["DataProtection:KeysPath"] = contentRootPath ?? Path.Combine(Path.GetTempPath(), $"DatingWeb_UnitDp_{Guid.NewGuid():N}"),
            ["DataProtection:ApplicationName"] = "DatingWeb",
            ["ReadinessHealth:DatabaseTimeoutSeconds"] = "3"
        };

        foreach (var kvp in overrides)
        {
            baseSettings[kvp.Key] = kvp.Value;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(baseSettings)
            .Build();

        var env = new StubHostEnvironment
        {
            EnvironmentName = environmentName,
            ContentRootPath = contentRootPath ?? Path.GetTempPath()
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(env);
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.Configure<FileStorageOptions>(opts =>
        {
            opts.LocalRootPath = Path.Combine(env.ContentRootPath, "Uploads");
        });
        services.AddDatingWebSecurityHardening(configuration, env);

        return services.BuildServiceProvider();
    }

    [Fact]
    public void OptionsValidation_ValidDefaultSettings_SucceedsForAllSecurityOptions()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"DatingWeb_SecOpts_{Guid.NewGuid():N}");
        try
        {
            using var sp = BuildSecurityServiceProvider([], tempRoot);

            var rateLimiting = sp.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
            Assert.True(rateLimiting.Enabled);
            Assert.Equal(10, rateLimiting.AuthLogin.PermitLimit);
            Assert.Equal(5, rateLimiting.AuthOtp.PermitLimit);
            Assert.Equal(15, rateLimiting.AuraLookup.PermitLimit);
            Assert.Equal(20, rateLimiting.FileUpload.PermitLimit);

            var reverseProxy = sp.GetRequiredService<IOptions<ReverseProxyOptions>>().Value;
            Assert.True(reverseProxy.Enabled);
            Assert.Equal(1, reverseProxy.ForwardLimit);

            var dataProtection = sp.GetRequiredService<IOptions<AppDataProtectionOptions>>().Value;
            Assert.Equal("DatingWeb", dataProtection.ApplicationName);

            var readiness = sp.GetRequiredService<IOptions<ReadinessHealthOptions>>().Value;
            Assert.Equal(3, readiness.DatabaseTimeoutSeconds);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("RateLimiting:AuthLogin:PermitLimit", "0")]
    [InlineData("RateLimiting:AuthLogin:WindowSeconds", "-5")]
    [InlineData("RateLimiting:AuthOtp:PermitLimit", "0")]
    [InlineData("RateLimiting:AuraLookup:WindowSeconds", "0")]
    [InlineData("RateLimiting:FileUpload:PermitLimit", "-1")]
    public void RateLimitingOptions_InvalidLimits_ThrowsOptionsValidationException(string key, string invalidValue)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"DatingWeb_BadRl_{Guid.NewGuid():N}");
        try
        {
            using var sp = BuildSecurityServiceProvider(
                new Dictionary<string, string?> { [key] = invalidValue },
                tempRoot);

            Assert.Throws<OptionsValidationException>(() =>
                _ = sp.GetRequiredService<IOptions<RateLimitingOptions>>().Value);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("ReverseProxy:ForwardLimit", "0")]
    [InlineData("ReverseProxy:ForwardLimit", "-1")]
    [InlineData("ReverseProxy:KnownProxies:0", "not-an-ip")]
    [InlineData("ReverseProxy:KnownProxies:0", "   ")]
    [InlineData("ReverseProxy:KnownNetworks:0", "172.16.0.0/33")]
    [InlineData("ReverseProxy:KnownNetworks:0", "172.16.0.0")]
    [InlineData("ReverseProxy:KnownNetworks:0", "fd00::/129")]
    public void ReverseProxyOptions_InvalidSettings_ThrowsOptionsValidationException(string key, string invalidValue)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"DatingWeb_BadProxy_{Guid.NewGuid():N}");
        try
        {
            using var sp = BuildSecurityServiceProvider(
                new Dictionary<string, string?> { [key] = invalidValue },
                tempRoot);

            Assert.Throws<OptionsValidationException>(() =>
                _ = sp.GetRequiredService<IOptions<ReverseProxyOptions>>().Value);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("DataProtection:KeysPath", "")]
    [InlineData("DataProtection:KeysPath", "   ")]
    [InlineData("DataProtection:ApplicationName", "")]
    public void DataProtectionOptions_BlankValues_ThrowsOptionsValidationException(string key, string invalidValue)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"DatingWeb_BadDp_{Guid.NewGuid():N}");
        try
        {
            using var sp = BuildSecurityServiceProvider(
                new Dictionary<string, string?> { [key] = invalidValue },
                tempRoot);

            Assert.Throws<OptionsValidationException>(() =>
                _ = sp.GetRequiredService<IOptions<AppDataProtectionOptions>>().Value);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("31")]
    public void ReadinessHealthOptions_OutOfRangeTimeout_ThrowsOptionsValidationException(string invalidTimeout)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"DatingWeb_BadReady_{Guid.NewGuid():N}");
        try
        {
            using var sp = BuildSecurityServiceProvider(
                new Dictionary<string, string?> { ["ReadinessHealth:DatabaseTimeoutSeconds"] = invalidTimeout },
                tempRoot);

            Assert.Throws<OptionsValidationException>(() =>
                _ = sp.GetRequiredService<IOptions<ReadinessHealthOptions>>().Value);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ConfigureForwardedHeaders_NeverLeavesKnownProxiesAndNetworksBothEmpty_AntiSpoofingInvariant()
    {
        var defaultReverseProxy = new ReverseProxyOptions
        {
            Enabled = true,
            ForwardLimit = 1,
            KnownProxies = [],
            KnownNetworks = []
        };

        var forwardedOptions = new ForwardedHeadersOptions();
        SecurityHardeningExtensions.ConfigureForwardedHeaders(forwardedOptions, defaultReverseProxy);

        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, forwardedOptions.ForwardedHeaders);
        Assert.Equal(1, forwardedOptions.ForwardLimit);
        Assert.NotEmpty(forwardedOptions.KnownProxies);
        Assert.Contains(IPAddress.Loopback, forwardedOptions.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, forwardedOptions.KnownProxies);

        // When explicit KnownProxies are configured, ONLY those proxies are trusted (no accidental wildcard).
        var customReverseProxy = new ReverseProxyOptions
        {
            Enabled = true,
            ForwardLimit = 2,
            KnownProxies = ["172.18.0.10"],
            KnownNetworks = ["10.20.0.0/16"]
        };

        var customForwarded = new ForwardedHeadersOptions();
        SecurityHardeningExtensions.ConfigureForwardedHeaders(customForwarded, customReverseProxy);

        Assert.Equal(2, customForwarded.ForwardLimit);
        Assert.DoesNotContain(IPAddress.Loopback, customForwarded.KnownProxies);
        Assert.Contains(IPAddress.Parse("172.18.0.10"), customForwarded.KnownProxies);
        Assert.NotEmpty(customForwarded.KnownNetworks);

        // When disabled, ForwardedHeaders.None is enforced.
        var disabledReverseProxy = new ReverseProxyOptions { Enabled = false };
        var disabledForwarded = new ForwardedHeadersOptions();
        SecurityHardeningExtensions.ConfigureForwardedHeaders(disabledForwarded, disabledReverseProxy);
        Assert.Equal(ForwardedHeaders.None, disabledForwarded.ForwardedHeaders);
    }

    [Fact]
    public void PartitionKeyResolvers_NormalizeIpv4MappedIpv6_AndPrioritizeAuthenticatedUserId()
    {
        var userId = Guid.NewGuid();

        var ctxMappedV6 = new DefaultHttpContext();
        ctxMappedV6.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.42").MapToIPv6();

        var ctxPureV4 = new DefaultHttpContext();
        ctxPureV4.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.42");

        Assert.Equal("ip:203.0.113.42", SecurityHardeningExtensions.ResolveClientIpPartitionKey(ctxMappedV6));
        Assert.Equal(
            SecurityHardeningExtensions.ResolveClientIpPartitionKey(ctxPureV4),
            SecurityHardeningExtensions.ResolveClientIpPartitionKey(ctxMappedV6));

        // Unauthenticated fallback to IP
        Assert.Equal("ip:203.0.113.42", SecurityHardeningExtensions.ResolveUserOrIpPartitionKey(ctxPureV4));

        // Authenticated principal with verified sub claim partitions by user:{guid}
        var claims = new[] { new Claim(JwtRegisteredClaimNames.Sub, userId.ToString("D")) };
        ctxPureV4.User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Bearer"));
        Assert.Equal($"user:{userId:D}", SecurityHardeningExtensions.ResolveUserOrIpPartitionKey(ctxPureV4));
    }

    [Fact]
    public async Task SecurityHeadersMiddleware_AppliesAllHardeningHeaders_AndStripsServerHeader()
    {
        var context = new DefaultHttpContext();
        context.Response.Headers["Server"] = "Kestrel";

        var middleware = new SecurityHeadersMiddleware(_ =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal("nosniff", context.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.Equal("DENY", context.Response.Headers["X-Frame-Options"].ToString());
        Assert.Equal("strict-origin-when-cross-origin", context.Response.Headers["Referrer-Policy"].ToString());
        Assert.Equal("geolocation=(), microphone=(), camera=()", context.Response.Headers["Permissions-Policy"].ToString());
        Assert.False(context.Response.Headers.ContainsKey("Server"));
    }

    [Fact]
    public void DataProtection_PersistsKeysToFileSystemInProduction_AndSurvivesRestart()
    {
        var keysDir = Path.Combine(Path.GetTempPath(), $"DatingWeb_ProdDpPersist_{Guid.NewGuid():N}");
        try
        {
            string protectedPayload;
            using (var host1 = BuildSecurityServiceProvider(
                new Dictionary<string, string?>
                {
                    ["DataProtection:KeysPath"] = keysDir,
                    ["DataProtection:ApplicationName"] = "DatingWeb"
                },
                keysDir,
                Environments.Production))
            {
                var protector1 = host1.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("C1-BE-02.RestartTest");
                protectedPayload = protector1.Protect("sensitive-session-state");
            }

            Assert.True(Directory.Exists(keysDir));
            Assert.NotEmpty(Directory.GetFiles(keysDir, "key-*.xml"));

            using (var host2 = BuildSecurityServiceProvider(
                new Dictionary<string, string?>
                {
                    ["DataProtection:KeysPath"] = keysDir,
                    ["DataProtection:ApplicationName"] = "DatingWeb"
                },
                keysDir,
                Environments.Production))
            {
                var protector2 = host2.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("C1-BE-02.RestartTest");
                var unprotected = protector2.Unprotect(protectedPayload);
                Assert.Equal("sensitive-session-state", unprotected);
            }
        }
        finally
        {
            if (Directory.Exists(keysDir))
            {
                Directory.Delete(keysDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ReadinessHealthService_AndHealthController_HandleHealthyAndFaultStates_WithoutLeakingSecretsOrPaths()
    {
        var tempStorageDir = Path.Combine(Path.GetTempPath(), $"DatingWeb_ReadyUnit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempStorageDir);

        try
        {
            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 7, 0, 0, TimeSpan.Zero));
            var env = new StubHostEnvironment { ContentRootPath = tempStorageDir };

            // 1. Healthy DB + Healthy Storage -> 200 OK Ready, probe file cleaned up
            var healthyServices = new ServiceCollection();
            healthyServices.AddDbContext<DatingWebDbContext>(o =>
                o.UseInMemoryDatabase($"ReadyDb_{Guid.NewGuid():N}"));
            await using var healthySp = healthyServices.BuildServiceProvider();

            var healthyChecker = new ReadinessHealthService(
                new DatabaseReadinessProbe(healthySp.GetRequiredService<IServiceScopeFactory>()),
                Options.Create(new FileStorageOptions { LocalRootPath = tempStorageDir }),
                Options.Create(new ReadinessHealthOptions { DatabaseTimeoutSeconds = 3 }),
                env,
                fakeTime,
                NullLogger<ReadinessHealthService>.Instance);

            var (isReady, readyPayload) = await healthyChecker.CheckReadinessAsync(CancellationToken.None);
            Assert.True(isReady);
            Assert.Equal(ReadinessHealthStatuses.Ready, readyPayload.Status);
            Assert.All(readyPayload.Checks, c => Assert.Equal(ReadinessHealthStatuses.Healthy, c.Status));
            Assert.Empty(Directory.GetFiles(tempStorageDir, ".health-probe-*"));

            // 2. Database throws exception containing sensitive password & server name + missing storage path -> 503 Unhealthy, 0 leak
            var secretMissingPath = Path.Combine(tempStorageDir, "SecretServerDiskPath_DoNotLeak");
            var brokenDbServices = new ServiceCollection();
            brokenDbServices.AddScoped<DatingWebDbContext>(_ =>
                throw new InvalidOperationException(
                    "Connection failed for Server=sql-prod-internal.corp;Database=DatingWebProd;Password=SuperSecretDbPass999!;"));
            await using var brokenSp = brokenDbServices.BuildServiceProvider();

            var brokenChecker = new ReadinessHealthService(
                new DatabaseReadinessProbe(brokenSp.GetRequiredService<IServiceScopeFactory>()),
                Options.Create(new FileStorageOptions { LocalRootPath = secretMissingPath }),
                Options.Create(new ReadinessHealthOptions { DatabaseTimeoutSeconds = 2 }),
                env,
                fakeTime,
                NullLogger<ReadinessHealthService>.Instance);

            var controller = new HealthController();

            // Liveness stays 200 OK without touching readiness dependencies
            var livenessResult = Assert.IsType<OkObjectResult>(controller.Get().Result);
            var livenessEnvelope = Assert.IsType<ApiResponse<HealthCheckResponse>>(livenessResult.Value);
            Assert.True(livenessEnvelope.IsSuccess);

            var readinessAction = await controller.GetReady(brokenChecker, CancellationToken.None);
            var objectResult = Assert.IsType<ObjectResult>(readinessAction.Result);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);

            var envelope = Assert.IsType<ApiResponse<ReadinessHealthResponse>>(objectResult.Value);
            Assert.False(envelope.IsSuccess);
            Assert.NotNull(envelope.Data);
            Assert.Equal(ReadinessHealthStatuses.Unhealthy, envelope.Data!.Status);
            Assert.Contains(envelope.Errors, e => e.Code == ErrorCodes.CommonServiceUnavailable);

            var serialized = JsonSerializer.Serialize(envelope);
            Assert.DoesNotContain("SuperSecretDbPass999!", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sql-prod-internal.corp", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SecretServerDiskPath_DoNotLeak", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("InvalidOperationException", serialized, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempStorageDir))
            {
                Directory.Delete(tempStorageDir, recursive: true);
            }
        }
    }
}
