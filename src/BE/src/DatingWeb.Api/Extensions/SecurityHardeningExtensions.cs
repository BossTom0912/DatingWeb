using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Threading.RateLimiting;
using DatingWeb.Api.Middleware;
using DatingWeb.Api.Options;
using DatingWeb.Api.Services;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using AppDataProtectionOptions = DatingWeb.Api.Options.DataProtectionOptions;
using AspNetDataProtectionOptions = Microsoft.AspNetCore.DataProtection.DataProtectionOptions;
using HttpOverridesIpNetwork = Microsoft.AspNetCore.HttpOverrides.IPNetwork;

namespace DatingWeb.Api.Extensions;

public static class SecurityHardeningExtensions
{
    public static IServiceCollection AddDatingWebSecurityHardening(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        // 1. Bind & ValidateOnStart for all C1-BE-02 options
        services.AddSingleton<IValidateOptions<RateLimitingOptions>, RateLimitingOptionsValidator>();
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<ReverseProxyOptions>, ReverseProxyOptionsValidator>();
        services.AddOptions<ReverseProxyOptions>()
            .Bind(configuration.GetSection(ReverseProxyOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<AppDataProtectionOptions>, DataProtectionOptionsValidator>();
        services.AddOptions<AppDataProtectionOptions>()
            .Bind(configuration.GetSection(AppDataProtectionOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<ReadinessHealthOptions>, ReadinessHealthOptionsValidator>();
        services.AddOptions<ReadinessHealthOptions>()
            .Bind(configuration.GetSection(ReadinessHealthOptions.SectionName))
            .ValidateOnStart();

        // 2. DataProtection key persistence across ALL environments (Development, Staging, Production)
        var initialDpOptions = configuration
            .GetSection(AppDataProtectionOptions.SectionName)
            .Get<AppDataProtectionOptions>() ?? new AppDataProtectionOptions();

        var dataProtectionBuilder = services.AddDataProtection();
        if (!string.IsNullOrWhiteSpace(initialDpOptions.ApplicationName))
        {
            dataProtectionBuilder.SetApplicationName(initialDpOptions.ApplicationName.Trim());
        }

        if (!string.IsNullOrWhiteSpace(initialDpOptions.KeysPath))
        {
            var initialBaseRoot = !string.IsNullOrWhiteSpace(environment?.ContentRootPath)
                ? environment.ContentRootPath
                : AppContext.BaseDirectory;
            var initialKeysPath = Path.IsPathRooted(initialDpOptions.KeysPath.Trim())
                ? Path.GetFullPath(initialDpOptions.KeysPath.Trim())
                : Path.GetFullPath(Path.Combine(initialBaseRoot, initialDpOptions.KeysPath.Trim()));
            Directory.CreateDirectory(initialKeysPath);
            dataProtectionBuilder.PersistKeysToFileSystem(new DirectoryInfo(initialKeysPath));
        }

        services.AddOptions<AspNetDataProtectionOptions>()
            .Configure<IOptions<AppDataProtectionOptions>>((dpOptions, appDpOptions) =>
            {
                dpOptions.ApplicationDiscriminator = appDpOptions.Value.ApplicationName.Trim();
            });

        services.AddOptions<KeyManagementOptions>()
            .Configure<IOptions<AppDataProtectionOptions>, IHostEnvironment, ILoggerFactory>(
                (keyOptions, appDpOptions, hostEnvironment, loggerFactory) =>
                {
                    var configuredKeysPath = appDpOptions.Value.KeysPath.Trim();
                    var contentRoot = !string.IsNullOrWhiteSpace(hostEnvironment.ContentRootPath)
                        ? hostEnvironment.ContentRootPath
                        : AppContext.BaseDirectory;

                    var resolvedKeysPath = Path.IsPathRooted(configuredKeysPath)
                        ? Path.GetFullPath(configuredKeysPath)
                        : Path.GetFullPath(Path.Combine(contentRoot, configuredKeysPath));

                    Directory.CreateDirectory(resolvedKeysPath);
                    keyOptions.XmlRepository = new FileSystemXmlRepository(
                        new DirectoryInfo(resolvedKeysPath),
                        loggerFactory);
                });

        // 3. Reverse Proxy ForwardedHeaders (strictly restricted to KnownProxies / KnownNetworks)
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<ReverseProxyOptions>>((forwardedOptions, reverseProxyAccessor) =>
            {
                ConfigureForwardedHeaders(forwardedOptions, reverseProxyAccessor.Value);
            });

        // 4. ASP.NET Core Rate Limiting (4 named policies, ApiResponse 429 + Retry-After)
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<RateLimitingOptions>>((limiterOptions, rateLimitAccessor) =>
            {
                ConfigureRateLimiter(limiterOptions, rateLimitAccessor.Value);
            });

        // 5. Deep Readiness Health Service
        services.AddScoped<IReadinessHealthService, ReadinessHealthService>();

        return services;
    }

    public static IApplicationBuilder UseDatingWebSecurityHeaders(this IApplicationBuilder app)
    {
        return app.UseMiddleware<SecurityHeadersMiddleware>();
    }

    public static void ConfigureForwardedHeaders(
        ForwardedHeadersOptions forwardedOptions,
        ReverseProxyOptions reverseProxy)
    {
        forwardedOptions.KnownProxies.Clear();
        forwardedOptions.KnownNetworks.Clear();
        forwardedOptions.RequireHeaderSymmetry = false;

        if (!reverseProxy.Enabled)
        {
            forwardedOptions.ForwardedHeaders = ForwardedHeaders.None;
            AddUniqueProxyWithDualStackMapping(forwardedOptions.KnownProxies, IPAddress.Loopback);
            AddUniqueProxyWithDualStackMapping(forwardedOptions.KnownProxies, IPAddress.IPv6Loopback);
            return;
        }

        forwardedOptions.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        forwardedOptions.ForwardLimit = reverseProxy.ForwardLimit;

        foreach (var rawProxy in reverseProxy.KnownProxies ?? [])
        {
            if (IPAddress.TryParse(rawProxy.Trim(), out var proxyIp))
            {
                AddUniqueProxyWithDualStackMapping(forwardedOptions.KnownProxies, proxyIp);
            }
        }

        foreach (var rawNetwork in reverseProxy.KnownNetworks ?? [])
        {
            if (ReverseProxyOptions.TryParseCidrNetwork(rawNetwork, out var prefixIp, out var prefixLength))
            {
                forwardedOptions.KnownNetworks.Add(new HttpOverridesIpNetwork(prefixIp, prefixLength));
                if (prefixIp.AddressFamily == AddressFamily.InterNetwork)
                {
                    // Dual-stack Linux/Docker sockets may represent IPv4 peers as ::ffff:x.x.x.x (/96 + prefixLength).
                    forwardedOptions.KnownNetworks.Add(new HttpOverridesIpNetwork(prefixIp.MapToIPv6(), 96 + prefixLength));
                }
            }
        }

        // CRITICAL SECURITY INVARIANT:
        // In ASP.NET Core ForwardedHeadersMiddleware, leaving BOTH KnownProxies and KnownNetworks empty
        // disables proxy IP verification and trusts X-Forwarded-For from ANY public IP.
        // When no external proxy is configured, restrict trust strictly to local loopback.
        if (forwardedOptions.KnownProxies.Count == 0 && forwardedOptions.KnownNetworks.Count == 0)
        {
            AddUniqueProxyWithDualStackMapping(forwardedOptions.KnownProxies, IPAddress.Loopback);
            AddUniqueProxyWithDualStackMapping(forwardedOptions.KnownProxies, IPAddress.IPv6Loopback);
        }
    }

    public static void ConfigureRateLimiter(
        RateLimiterOptions limiterOptions,
        RateLimitingOptions appOptions)
    {
        limiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        limiterOptions.OnRejected = async (context, cancellationToken) =>
        {
            var retryAfterSeconds = ResolveRetryAfterSeconds(context, appOptions);
            var response = context.HttpContext.Response;

            response.StatusCode = StatusCodes.Status429TooManyRequests;
            response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            response.ContentType = "application/json";

            var message = $"Too many requests. Please retry after {retryAfterSeconds} seconds.";
            var payload = ApiResponse<object>.Failure(
                message,
                [new ApiError(
                    ErrorCodes.CommonRateLimited,
                    message,
                    Details: new { retryAfterSeconds })]);

            await response.WriteAsJsonAsync(payload, cancellationToken);
        };

        limiterOptions.AddPolicy(RateLimitingPolicies.AuthLogin, httpContext =>
            BuildFixedWindowPartition(
                appOptions.Enabled,
                $"{RateLimitingPolicies.AuthLogin}:{ResolveClientIpPartitionKey(httpContext)}",
                appOptions.AuthLogin));

        limiterOptions.AddPolicy(RateLimitingPolicies.AuthOtp, httpContext =>
            BuildFixedWindowPartition(
                appOptions.Enabled,
                $"{RateLimitingPolicies.AuthOtp}:{ResolveClientIpPartitionKey(httpContext)}",
                appOptions.AuthOtp));

        limiterOptions.AddPolicy(RateLimitingPolicies.AuraLookup, httpContext =>
            BuildFixedWindowPartition(
                appOptions.Enabled,
                $"{RateLimitingPolicies.AuraLookup}:{ResolveUserOrIpPartitionKey(httpContext)}",
                appOptions.AuraLookup));

        limiterOptions.AddPolicy(RateLimitingPolicies.FileUpload, httpContext =>
            BuildFixedWindowPartition(
                appOptions.Enabled,
                $"{RateLimitingPolicies.FileUpload}:{ResolveUserOrIpPartitionKey(httpContext)}",
                appOptions.FileUpload));

        limiterOptions.AddPolicy(RateLimitingPolicies.CoupleInvitations, httpContext =>
            BuildFixedWindowPartition(
                appOptions.Enabled,
                $"{RateLimitingPolicies.CoupleInvitations}:{ResolveUserOrIpPartitionKey(httpContext)}",
                appOptions.CoupleInvitations));
    }

    public static string ResolveClientIpPartitionKey(HttpContext httpContext)
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return "ip:unknown";
        }

        var normalized = remoteIp.IsIPv4MappedToIPv6
            ? remoteIp.MapToIPv4()
            : remoteIp;

        return $"ip:{normalized}";
    }

    public static string ResolveUserOrIpPartitionKey(HttpContext httpContext)
    {
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var rawUserId = httpContext.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (Guid.TryParse(rawUserId, out var userId))
            {
                return $"user:{userId:D}";
            }
        }

        return ResolveClientIpPartitionKey(httpContext);
    }

    private static RateLimitPartition<string> BuildFixedWindowPartition(
        bool enabled,
        string partitionKey,
        RateLimitPolicyRuleOptions rule)
    {
        if (!enabled)
        {
            return RateLimitPartition.GetNoLimiter("disabled");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rule.PermitLimit,
                Window = TimeSpan.FromSeconds(rule.WindowSeconds),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    private static int ResolveRetryAfterSeconds(OnRejectedContext context, RateLimitingOptions appOptions)
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            && retryAfter > TimeSpan.Zero)
        {
            return Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        }

        var policyName = context.HttpContext.GetEndpoint()?
            .Metadata
            .GetMetadata<EnableRateLimitingAttribute>()?
            .PolicyName;

        var fallbackWindow = policyName switch
        {
            RateLimitingPolicies.AuthLogin => appOptions.AuthLogin.WindowSeconds,
            RateLimitingPolicies.AuthOtp => appOptions.AuthOtp.WindowSeconds,
            RateLimitingPolicies.AuraLookup => appOptions.AuraLookup.WindowSeconds,
            RateLimitingPolicies.FileUpload => appOptions.FileUpload.WindowSeconds,
            RateLimitingPolicies.CoupleInvitations => appOptions.CoupleInvitations.WindowSeconds,
            _ => 60
        };

        return Math.Max(1, fallbackWindow);
    }

    private static void AddUniqueProxyWithDualStackMapping(IList<IPAddress> list, IPAddress ipAddress)
    {
        var canonical = ipAddress.IsIPv4MappedToIPv6
            ? ipAddress.MapToIPv4()
            : ipAddress;

        if (!list.Contains(canonical))
        {
            list.Add(canonical);
        }

        if (canonical.AddressFamily == AddressFamily.InterNetwork)
        {
            var mappedV6 = canonical.MapToIPv6();
            if (!list.Contains(mappedV6))
            {
                list.Add(mappedV6);
            }
        }
    }
}
