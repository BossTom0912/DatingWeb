using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Dashboard;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Dashboard;
using DatingWeb.Contracts.Profile;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class FilesRbacInvitationRateLimitCorsIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly byte[] ValidOnePixelPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private readonly SqlServerDatabaseFixture _fixture;

    public FilesRbacInvitationRateLimitCorsIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record TestAccount(Guid UserId, string Email, string Token, string AuraId);

    private sealed class ThrowingDashboardService : IDashboardService
    {
        public Task<ApplicationResult<DashboardResponse>> GetDashboardAsync(
            Guid userId,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("Simulated unhandled 500 failure for CORS verification.");
        }
    }

    private static async Task<TestAccount> RegisterAndLoginAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string prefix)
    {
        var unique = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{unique}@example.com";
        var username = $"{prefix}_{unique}";
        const string password = "StrongPassword@123!";

        var regResp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password, $"{prefix}_{unique}"));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var emailSender = (TestEmailSender)factory.Services.GetRequiredService<IEmailSender>();
        var otp = emailSender.GetLastVerificationCode(email);
        Assert.NotNull(otp);

        var verifyResp = await client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, otp));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var tokens = (await verifyResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var profile = (await meResp.Content.ReadFromJsonAsync<ApiResponse<CurrentProfileResponse>>())!.Data!;

        return new TestAccount(tokens.User.Id, email, tokens.AccessToken, profile.AuraId);
    }

    private static async Task<string> MintTokenWithPermissionsAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string roleCode,
        string[] permissions)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        return tokenService.GenerateAccessToken(user, user.UserName, [roleCode], permissions).AccessToken;
    }

    private static MultipartFormDataContent BuildMultipartPngForm(string fileName, string purpose)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ValidOnePixelPngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(purpose), "purpose");
        return form;
    }

    [Fact]
    public async Task DashboardController_And_FilesController_EnforceGranularRbacPolicies()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterAndLoginAsync(factory, client, "rbac");

        // 1. DashboardController requires AuthPolicies.CanUseUserApp
        var withoutUserAppToken = await MintTokenWithPermissionsAsync(
            factory,
            user.UserId,
            AuthRoles.Manager,
            [AuthPolicies.CanViewManagerDashboard]);

        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", withoutUserAppToken);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            var err = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            Assert.Equal(ErrorCodes.AuthPermissionRequired, err?.Errors.Single().Code);
        }

        // 2. FilesController enforces purpose-specific policy
        var onlyProfileToken = await MintTokenWithPermissionsAsync(
            factory,
            user.UserId,
            AuthRoles.User,
            [AuthPolicies.CanManageOwnProfile]);

        using (var avatarForm = BuildMultipartPngForm("av.png", "Avatar"))
        using (var avatarReq = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = avatarForm })
        {
            avatarReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", onlyProfileToken);
            var resp = await client.SendAsync(avatarReq);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        // Trailing slash /api/files/ also hits the upload path cleanly
        using (var trailingSlashForm = BuildMultipartPngForm("av-trailing.png", "Avatar"))
        using (var trailingSlashReq = new HttpRequestMessage(HttpMethod.Post, "/api/files/") { Content = trailingSlashForm })
        {
            trailingSlashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", onlyProfileToken);
            var resp = await client.SendAsync(trailingSlashReq);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        foreach (var deniedPurpose in new[] { "MemoryImage", "DatePlanCover", "CoupleHeroBackground", "SupportAttachment" })
        {
            using var deniedForm = BuildMultipartPngForm("x.png", deniedPurpose);
            using var deniedReq = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = deniedForm };
            deniedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", onlyProfileToken);
            var resp = await client.SendAsync(deniedReq);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            var err = await resp.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>();
            Assert.Equal(ErrorCodes.AuthPermissionRequired, err?.Errors.Single().Code);
        }

        // Support manager with ONLY CanManageSupportTickets can upload SupportAttachment, but not Avatar
        var supportManagerToken = await MintTokenWithPermissionsAsync(
            factory,
            user.UserId,
            AuthRoles.Manager,
            [AuthPolicies.CanManageSupportTickets]);

        using (var supportForm = BuildMultipartPngForm("ticket.png", "SupportAttachment"))
        using (var supportReq = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = supportForm })
        {
            supportReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supportManagerToken);
            var resp = await client.SendAsync(supportReq);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        using (var avForm = BuildMultipartPngForm("av2.png", "Avatar"))
        using (var avReq = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = avForm })
        {
            avReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supportManagerToken);
            var resp = await client.SendAsync(avReq);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
    }

    [Fact]
    public async Task CoupleInvitationsController_Send_EnforcesRateLimit429WithRetryAfter()
    {
        _fixture.AssertAvailable();

        using var baseFactory = new CustomWebApplicationFactory(_fixture);
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:AuthOtp:PermitLimit"] = "20",
                    ["RateLimiting:CoupleInvitations:PermitLimit"] = "2",
                    ["RateLimiting:CoupleInvitations:WindowSeconds"] = "60"
                });
            });
        });

        using var client = factory.CreateClient();
        var sender = await RegisterAndLoginAsync(factory, client, "inv_s1");
        var otherSender = await RegisterAndLoginAsync(factory, client, "inv_s2");

        // First 2 requests are permitted (business validation returns 404 for unknown Aura ID, not 429)
        for (var i = 0; i < 2; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sender.Token);
            req.Content = JsonContent.Create(new SendCoupleInvitationRequest("AURA-NOPE99", "hi"));
            var resp = await client.SendAsync(req);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, resp.StatusCode);
        }

        // 3rd request from same user is rate-limited with 429 COMMON_RATE_LIMITED + Retry-After
        using (var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations"))
        {
            blockedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sender.Token);
            blockedReq.Content = JsonContent.Create(new SendCoupleInvitationRequest("AURA-NOPE99", "hi"));
            var blockedResp = await client.SendAsync(blockedReq);
            Assert.Equal(HttpStatusCode.TooManyRequests, blockedResp.StatusCode);
            Assert.True(blockedResp.Headers.TryGetValues("Retry-After", out var retryAfter));
            Assert.True(int.TryParse(retryAfter.Single(), out var seconds) && seconds >= 1);

            var payload = await blockedResp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            Assert.NotNull(payload);
            Assert.False(payload!.IsSuccess);
            Assert.Equal(ErrorCodes.CommonRateLimited, payload.Errors.Single().Code);
        }

        // Different user partition is unaffected
        using (var otherReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations"))
        {
            otherReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", otherSender.Token);
            otherReq.Content = JsonContent.Create(new SendCoupleInvitationRequest("AURA-NOPE99", "hi"));
            var otherResp = await client.SendAsync(otherReq);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, otherResp.StatusCode);
        }
    }

    [Fact]
    public async Task UseExceptionHandler_500Response_RetainsCorsHeadersForAllowedOrigin()
    {
        _fixture.AssertAvailable();

        const string allowedOrigin = "https://cors-test.example.com";
        using var baseFactory = new CustomWebApplicationFactory(_fixture);
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Cors:AllowedOrigins:0"] = allowedOrigin
                });
            });
            builder.ConfigureServices(services =>
            {
                var descriptors = services.Where(d => d.ServiceType == typeof(IDashboardService)).ToList();
                foreach (var d in descriptors)
                {
                    services.Remove(d);
                }

                services.AddScoped<IDashboardService, ThrowingDashboardService>();
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var user = await RegisterAndLoginAsync(factory, client, "cors500");

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.Token);
        req.Headers.Add("Origin", allowedOrigin);

        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);

        Assert.True(resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var acaoValues));
        Assert.Equal(allowedOrigin, acaoValues.Single());
        Assert.True(resp.Headers.TryGetValues("Access-Control-Allow-Credentials", out var acacValues));
        Assert.Equal("true", acacValues.Single());

        var payload = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.NotNull(payload);
        Assert.False(payload!.IsSuccess);
        Assert.Equal(ErrorCodes.CommonUnexpectedError, payload.Errors.Single().Code);

        // Verify Kestrel global MaxRequestBodySize stays strictly capped at 2 MB while FormOptions ceiling is 51 MB
        using var scope = factory.Services.CreateScope();
        var kestrelOptions = scope.ServiceProvider.GetRequiredService<IOptions<KestrelServerOptions>>().Value;
        Assert.Equal(2L * 1024L * 1024L, kestrelOptions.Limits.MaxRequestBodySize);
        var formOptions = scope.ServiceProvider.GetRequiredService<IOptions<FormOptions>>().Value;
        Assert.Equal(51L * 1024L * 1024L, formOptions.MultipartBodyLengthLimit);
        var rateLimitingOptions = scope.ServiceProvider.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
        Assert.Equal(10, rateLimitingOptions.CoupleInvitations.PermitLimit);
        Assert.Equal(3600, rateLimitingOptions.CoupleInvitations.WindowSeconds);
    }
}
