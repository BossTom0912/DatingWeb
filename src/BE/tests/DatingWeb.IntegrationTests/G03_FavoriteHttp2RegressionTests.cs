using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DatingWeb.Api.Controllers;
using DatingWeb.Api.Extensions;
using DatingWeb.Api.Services;
using DatingWeb.Application;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Memories;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class G03_FavoriteHttp2RegressionTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const string TestJwtKey = "SuperSecretHttp2RegressionKeyMustBeLongEnough1234567890!";
    private const string TestJwtIssuer = "DatingWeb.Http2RegressionTests";
    private const string TestJwtAudience = "DatingWeb.Http2RegressionTests";

    private readonly SqlServerDatabaseFixture _fixture;

    public G03_FavoriteHttp2RegressionTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record ObservedFavoriteRequest(
        string Protocol,
        long? ContentLength,
        bool HasTransferEncoding,
        bool? CanHaveBody);

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public async Task ToggleFavorite_RealKestrelHttp2_UnknownLengthAndExplicitAndEmptyAndMalformedBodies_BehavesCorrectly()
    {
        _fixture.AssertAvailable();

        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"DatingWeb_Http2Reg_{Guid.NewGuid():N}");
        var observedRequests = new List<ObservedFavoriteRequest>();
        var sync = new object();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = _fixture.ConnectionString,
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
            ["FileStorage:LocalRootPath"] = tempStorageRoot
        });

        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.Listen(IPAddress.Loopback, 0, listen =>
                listen.Protocols = HttpProtocols.Http2));

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
        builder.Services.AddControllers().AddApplicationPart(typeof(MemoriesController).Assembly);
        builder.Services.AddDatingWebAuthentication(builder.Configuration);
        builder.Services.AddDatingWebAuthorization();
        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);

        // Remove background expiry worker so focused Kestrel HTTP/2 tests stay deterministic.
        var workerDescriptor = builder.Services.FirstOrDefault(d =>
            d.ServiceType == typeof(IHostedService) &&
            d.ImplementationType == typeof(CoupleDisconnectionExpiryWorker));
        if (workerDescriptor is not null)
        {
            builder.Services.Remove(workerDescriptor);
        }

        await using var app = builder.Build();

        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api/memories") &&
                context.Request.Path.Value?.EndsWith("/favorite", StringComparison.OrdinalIgnoreCase) == true)
            {
                var bodyDetection = context.Features.Get<IHttpRequestBodyDetectionFeature>();
                var snapshot = new ObservedFavoriteRequest(
                    context.Request.Protocol,
                    context.Request.ContentLength,
                    context.Request.Headers.ContainsKey("Transfer-Encoding"),
                    bodyDetection?.CanHaveBody);

                lock (sync)
                {
                    observedRequests.Add(snapshot);
                }
            }

            await next();
        });

        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();

        await app.StartAsync();

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();

            Guid memoryId;
            string accessToken;

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
                var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var now = DateTime.UtcNow;

                var userA = User.Create(
                    $"http2a_{Guid.NewGuid():N}@example.com",
                    $"HTTP2A_{Guid.NewGuid():N}@EXAMPLE.COM",
                    $"http2a_{Guid.NewGuid():N}"[..16],
                    $"HTTP2A_{Guid.NewGuid():N}"[..16],
                    "hashed_pwd",
                    now);
                userA.ConfirmEmail(now);

                var userB = User.Create(
                    $"http2b_{Guid.NewGuid():N}@example.com",
                    $"HTTP2B_{Guid.NewGuid():N}@EXAMPLE.COM",
                    $"http2b_{Guid.NewGuid():N}"[..16],
                    $"HTTP2B_{Guid.NewGuid():N}"[..16],
                    "hashed_pwd",
                    now);
                userB.ConfirmEmail(now);

                var couple = Couple.Create(DateOnly.FromDateTime(now), now);
                var memory = Memory.Create(
                    couple.Id,
                    "HTTP/2 Favorite Regression Memory",
                    null,
                    null,
                    null,
                    DateOnly.FromDateTime(now),
                    MemoryType.Visited,
                    "Regression test",
                    MemoryVisibility.CoupleOnly,
                    userA.Id,
                    now);

                db.Users.AddRange(userA, userB);
                db.Couples.Add(couple);
                db.CoupleMembers.AddRange(
                    CoupleMember.Create(couple.Id, userA.Id, CoupleMemberRole.Owner, now),
                    CoupleMember.Create(couple.Id, userB.Id, CoupleMemberRole.Partner, now));
                db.CoupleSettings.Add(CoupleSetting.Create(couple.Id));
                db.Memories.Add(memory);
                await db.SaveChangesAsync();

                memoryId = memory.Id;
                accessToken = tokenService
                    .GenerateAccessToken(userA, "HTTP2 User A", [AuthRoles.User], AuthorizationPolicyNames.All)
                    .AccessToken;
            }

            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            using var http = new HttpClient();

            async Task<(HttpResponseMessage Response, ObservedFavoriteRequest Observed)> SendHttp2Async(HttpContent? content)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{address}/api/memories/{memoryId}/favorite")
                {
                    Version = HttpVersion.Version20,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                    Content = content
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                var response = await http.SendAsync(req);

                ObservedFavoriteRequest observed;
                lock (sync)
                {
                    observed = observedRequests.Last();
                }

                Assert.Equal("HTTP/2", observed.Protocol);
                return (response, observed);
            }

            async Task<(HttpResponseMessage Response, ObservedFavoriteRequest Observed)> SendUnknownLengthStreamAsync(
                string payload,
                string contentType = "application/json")
            {
                var stream = new NonSeekableStream(Encoding.UTF8.GetBytes(payload));
                Assert.False(stream.CanSeek);
                var content = new StreamContent(stream);
                content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
                Assert.Null(content.Headers.ContentLength);

                var result = await SendHttp2Async(content);
                Assert.Null(result.Observed.ContentLength);
                Assert.False(result.Observed.HasTransferEncoding);
                Assert.True(result.Observed.CanHaveBody);
                return result;
            }

            // (a) Currently false + send {"isFavorite":false} with unknown-length StreamContent -> stays false
            var (respA, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":false}");
            Assert.Equal(HttpStatusCode.OK, respA.StatusCode);
            var bodyA = await respA.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>();
            Assert.NotNull(bodyA?.Data);
            Assert.False(bodyA!.Data!.IsFavorite);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // Set to true with unknown-length StreamContent -> becomes true
            var (respSetTrue, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":true}");
            Assert.Equal(HttpStatusCode.OK, respSetTrue.StatusCode);
            Assert.True((await respSetTrue.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // (b) Currently true + send {"isFavorite":true} with unknown-length StreamContent -> stays true
            var (respB, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":true}");
            Assert.Equal(HttpStatusCode.OK, respB.StatusCode);
            Assert.True((await respB.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // (c) Repeating explicit false/true requests never toggles
            var (respCFalse1, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":false}");
            Assert.Equal(HttpStatusCode.OK, respCFalse1.StatusCode);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var (respCFalse2, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":false}");
            Assert.Equal(HttpStatusCode.OK, respCFalse2.StatusCode);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var (respCTrue1, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":true}");
            Assert.Equal(HttpStatusCode.OK, respCTrue1.StatusCode);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var (respCTrue2, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":true}");
            Assert.Equal(HttpStatusCode.OK, respCTrue2.StatusCode);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // (d) Malformed JSON, type mismatch, and non-JSON Content-Type -> 400 error & persisted state unchanged (true)
            var (respBadJsonSyntax, _) = await SendUnknownLengthStreamAsync("{invalid-json");
            Assert.Equal(HttpStatusCode.BadRequest, respBadJsonSyntax.StatusCode);
            var errSyntax = await respBadJsonSyntax.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>();
            Assert.NotNull(errSyntax);
            Assert.False(errSyntax!.IsSuccess);
            Assert.Equal(ErrorCodes.CommonInvalidRequest, errSyntax.Errors.Single().Code);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var (respBadJsonType, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":\"not-a-bool\"}");
            Assert.Equal(HttpStatusCode.BadRequest, respBadJsonType.StatusCode);
            var errType = await respBadJsonType.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>();
            Assert.NotNull(errType);
            Assert.False(errType!.IsSuccess);
            Assert.Equal(ErrorCodes.CommonInvalidRequest, errType.Errors.Single().Code);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var (respWrongContentType, _) = await SendUnknownLengthStreamAsync("{\"isFavorite\":false}", "text/plain");
            Assert.Equal(HttpStatusCode.BadRequest, respWrongContentType.StatusCode);
            var errCt = await respWrongContentType.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>();
            Assert.NotNull(errCt);
            Assert.False(errCt!.IsSuccess);
            Assert.Equal(ErrorCodes.CommonInvalidRequest, errCt.Errors.Single().Code);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // (e) Empty request (no body) -> toggles true -> false, then false -> true
            var (respEmpty1, obsEmpty1) = await SendHttp2Async(null);
            Assert.True(obsEmpty1.ContentLength is null or 0);
            Assert.False(obsEmpty1.HasTransferEncoding);
            Assert.False(obsEmpty1.CanHaveBody);
            Assert.Equal(HttpStatusCode.OK, respEmpty1.StatusCode);
            Assert.False((await respEmpty1.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // Also confirm invalid JSON leaves false unchanged
            var (respBadWhileFalse, _) = await SendUnknownLengthStreamAsync("{broken");
            Assert.Equal(HttpStatusCode.BadRequest, respBadWhileFalse.StatusCode);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var (respEmpty2, obsEmpty2) = await SendHttp2Async(null);
            Assert.False(obsEmpty2.CanHaveBody);
            Assert.Equal(HttpStatusCode.OK, respEmpty2.StatusCode);
            Assert.True((await respEmpty2.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            // (f) Known Content-Length JSON (ByteArrayContent) continues to apply explicit values
            var falseBytes = Encoding.UTF8.GetBytes("{\"isFavorite\":false}");
            var falseContent = new ByteArrayContent(falseBytes);
            falseContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var (respFixedFalse1, obsFixedFalse1) = await SendHttp2Async(falseContent);
            Assert.Equal(falseBytes.Length, obsFixedFalse1.ContentLength);
            Assert.False(obsFixedFalse1.HasTransferEncoding);
            Assert.True(obsFixedFalse1.CanHaveBody);
            Assert.Equal(HttpStatusCode.OK, respFixedFalse1.StatusCode);
            Assert.False((await respFixedFalse1.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var falseContent2 = new ByteArrayContent(falseBytes);
            falseContent2.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var (respFixedFalse2, _) = await SendHttp2Async(falseContent2);
            Assert.Equal(HttpStatusCode.OK, respFixedFalse2.StatusCode);
            Assert.False(await ReadPersistedFavoriteAsync(app.Services, memoryId));

            var trueBytes = Encoding.UTF8.GetBytes("{\"isFavorite\":true}");
            var trueContent = new ByteArrayContent(trueBytes);
            trueContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var (respFixedTrue, obsFixedTrue) = await SendHttp2Async(trueContent);
            Assert.Equal(trueBytes.Length, obsFixedTrue.ContentLength);
            Assert.True(obsFixedTrue.CanHaveBody);
            Assert.Equal(HttpStatusCode.OK, respFixedTrue.StatusCode);
            Assert.True((await respFixedTrue.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);
            Assert.True(await ReadPersistedFavoriteAsync(app.Services, memoryId));
        }
        finally
        {
            await app.StopAsync();
            if (Directory.Exists(tempStorageRoot))
            {
                try
                {
                    Directory.Delete(tempStorageRoot, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup of temp test file storage
                }
            }
        }
    }

    private static async Task<bool> ReadPersistedFavoriteAsync(IServiceProvider services, Guid memoryId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        return await db.Memories
            .AsNoTracking()
            .Where(m => m.Id == memoryId)
            .Select(m => m.IsFavorite)
            .SingleAsync();
    }
}
