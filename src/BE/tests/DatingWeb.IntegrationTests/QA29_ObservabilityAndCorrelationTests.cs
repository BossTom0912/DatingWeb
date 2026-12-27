using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA29_ObservabilityAndCorrelationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const string ThrowTestRoute = "/api/health/ready";
    private const string SimulatedSqlSecret = "SimulatedSqlSecret_999_Password=NeverLeakMe";
    private const string TestCorsOrigin = "https://app.example.com";

    private readonly SqlServerDatabaseFixture _fixture;

    public QA29_ObservabilityAndCorrelationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed class CapturingLogEventSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent)
        {
            Events.Enqueue(logEvent);
        }

        public void Clear()
        {
            while (Events.TryDequeue(out _))
            {
            }
        }

        public LogEvent[] Snapshot() => Events.ToArray();

        public string SerializeAllForLeakAudit()
        {
            var formatter = new CompactJsonFormatter();
            var sb = new StringBuilder();
            using var writer = new StringWriter(sb);

            foreach (var logEvent in Events)
            {
                formatter.Format(logEvent, writer);
                sb.AppendLine(logEvent.RenderMessage());
                if (logEvent.Exception is not null)
                {
                    sb.AppendLine(logEvent.Exception.ToString());
                }
            }

            return sb.ToString();
        }
    }

    private sealed class ThrowingReadinessHealthService : DatingWeb.Api.Services.IReadinessHealthService
    {
        public Task<(bool IsReady, ReadinessHealthResponse Payload)> CheckReadinessAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException($"Database failure: {SimulatedSqlSecret}");
        }
    }

    private sealed class ObservabilityWebApplicationFactory : CustomWebApplicationFactory
    {
        private readonly string? _environmentName;
        private readonly Dictionary<string, string?> _configOverrides;
        private readonly bool _registerThrowingRoute;

        public CapturingLogEventSink LogSink { get; } = new();

        public ObservabilityWebApplicationFactory(
            SqlServerDatabaseFixture dbFixture,
            string? environmentName = null,
            Dictionary<string, string?>? configOverrides = null,
            bool registerThrowingRoute = false)
            : base(dbFixture)
        {
            _environmentName = environmentName;
            _configOverrides = configOverrides ?? [];
            _registerThrowingRoute = registerThrowingRoute;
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
                    ["Cors:AllowedOrigins:0"] = TestCorsOrigin,
                    ["RateLimiting:Enabled"] = "false"
                };

                foreach (var kvp in _configOverrides)
                {
                    settings[kvp.Key] = kvp.Value;
                }

                config.AddInMemoryCollection(settings);
            });

            builder.ConfigureServices(services =>
            {
                services.AddSingleton<ILogEventSink>(LogSink);

                if (_registerThrowingRoute)
                {
                    var descriptors = services
                        .Where(d => d.ServiceType == typeof(DatingWeb.Api.Services.IReadinessHealthService))
                        .ToList();
                    foreach (var descriptor in descriptors)
                    {
                        services.Remove(descriptor);
                    }
                    services.AddSingleton<DatingWeb.Api.Services.IReadinessHealthService, ThrowingReadinessHealthService>();
                }
            });
        }
    }

    private static string? GetScalarProperty(LogEvent logEvent, string name)
    {
        if (logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue scalar)
        {
            return scalar.Value?.ToString();
        }
        return null;
    }

    private static bool IsRequestLog(LogEvent logEvent, string requestPath)
    {
        return logEvent.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal)
            && GetScalarProperty(logEvent, "RequestPath") == requestPath;
    }

    private static string GetSingleCorrelationHeader(HttpResponseMessage response)
    {
        Assert.True(
            response.Headers.TryGetValues(CorrelationIdConstants.HeaderName, out var values),
            $"Response missing '{CorrelationIdConstants.HeaderName}' header.");
        return Assert.Single(values);
    }

    private static async Task<(Guid UserId, string Email, string UserName, string DisplayName, string AccessToken, string RefreshToken, string VerificationOtp)>
        RegisterAndVerifyAsync(
            HttpClient client,
            ObservabilityWebApplicationFactory factory,
            string prefix,
            string password)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{suffix}@example.com";
        var userName = $"{prefix}_{suffix}";
        var displayName = $"QA29 Display {suffix}";

        var regResponse = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, userName, password, displayName));
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        var otp = factory.EmailSender.GetLastVerificationCode(email);
        Assert.False(string.IsNullOrWhiteSpace(otp));

        var verifyResponse = await client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, otp!));
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        var apiResp = await verifyResponse.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.NotNull(apiResp?.Data);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        var userId = await db.Users
            .Where(u => u.Email == email)
            .Select(u => u.Id)
            .SingleAsync();

        return (userId, email, userName, displayName, apiResp!.Data!.AccessToken, apiResp.Data.RefreshToken, otp!);
    }

    [Fact]
    public async Task QA29_ValidCorrelationId_ThreeWaySync_Header_Serilog_And_AuditLog()
    {
        await using var factory = new ObservabilityWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        const string initialPwd = "Qa29Init!Pass123";
        const string newPwd = "Qa29Next!Pass456";
        var user = await RegisterAndVerifyAsync(client, factory, "qa29sync", initialPwd);

        factory.LogSink.Clear();
        var expectedCorrelationId = Guid.NewGuid();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        request.Headers.Add(CorrelationIdConstants.HeaderName, expectedCorrelationId.ToString("D"));
        request.Content = JsonContent.Create(new ChangePasswordRequest(initialPwd, newPwd));

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // 1. HTTP Response header matches sent CorrelationId
        Assert.Equal(expectedCorrelationId.ToString("D"), GetSingleCorrelationHeader(response));

        // 2. AuditLog in SQL Server matches sent CorrelationId
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var audit = await db.AuditLogs
                .Where(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_CHANGED")
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync();

            Assert.NotNull(audit);
            Assert.Equal(expectedCorrelationId, audit!.CorrelationId);
        }

        // 3. Serilog request log carries matching CorrelationId, UserId, Method, Path (and NO email/name)
        var reqLog = Assert.Single(factory.LogSink.Snapshot(), e =>
            IsRequestLog(e, "/api/auth/change-password"));

        Assert.Equal(LogEventLevel.Information, reqLog.Level);
        Assert.Equal(expectedCorrelationId.ToString("D"), GetScalarProperty(reqLog, "CorrelationId"));
        Assert.Equal(user.UserId.ToString("D"), GetScalarProperty(reqLog, "UserId"));
        Assert.Equal("POST", GetScalarProperty(reqLog, "RequestMethod"));
        Assert.DoesNotContain(user.Email, reqLog.RenderMessage(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(user.UserName, reqLog.RenderMessage(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(user.DisplayName, reqLog.RenderMessage(), StringComparison.OrdinalIgnoreCase);
        Assert.False(reqLog.Properties.ContainsKey("Email"));
        Assert.False(reqLog.Properties.ContainsKey("UserName"));
        Assert.False(reqLog.Properties.ContainsKey("DisplayName"));
    }

    [Fact]
    public async Task QA29_InvalidOversizedAndEmptyCorrelationIds_RejectedAndReplaced_WithValidGuid()
    {
        await using var factory = new ObservabilityWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterAndVerifyAsync(client, factory, "qa29bad", "Qa29Bad!Pass123");

        var invalidHeaders = new[]
        {
            "not-a-valid-guid",
            new string('X', 2000),
            Guid.Empty.ToString("D")
        };

        for (var i = 0; i < invalidHeaders.Length; i++)
        {
            var invalid = invalidHeaders[i];
            factory.LogSink.Clear();

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password");
            request.Headers.Add(CorrelationIdConstants.HeaderName, invalid);
            request.Content = JsonContent.Create(new ForgotPasswordRequest(user.Email));

            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var returnedHeader = GetSingleCorrelationHeader(response);
            Assert.True(Guid.TryParse(returnedHeader, out var generatedGuid));
            Assert.NotEqual(Guid.Empty, generatedGuid);
            Assert.NotEqual(invalid, returnedHeader);

            // Verify Serilog never recorded the invalid/oversized value and uses the generated Guid
            var serialized = factory.LogSink.SerializeAllForLeakAudit();
            Assert.DoesNotContain(invalid, serialized, StringComparison.Ordinal);

            var reqLog = Assert.Single(factory.LogSink.Snapshot(), e =>
                IsRequestLog(e, "/api/auth/forgot-password"));
            Assert.Equal(generatedGuid.ToString("D"), GetScalarProperty(reqLog, "CorrelationId"));

            // Verify AuditLog on SQL Server matches the generated Guid
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
                var audit = await db.AuditLogs
                    .Where(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_RESET_REQUESTED")
                    .OrderByDescending(a => a.CreatedAt)
                    .FirstOrDefaultAsync();

                Assert.NotNull(audit);
                Assert.Equal(generatedGuid, audit!.CorrelationId);
            }

            // Advance FakeTime past resend cooldown (60s) before the next forgot-password request
            if (i < invalidHeaders.Length - 1)
            {
                factory.FakeTime.Advance(TimeSpan.FromSeconds(61));
            }
        }
    }

    [Fact]
    public async Task QA29_MissingCorrelationId_GeneratesValidGuid_ThreeWaySync()
    {
        await using var factory = new ObservabilityWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterAndVerifyAsync(client, factory, "qa29miss", "Qa29Miss!Pass123");
        factory.LogSink.Clear();

        var response = await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(user.Email));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var returnedHeader = GetSingleCorrelationHeader(response);
        Assert.True(Guid.TryParse(returnedHeader, out var generatedGuid));
        Assert.NotEqual(Guid.Empty, generatedGuid);
        Assert.Equal(generatedGuid.ToString("D"), returnedHeader);

        var reqLog = Assert.Single(factory.LogSink.Snapshot(), e =>
            IsRequestLog(e, "/api/auth/forgot-password"));
        Assert.Equal(generatedGuid.ToString("D"), GetScalarProperty(reqLog, "CorrelationId"));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        var audit = await db.AuditLogs
            .Where(a => a.ActorUserId == user.UserId && a.Action == "AUTH_PASSWORD_RESET_REQUESTED")
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync();

        Assert.NotNull(audit);
        Assert.Equal(generatedGuid, audit!.CorrelationId);
    }

    [Fact]
    public async Task QA29_SecretNonLeakage_Login_ResetPassword_And_SignalRQueryToken()
    {
        await using var factory = new ObservabilityWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        const string initialPassword = "ObsPwd!Secret98765";
        const string resetPassword = "NewObsPwd!Secret43210";
        const string signalRQueryToken = "SECRET_JWT_123";

        // 1. Register & Verify
        var user = await RegisterAndVerifyAsync(client, factory, "qa29sec", initialPassword);

        // 2. Login
        var loginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(user.Email, initialPassword));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var loginData = (await loginResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        // 3. Forgot password + Reset password
        var forgotResp = await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(user.Email));
        Assert.Equal(HttpStatusCode.OK, forgotResp.StatusCode);

        var resetOtp = factory.EmailSender.GetLastPasswordResetCode(user.Email);
        Assert.False(string.IsNullOrWhiteSpace(resetOtp));

        var resetResp = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(user.Email, resetOtp!, resetPassword));
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        // 4. SignalR hub connect & negotiate with ?access_token=SECRET_JWT_123
        var hubResp = await client.GetAsync($"/hubs/couple-sync?access_token={signalRQueryToken}");
        Assert.NotNull(hubResp);
        var negotiateResp = await client.PostAsync(
            $"/hubs/couple-sync/negotiate?negotiateVersion=1&access_token={signalRQueryToken}",
            content: null);
        Assert.NotNull(negotiateResp);

        // 5. Authenticated endpoint to confirm UserId is enriched without Email/Name
        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", loginData.AccessToken);
        var meResp = await client.SendAsync(meReq);
        // After reset-password, old session token may be revoked (401) — login with new password to test valid 200 auth log
        if (meResp.StatusCode != HttpStatusCode.OK)
        {
            var reloginResp = await client.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(user.Email, resetPassword));
            Assert.Equal(HttpStatusCode.OK, reloginResp.StatusCode);
            var reloginData = (await reloginResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

            using var meReq2 = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
            meReq2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", reloginData.AccessToken);
            meResp = await client.SendAsync(meReq2);
            Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

            // Assert new access/refresh tokens never leak either
            var allLogsWithRelogin = factory.LogSink.SerializeAllForLeakAudit();
            Assert.DoesNotContain(reloginData.AccessToken, allLogsWithRelogin, StringComparison.Ordinal);
            Assert.DoesNotContain(reloginData.RefreshToken, allLogsWithRelogin, StringComparison.Ordinal);
        }

        // Audit ALL captured Serilog events (Compact JSON + rendered messages + exceptions)
        var allLogs = factory.LogSink.SerializeAllForLeakAudit();
        var forbiddenSecrets = new[]
        {
            initialPassword,
            resetPassword,
            user.VerificationOtp,
            resetOtp!,
            signalRQueryToken,
            "access_token=",
            user.AccessToken,
            user.RefreshToken,
            loginData.AccessToken,
            loginData.RefreshToken
        };

        foreach (var secret in forbiddenSecrets)
        {
            Assert.DoesNotContain(secret, allLogs, StringComparison.Ordinal);
        }

        // SignalR RequestPath is logged WITHOUT query string
        var hubLog = Assert.Single(factory.LogSink.Snapshot(), e =>
            IsRequestLog(e, "/hubs/couple-sync"));
        Assert.DoesNotContain("access_token", hubLog.RenderMessage(), StringComparison.OrdinalIgnoreCase);

        // Authenticated /api/auth/me request logs UserId without Email/UserName/DisplayName
        var meLog = factory.LogSink.Snapshot().Last(e =>
            IsRequestLog(e, "/api/auth/me")
            && GetScalarProperty(e, "StatusCode") == "200");
        Assert.Equal(user.UserId.ToString("D"), GetScalarProperty(meLog, "UserId"));
        var meJson = new StringBuilder();
        using (var sw = new StringWriter(meJson))
        {
            new CompactJsonFormatter().Format(meLog, sw);
        }
        var meJsonStr = meJson.ToString();
        Assert.DoesNotContain(user.Email, meJsonStr, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(user.UserName, meJsonStr, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(user.DisplayName, meJsonStr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task QA29_Cors_ExposesCorrelationIdAndCacheLookup()
    {
        await using var factory = new ObservabilityWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Add("Origin", TestCorsOrigin);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(
            response.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposeValues),
            "CORS response missing Access-Control-Expose-Headers header.");

        var exposedHeaders = exposeValues
            .SelectMany(v => v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("X-Cache-Lookup", exposedHeaders);
        Assert.Contains("X-Correlation-Id", exposedHeaders);
        Assert.Contains("Retry-After", exposedHeaders);
    }

    [Fact]
    public async Task QA29_HealthEndpoint_SuppressedAtDefaultInformation_AndLoggedAtVerbose()
    {
        // Default appsettings (MinimumLevel:Default = Information) suppresses GET /api/health
        await using (var defaultFactory = new ObservabilityWebApplicationFactory(_fixture))
        {
            using var client = defaultFactory.CreateClient();
            defaultFactory.LogSink.Clear();

            var response = await client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(Guid.TryParse(GetSingleCorrelationHeader(response), out _));

            Assert.DoesNotContain(defaultFactory.LogSink.Snapshot(), e =>
                IsRequestLog(e, "/api/health"));
        }

        // Overriding MinimumLevel:Default = Verbose proves GET /api/health is routed to Verbose
        await using (var verboseFactory = new ObservabilityWebApplicationFactory(
            _fixture,
            configOverrides: new Dictionary<string, string?>
            {
                ["Serilog:MinimumLevel:Default"] = "Verbose"
            }))
        {
            using var client = verboseFactory.CreateClient();
            verboseFactory.LogSink.Clear();

            var response = await client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var corrHeader = GetSingleCorrelationHeader(response);

            var healthLog = Assert.Single(verboseFactory.LogSink.Snapshot(), e =>
                IsRequestLog(e, "/api/health"));
            Assert.Equal(LogEventLevel.Verbose, healthLog.Level);
            Assert.Equal(corrHeader, GetScalarProperty(healthLog, "CorrelationId"));
        }
    }

    [Fact]
    public async Task QA29_ExceptionHandler_ReturnsSafe500ApiResponse_WithCorrelationId_AndLogsException()
    {
        await using var factory = new ObservabilityWebApplicationFactory(
            _fixture,
            registerThrowingRoute: true);
        using var client = factory.CreateClient();
        factory.LogSink.Clear();

        var expectedCorrelationId = Guid.NewGuid();
        const string querySecret = "EXC_QUERY_SECRET_777";

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ThrowTestRoute}?token={querySecret}");
        request.Headers.Add(CorrelationIdConstants.HeaderName, expectedCorrelationId.ToString("D"));

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(expectedCorrelationId.ToString("D"), GetSingleCorrelationHeader(response));

        var rawBody = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(SimulatedSqlSecret, rawBody, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", rawBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowingReadinessHealthService", rawBody, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", rawBody, StringComparison.Ordinal);

        var apiResp = JsonSerializer.Deserialize<ApiResponse<object>>(rawBody, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
        Assert.NotNull(apiResp);
        Assert.False(apiResp!.IsSuccess);
        Assert.Equal("An unexpected error occurred.", apiResp.Message);
        Assert.NotNull(apiResp.Errors);
        Assert.Contains(apiResp.Errors!, e => e.Code == ErrorCodes.CommonUnexpectedError);

        // Exception handler log carries the full exception AND matching CorrelationId, without query string secret
        var exLog = Assert.Single(factory.LogSink.Snapshot(), e =>
            e.Level == LogEventLevel.Error
            && GetScalarProperty(e, "SourceContext") == "DatingWeb.Api.ExceptionHandler");
        Assert.Equal(expectedCorrelationId.ToString("D"), GetScalarProperty(exLog, "CorrelationId"));
        Assert.NotNull(exLog.Exception);
        Assert.IsType<InvalidOperationException>(exLog.Exception);
        Assert.DoesNotContain(querySecret, factory.LogSink.SerializeAllForLeakAudit(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task QA29_ProductionEnvironment_BootsWithSerilog_AndPreservesCorrelationId()
    {
        await using var factory = new ObservabilityWebApplicationFactory(
            _fixture,
            environmentName: "Production");
        using var client = factory.CreateClient();

        var expectedCorrelationId = Guid.NewGuid();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Add(CorrelationIdConstants.HeaderName, expectedCorrelationId.ToString("D"));

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedCorrelationId.ToString("D"), GetSingleCorrelationHeader(response));

        // Verify /api/health request log is suppressed in Production default Information level
        Assert.DoesNotContain(factory.LogSink.Snapshot(), e =>
            IsRequestLog(e, "/api/health"));
    }
}
