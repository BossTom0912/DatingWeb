using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.Dashboard;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Contracts.Food;
using DatingWeb.Contracts.Memories;
using DatingWeb.Contracts.Notifications;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Contracts.Profile;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA24_CustomerGuestBugfixesIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    private static readonly Regex IsoDateTimeRegex = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?Z$",
        RegexOptions.Compiled);

    public QA24_CustomerGuestBugfixesIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record TestUserSession(Guid UserId, string Email, string UserName, string AccessToken, string RefreshToken, string AuraId);

    private sealed class ToggleableEmailSender : IEmailSender
    {
        private readonly ConcurrentDictionary<string, List<string>> _codes = new(StringComparer.OrdinalIgnoreCase);

        public bool ShouldFail { get; set; }

        public Task SendEmailVerificationCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            if (ShouldFail)
            {
                throw new InvalidOperationException("Simulated SMTP 503 outage.");
            }

            _codes.AddOrUpdate(
                recipientEmail,
                _ => [code],
                (_, list) =>
                {
                    lock (list)
                    {
                        list.Add(code);
                    }
                    return list;
                });

            return Task.CompletedTask;
        }

        public Task SendPasswordResetCodeAsync(
            string recipientEmail,
            string displayName,
            string code,
            DateTime expiresAt,
            CancellationToken cancellationToken)
        {
            return SendEmailVerificationCodeAsync(recipientEmail, displayName, code, expiresAt, cancellationToken);
        }

        public string? GetLastCode(string email)
        {
            if (_codes.TryGetValue(email, out var list))
            {
                lock (list)
                {
                    return list.LastOrDefault();
                }
            }

            return null;
        }
    }

    private static async Task<TestUserSession> RegisterVerifyAndProfileAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{suffix}@example.com";
        var userName = $"{prefix}_{suffix}";
        const string password = "StrongPassword@123!";

        var regResp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, userName, password, $"{prefix.ToUpperInvariant()} {suffix}"));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var code = factory.EmailSender.GetLastCodeOrThrow(email);
        var verifyResp = await client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, code));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var auth = (await verifyResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var profile = (await meResp.Content.ReadFromJsonAsync<ApiResponse<CurrentProfileResponse>>())!.Data!;

        return new TestUserSession(auth.User.Id, email, userName, auth.AccessToken, auth.RefreshToken, profile.AuraId);
    }

    private static async Task<Guid> UploadImageAsync(HttpClient client, string token, string purpose, string fileName)
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(jpeg);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        content.Add(fileContent, "file", fileName);
        content.Add(new StringContent(purpose), "purpose");

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("data").GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Auth_LogoutAll_Lock_SoftDelete_ImmediatelyInvalidatesExistingJwtAccessToken()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterVerifyAndProfileAsync(factory, client, "qa24_sec");

        // Token valid before LogoutAll (both REST /api/me and SignalR /hubs/couple-sync/negotiate)
        using (var okReq = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
            var okResp = await client.SendAsync(okReq);
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        }

        using (var hubOkReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"/hubs/couple-sync/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(user.AccessToken)}"))
        {
            var hubOkResp = await client.SendAsync(hubOkReq);
            Assert.Equal(HttpStatusCode.OK, hubOkResp.StatusCode);
        }

        // LogoutAll rotates SecurityStamp -> existing JWT is immediately rejected on REST and SignalR (401)
        using (var logoutAllReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout-all"))
        {
            logoutAllReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
            var logoutResp = await client.SendAsync(logoutAllReq);
            Assert.Equal(HttpStatusCode.OK, logoutResp.StatusCode);
        }

        using (var revokedReq = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            revokedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
            var revokedResp = await client.SendAsync(revokedReq);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedResp.StatusCode);
        }

        using (var hubRevokedReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"/hubs/couple-sync/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(user.AccessToken)}"))
        {
            var hubRevokedResp = await client.SendAsync(hubRevokedReq);
            Assert.Equal(HttpStatusCode.Unauthorized, hubRevokedResp.StatusCode);
            Assert.Contains(ErrorCodes.AuthAccessTokenInvalid, await hubRevokedResp.Content.ReadAsStringAsync());
        }

        // Login again to get a fresh access token, then lock & soft-delete via SQL
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, "StrongPassword@123!"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var freshToken = (await loginResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!.AccessToken;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE app.Users SET Status = 2 WHERE Id = {user.UserId}");
        }

        using (var lockedReq = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            lockedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", freshToken);
            var lockedResp = await client.SendAsync(lockedReq);
            Assert.Equal(HttpStatusCode.Unauthorized, lockedResp.StatusCode);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE app.Users SET Status = 1, IsDeleted = 1 WHERE Id = {user.UserId}");
        }

        using (var deletedReq = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            deletedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", freshToken);
            var deletedResp = await client.SendAsync(deletedReq);
            Assert.Equal(HttpStatusCode.Unauthorized, deletedResp.StatusCode);
        }
    }

    [Fact]
    public async Task Auth_SqlServerConcurrencyAndSmtpResilience_ZeroHttp500()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        // 1. Concurrent RefreshAsync with same token on SQL Server -> 1x 200 OK + 1x 409 AUTH_REFRESH_TOKEN_REUSED, zero 500s
        var user = await RegisterVerifyAndProfileAsync(factory, client, "qa24_ref");
        var refreshBarrier = new Barrier(2);
        var refreshResults = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            using var c = factory.CreateClient();
            Assert.True(refreshBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            var resp = await c.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(user.RefreshToken));
            return (resp.StatusCode, Body: await resp.Content.ReadAsStringAsync());
        })));

        Assert.Single(refreshResults, r => r.StatusCode == HttpStatusCode.OK);
        var failedRefresh = Assert.Single(refreshResults, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains(ErrorCodes.AuthRefreshTokenReused, failedRefresh.Body);
        Assert.DoesNotContain(refreshResults, r => (int)r.StatusCode >= 500);

        // 2. Concurrent double RegisterAsync with same email -> 1x 201 + 1x 409, zero 500s
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var dupEmail = $"qa24_dup_{suffix}@example.com";
        var dupReq = new RegisterRequest(dupEmail, $"qa24_dup_{suffix}", "StrongPassword@123!", "Dup User");
        var regBarrier = new Barrier(2);
        var regResults = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            using var c = factory.CreateClient();
            Assert.True(regBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            var resp = await c.PostAsJsonAsync("/api/auth/register", dupReq);
            return (resp.StatusCode, Body: await resp.Content.ReadAsStringAsync());
        })));

        Assert.Single(regResults, r => r.StatusCode == HttpStatusCode.Created);
        var blockedReg = Assert.Single(regResults, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains(ErrorCodes.AuthEmailOtpResendTooSoon, blockedReg.Body);
        Assert.DoesNotContain(regResults, r => (int)r.StatusCode >= 500);

        // 3. Concurrent double VerifyEmailAsync with same OTP -> 1x 200 + 1x 401/409, zero 500s
        var dupOtp = factory.EmailSender.GetLastCodeOrThrow(dupEmail);
        var verBarrier = new Barrier(2);
        var verResults = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            using var c = factory.CreateClient();
            Assert.True(verBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            var resp = await c.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(dupEmail, dupOtp));
            return (resp.StatusCode, Body: await resp.Content.ReadAsStringAsync());
        })));

        Assert.Single(verResults, r => r.StatusCode == HttpStatusCode.OK);
        Assert.DoesNotContain(verResults, r => (int)r.StatusCode >= 500);
        var failedVerify = Assert.Single(verResults, r => r.StatusCode != HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Unauthorized, failedVerify.StatusCode);

        // 4. Resend SMTP outage preserves old OTP & cooldown on SQL Server
        var smtpToggle = new ToggleableEmailSender();
        using var smtpFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var old = services.Where(d => d.ServiceType == typeof(IEmailSender)).ToList();
                foreach (var d in old)
                {
                    services.Remove(d);
                }
                services.AddSingleton<IEmailSender>(smtpToggle);
            });
        });
        using var smtpClient = smtpFactory.CreateClient();

        var smtpEmail = $"qa24_smtp_{Guid.NewGuid():N}@example.com";
        var regSmtp = await smtpClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(smtpEmail, $"smtp_{Guid.NewGuid():N}"[..16], "StrongPassword@123!", "Smtp User"));
        Assert.Equal(HttpStatusCode.Created, regSmtp.StatusCode);
        var savedOtp = smtpToggle.GetLastCode(smtpEmail)!;

        factory.FakeTime.Advance(TimeSpan.FromSeconds(65));
        smtpToggle.ShouldFail = true;
        var failedResend = await smtpClient.PostAsJsonAsync("/api/auth/resend-email-verification", new ResendEmailVerificationRequest(smtpEmail));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failedResend.StatusCode);
        Assert.Contains(ErrorCodes.AuthEmailDeliveryUnavailable, await failedResend.Content.ReadAsStringAsync());

        // Old OTP still verifies after SMTP failure!
        var okVerify = await smtpClient.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(smtpEmail, savedOtp));
        Assert.Equal(HttpStatusCode.OK, okVerify.StatusCode);

        // 5. Pre-existing expired PendingRegistration + 3 parallel distinct RegisterAsync -> 100% 201 Created (zero 500 DbUpdateConcurrencyException)
        var nowUtc = factory.FakeTime.GetUtcNow().UtcDateTime;
        var reclaimHandle = $"reclaim_{Guid.NewGuid():N}"[..16];
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var staleSuffix = Guid.NewGuid().ToString("N")[..8];
            var staleEmail = $"stale_{staleSuffix}@example.com";
            var staleUser = $"stale_{staleSuffix}";
            var reclaimOldEmail = $"reclaim_old_{staleSuffix}@example.com";

            db.PendingRegistrations.AddRange(
                Domain.Entities.PendingRegistration.Create(
                    staleEmail,
                    staleEmail.ToUpperInvariant(),
                    staleUser,
                    staleUser.ToUpperInvariant(),
                    "Stale Seed",
                    "hash",
                    "codehash",
                    nowUtc.AddMinutes(-20),
                    nowUtc.AddMinutes(-30)),
                Domain.Entities.PendingRegistration.Create(
                    reclaimOldEmail,
                    reclaimOldEmail.ToUpperInvariant(),
                    reclaimHandle,
                    reclaimHandle.ToUpperInvariant(),
                    "Expired Handle Owner",
                    "hash",
                    "codehash",
                    nowUtc.AddMinutes(-15),
                    nowUtc.AddMinutes(-25)));
            await db.SaveChangesAsync();
        }

        var distinctBarrier = new Barrier(3);
        var distinctResults = await Task.WhenAll(Enumerable.Range(0, 3).Select(idx => Task.Run(async () =>
        {
            using var c = factory.CreateClient();
            var tag = $"{idx}_{Guid.NewGuid():N}"[..10];
            var req = new RegisterRequest($"par_{tag}@example.com", $"par_{tag}", "StrongPassword@123!", $"Parallel {idx}");
            Assert.True(distinctBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            var resp = await c.PostAsJsonAsync("/api/auth/register", req);
            return (resp.StatusCode, Body: await resp.Content.ReadAsStringAsync());
        })));

        Assert.All(distinctResults, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        // 6. Expired conflictingUserNamePending is cleanly reclaimed when a new email registers that handle
        var reclaimNewEmail = $"reclaim_new_{Guid.NewGuid():N}@example.com";
        var reclaimResp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(reclaimNewEmail, reclaimHandle, "StrongPassword@123!", "Reclaimed Handle User"));
        Assert.Equal(HttpStatusCode.Created, reclaimResp.StatusCode);

        var reclaimOtp = factory.EmailSender.GetLastCodeOrThrow(reclaimNewEmail);
        var reclaimVerifyResp = await client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(reclaimNewEmail, reclaimOtp));
        Assert.Equal(HttpStatusCode.OK, reclaimVerifyResp.StatusCode);
    }

    [Fact]
    public async Task CoupleInvitation_Message_ThirdPartyCancelNotification_ActiveUserFilter_AndToctouSendVsAccept()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var userA = await RegisterVerifyAndProfileAsync(factory, client, "qa24_a");
        var userB = await RegisterVerifyAndProfileAsync(factory, client, "qa24_b");
        var userC = await RegisterVerifyAndProfileAsync(factory, client, "qa24_c");
        var userLocked = await RegisterVerifyAndProfileAsync(factory, client, "qa24_l");

        // Lock userLocked -> AuraId lookup & Send return 404
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE app.Users SET Status = 2 WHERE Id = {userLocked.UserId}");
        }

        using (var lookupReq = new HttpRequestMessage(HttpMethod.Get, $"/api/users/by-aura/{userLocked.AuraId}"))
        {
            lookupReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var lookupResp = await client.SendAsync(lookupReq);
            Assert.Equal(HttpStatusCode.NotFound, lookupResp.StatusCode);
        }

        using (var sendLockedReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
        {
            Content = JsonContent.Create(new SendCoupleInvitationRequest(userLocked.AuraId, "Hi"))
        })
        {
            sendLockedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var sendLockedResp = await client.SendAsync(sendLockedReq);
            Assert.Equal(HttpStatusCode.NotFound, sendLockedResp.StatusCode);
        }

        // C -> A with Message, B -> A with Message
        Guid invCtoAId;
        using (var sendCReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
        {
            Content = JsonContent.Create(new SendCoupleInvitationRequest(userA.AuraId, "Hello Alice from C!"))
        })
        {
            sendCReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userC.AccessToken);
            var sendCResp = await client.SendAsync(sendCReq);
            Assert.Equal(HttpStatusCode.Created, sendCResp.StatusCode);
            var invC = (await sendCResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;
            invCtoAId = invC.Id;
            Assert.Equal("Hello Alice from C!", invC.Message);
        }

        using (var inboxReq = new HttpRequestMessage(HttpMethod.Get, "/api/couple-invitations?box=inbox"))
        {
            inboxReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var inboxResp = await client.SendAsync(inboxReq);
            Assert.Equal(HttpStatusCode.OK, inboxResp.StatusCode);
            var list = (await inboxResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<CoupleInvitationSummaryResponse>>>())!.Data!;
            Assert.Contains(list.Items, i => i.Id == invCtoAId && i.Message == "Hello Alice from C!");
        }

        Guid invBtoAId;
        using (var sendBReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
        {
            Content = JsonContent.Create(new SendCoupleInvitationRequest(userA.AuraId, "Pick Bob"))
        })
        {
            sendBReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userB.AccessToken);
            var sendBResp = await client.SendAsync(sendBReq);
            Assert.Equal(HttpStatusCode.Created, sendBResp.StatusCode);
            invBtoAId = (await sendBResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!.Id;
        }

        // A accepts B -> A: competing C -> A is cancelled and notifies C (NOT A!)
        using (var accReq = new HttpRequestMessage(HttpMethod.Post, $"/api/couple-invitations/{invBtoAId}/accept")
        {
            Content = JsonContent.Create(new AcceptCoupleInvitationRequest(new DateOnly(2026, 11, 20)))
        })
        {
            accReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var accResp = await client.SendAsync(accReq);
            Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
        }

        using (var notiCReq = new HttpRequestMessage(HttpMethod.Get, "/api/notifications?pageNumber=1&pageSize=20"))
        {
            notiCReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userC.AccessToken);
            var notiCResp = await client.SendAsync(notiCReq);
            var notisC = (await notiCResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
            Assert.Contains(notisC.Items, n => n.Title.Contains("cancelled", StringComparison.OrdinalIgnoreCase));
        }

        using (var notiAReq = new HttpRequestMessage(HttpMethod.Get, "/api/notifications?pageNumber=1&pageSize=20"))
        {
            notiAReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var notiAResp = await client.SendAsync(notiAReq);
            var notisA = (await notiAResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
            Assert.DoesNotContain(notisA.Items, n => n.Title.Contains("cancelled", StringComparison.OrdinalIgnoreCase));
        }

        // TOCTOU race: SendAsync (G -> F) vs AcceptAsync (F accepting E -> F) on SQL Server
        var userE = await RegisterVerifyAndProfileAsync(factory, client, "qa24_e");
        var userF = await RegisterVerifyAndProfileAsync(factory, client, "qa24_f");
        var userG = await RegisterVerifyAndProfileAsync(factory, client, "qa24_g");

        Guid invEtoFId;
        using (var sendEReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
        {
            Content = JsonContent.Create(new SendCoupleInvitationRequest(userF.AuraId, "E to F"))
        })
        {
            sendEReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userE.AccessToken);
            var resp = await client.SendAsync(sendEReq);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            invEtoFId = (await resp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!.Id;
        }

        var raceBarrier = new Barrier(2);
        var acceptTask = Task.Run(async () =>
        {
            using var c = factory.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/couple-invitations/{invEtoFId}/accept")
            {
                Content = JsonContent.Create(new AcceptCoupleInvitationRequest(new DateOnly(2026, 11, 20)))
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userF.AccessToken);
            Assert.True(raceBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            return await c.SendAsync(req);
        });
        var sendTask = Task.Run(async () =>
        {
            using var c = factory.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
            {
                Content = JsonContent.Create(new SendCoupleInvitationRequest(userF.AuraId, "Racing G to F"))
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userG.AccessToken);
            Assert.True(raceBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            return await c.SendAsync(req);
        });

        var responses = await Task.WhenAll(acceptTask, sendTask);
        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.True(responses[1].StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict);

        // No orphan Pending invitation remains for paired user F in SQL Server
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var orphanPendingCount = await db.CoupleInvitations.CountAsync(i =>
                i.Status == Domain.Enums.CoupleInvitationStatus.Pending
                && (i.SenderUserId == userF.UserId || i.ReceiverUserId == userF.UserId));
            Assert.Equal(0, orphanPendingCount);
        }
    }

    [Fact]
    public async Task FinancialFloor_CancelledArchiveRefund_CorsExposeHeader_UtcZ_AuditHttp_AndPagingOverflow()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var userA = await RegisterVerifyAndProfileAsync(factory, client, "qa24_fa");
        var userB = await RegisterVerifyAndProfileAsync(factory, client, "qa24_fb");

        // Pair A & B
        Guid invId;
        using (var sReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
        {
            Content = JsonContent.Create(new SendCoupleInvitationRequest(userB.AuraId, "Pair"))
        })
        {
            sReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var sResp = await client.SendAsync(sReq);
            invId = (await sResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!.Id;
        }

        Guid coupleId;
        using (var aReq = new HttpRequestMessage(HttpMethod.Post, $"/api/couple-invitations/{invId}/accept")
        {
            Content = JsonContent.Create(new AcceptCoupleInvitationRequest(new DateOnly(2026, 1, 1)))
        })
        {
            aReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userB.AccessToken);
            var aResp = await client.SendAsync(aReq);
            Assert.Equal(HttpStatusCode.OK, aResp.StatusCode);
            coupleId = (await aResp.Content.ReadFromJsonAsync<ApiResponse<CoupleSummaryResponse>>())!.Data!.CoupleId;
        }

        // 1. Profile validation (future BirthDate -> 400)
        using (var badProfReq = new HttpRequestMessage(HttpMethod.Put, "/api/me/profile")
        {
            Content = JsonContent.Create(new UpdateProfileRequest("Alice", "Bio", DateOnly.FromDateTime(factory.FakeTime.GetUtcNow().UtcDateTime.AddDays(2)), null, 2))
        })
        {
            badProfReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var badProfResp = await client.SendAsync(badProfReq);
            Assert.Equal(HttpStatusCode.BadRequest, badProfResp.StatusCode);
        }

        // 2. CORS Access-Control-Expose-Headers includes X-Cache-Lookup on Idempotent replay
        using (var addFoodReq = new HttpRequestMessage(HttpMethod.Post, "/api/food-items")
        {
            Content = JsonContent.Create(new CreateFoodItemRequest("Bun Bo Hue", "#FF5733"))
        })
        {
            addFoodReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var addFoodResp = await client.SendAsync(addFoodReq);
            Assert.Equal(HttpStatusCode.Created, addFoodResp.StatusCode);
        }

        var spinIdemKey = Guid.NewGuid().ToString();
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var spinReq = new HttpRequestMessage(HttpMethod.Post, "/api/food-roulette/spins")
            {
                Content = JsonContent.Create(new SpinFoodRouletteRequest(null, "Cors test"))
            };
            spinReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            spinReq.Headers.Add("Idempotency-Key", spinIdemKey);
            spinReq.Headers.Add("Origin", "http://localhost:3000");
            var spinResp = await client.SendAsync(spinReq);
            Assert.Equal(HttpStatusCode.OK, spinResp.StatusCode);

            if (attempt == 2)
            {
                Assert.True(spinResp.Headers.TryGetValues("X-Cache-Lookup", out var cacheVals));
                Assert.Contains("HIT-IDEMPOTENT", cacheVals);
                Assert.True(spinResp.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposeVals));
                Assert.Contains(exposeVals, v => v.Contains("X-Cache-Lookup", StringComparison.OrdinalIgnoreCase));
            }
        }

        // 3. DatePlan budget floor + Cancelled -> Archived PiggyBank refund withdrawal
        Guid planId;
        Guid linkedGoalId;
        using (var dpReq = new HttpRequestMessage(HttpMethod.Post, "/api/date-plans")
        {
            Content = JsonContent.Create(new CreateDatePlanRequest("Hanoi Trip", "Trip", factory.FakeTime.GetUtcNow().UtcDateTime.AddDays(5), "Hanoi", 1000m, "VND", null, "Planned"))
        })
        {
            dpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var dpResp = await client.SendAsync(dpReq);
            Assert.Equal(HttpStatusCode.Created, dpResp.StatusCode);
            var dp = (await dpResp.Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
            planId = dp.Id;
            linkedGoalId = dp.LinkedPiggyGoal!.GoalId;
        }

        string goalRv;
        using (var getGoalReq = new HttpRequestMessage(HttpMethod.Get, $"/api/piggy-bank/goals/{linkedGoalId}"))
        {
            getGoalReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var getGoalResp = await client.SendAsync(getGoalReq);
            goalRv = (await getGoalResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!.RowVersion;
        }

        using (var depReq = new HttpRequestMessage(HttpMethod.Post, $"/api/piggy-bank/goals/{linkedGoalId}/transactions")
        {
            Content = JsonContent.Create(new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Save 60%", goalRv))
        })
        {
            depReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            depReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            var depResp = await client.SendAsync(depReq);
            Assert.Equal(HttpStatusCode.Created, depResp.StatusCode);
            goalRv = (await depResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!.RowVersion;
        }

        // Lowering DatePlan.BudgetAmount below 600 -> 409 DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT
        using (var lowBudgetReq = new HttpRequestMessage(HttpMethod.Put, $"/api/date-plans/{planId}")
        {
            Content = JsonContent.Create(new UpdateDatePlanRequest("Hanoi Trip", "Trip", factory.FakeTime.GetUtcNow().UtcDateTime.AddDays(5), "Hanoi", 500m, "VND"))
        })
        {
            lowBudgetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var lowBudgetResp = await client.SendAsync(lowBudgetReq);
            Assert.Equal(HttpStatusCode.Conflict, lowBudgetResp.StatusCode);
            Assert.Contains(ErrorCodes.DatePlanBudgetBelowPiggyCurrentAmount, await lowBudgetResp.Content.ReadAsStringAsync());
        }

        // Contribute remaining 400 -> Completed, then Cancelled -> Archived, then Withdraw 250 -> 201 Created!
        using (var fillReq = new HttpRequestMessage(HttpMethod.Post, $"/api/piggy-bank/goals/{linkedGoalId}/transactions")
        {
            Content = JsonContent.Create(new CreatePiggyBankTransactionRequest(400m, "Contribution", null, "Reach target", goalRv))
        })
        {
            fillReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            fillReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            var fillResp = await client.SendAsync(fillReq);
            Assert.Equal(HttpStatusCode.Created, fillResp.StatusCode);
            goalRv = (await fillResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!.RowVersion;
        }

        using (var cancelReq = new HttpRequestMessage(HttpMethod.Post, $"/api/date-plans/{planId}/status")
        {
            Content = JsonContent.Create(new TransitionDatePlanStatusRequest("Cancelled"))
        })
        {
            cancelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(cancelReq)).StatusCode);
        }

        using (var archReq = new HttpRequestMessage(HttpMethod.Post, $"/api/date-plans/{planId}/status")
        {
            Content = JsonContent.Create(new TransitionDatePlanStatusRequest("Archived"))
        })
        {
            archReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(archReq)).StatusCode);
        }

        using (var refundReq = new HttpRequestMessage(HttpMethod.Post, $"/api/piggy-bank/goals/{linkedGoalId}/transactions")
        {
            Content = JsonContent.Create(new CreatePiggyBankTransactionRequest(250m, "Withdrawal", null, "Refund archived cancel", goalRv))
        })
        {
            refundReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            refundReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            var refundResp = await client.SendAsync(refundReq);
            Assert.Equal(HttpStatusCode.Created, refundResp.StatusCode);
        }

        // Standalone PiggyBankGoal Target floor + Piggy CORS X-Cache-Lookup replay
        Guid standaloneId;
        string standaloneRv;
        using (var sgReq = new HttpRequestMessage(HttpMethod.Post, "/api/piggy-bank/goals")
        {
            Content = JsonContent.Create(new CreatePiggyBankGoalRequest("Camera Fund", 1000m, "VND"))
        })
        {
            sgReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var sgResp = await client.SendAsync(sgReq);
            Assert.Equal(HttpStatusCode.Created, sgResp.StatusCode);
            var sg = (await sgResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
            standaloneId = sg.Id;
            standaloneRv = sg.RowVersion;
        }

        var piggyIdemKey = Guid.NewGuid().ToString();
        var updatedStandaloneRv = standaloneRv;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var sDepReq = new HttpRequestMessage(HttpMethod.Post, $"/api/piggy-bank/goals/{standaloneId}/transactions")
            {
                Content = JsonContent.Create(new CreatePiggyBankTransactionRequest(600m, "Contribution", null, "Save", standaloneRv))
            };
            sDepReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            sDepReq.Headers.Add("Idempotency-Key", piggyIdemKey);
            sDepReq.Headers.Add("Origin", "http://localhost:3000");
            var sDepResp = await client.SendAsync(sDepReq);
            Assert.Equal(HttpStatusCode.Created, sDepResp.StatusCode);
            if (attempt == 1)
            {
                updatedStandaloneRv = (await sDepResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!.RowVersion;
            }
            else
            {
                Assert.True(sDepResp.Headers.TryGetValues("X-Cache-Lookup", out var pCacheVals));
                Assert.Contains("HIT-IDEMPOTENT", pCacheVals);
                Assert.True(sDepResp.Headers.TryGetValues("Access-Control-Expose-Headers", out var pExposeVals));
                Assert.Contains(pExposeVals, v => v.Contains("X-Cache-Lookup", StringComparison.OrdinalIgnoreCase));
            }
        }

        using (var lowTargetReq = new HttpRequestMessage(HttpMethod.Put, $"/api/piggy-bank/goals/{standaloneId}")
        {
            Content = JsonContent.Create(new UpdatePiggyBankGoalRequest("Camera Fund", 500m, "VND", null, updatedStandaloneRv))
        })
        {
            lowTargetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var lowTargetResp = await client.SendAsync(lowTargetReq);
            Assert.Equal(HttpStatusCode.Conflict, lowTargetResp.StatusCode);
            Assert.Contains(ErrorCodes.PiggyTargetBelowCurrentAmount, await lowTargetResp.Content.ReadAsStringAsync());
        }

        // 4. Hero background + Memory + Disconnection request -> verify UTC 'Z' serialization & HTTP AuditLogs metadata
        var heroFileId = await UploadImageAsync(client, userA.AccessToken, "CoupleHeroBackground", "hero.jpg");
        using (var setHeroReq = new HttpRequestMessage(HttpMethod.Post, "/api/couples/current/hero-background")
        {
            Content = JsonContent.Create(new SetCoupleHeroBackgroundRequest(heroFileId))
        })
        {
            setHeroReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            setHeroReq.Headers.UserAgent.ParseAdd("DatingWebQA24/1.0");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(setHeroReq)).StatusCode);
        }

        var memFileId = await UploadImageAsync(client, userA.AccessToken, "MemoryImage", "mem.jpg");
        using (var memReq = new HttpRequestMessage(HttpMethod.Post, "/api/memories")
        {
            Content = JsonContent.Create(new CreateMemoryRequest("First Coffee", "Saigon", 10.7769m, 106.7009m, new DateOnly(2026, 2, 14), "Visited", "Great", null, "CoupleOnly", [memFileId]))
        })
        {
            memReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(memReq)).StatusCode);
        }

        using (var discReq = new HttpRequestMessage(HttpMethod.Post, "/api/couples/current/disconnection-requests")
        {
            Content = JsonContent.Create(new CreateCoupleDisconnectionRequest("Valid reason testing timestamps and audit metadata."))
        })
        {
            discReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            discReq.Headers.UserAgent.ParseAdd("DatingWebQA24/1.0");
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(discReq)).StatusCode);
        }

        // Raw JSON UTC 'Z' timestamp assertions across Dashboard, Memories, CoupleDetail, DisconnectionRequest, Invitations, PiggyBankGoalDetail
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, $"/api/piggy-bank/goals/{linkedGoalId}", ["datePlanCancelledAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userB.AccessToken, "/api/dashboard", ["pendingHeroSync", "createdAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, "/api/memories?pageNumber=1&pageSize=10", ["items", "0", "createdAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, $"/api/couples/{coupleId}", ["createdAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, "/api/couples/current/disconnection-request", ["createdAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, "/api/couples/current/disconnection-request", ["partnerDeadlineAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, "/api/couples/current/disconnection-request", ["expiresAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, "/api/couple-invitations?box=sent", ["items", "0", "createdAt"]);
        await AssertTimestampFieldsEndWithZAsync(client, userA.AccessToken, "/api/couple-invitations?box=sent", ["items", "0", "expiresAt"]);

        // AuditLogs populated with HTTP metadata
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var audit = await db.AuditLogs.AsNoTracking()
                .Where(a => a.ActorUserId == userA.UserId && a.Action == "Couple.DisconnectionRequest.Created")
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync();
            Assert.NotNull(audit);
            Assert.NotNull(audit!.CorrelationId);
            Assert.NotEqual(Guid.Empty, audit.CorrelationId!.Value);
            Assert.Equal("/api/couples/current/disconnection-requests", audit.RequestPath);
            Assert.Equal("POST", audit.HttpMethod);
            Assert.Contains("DatingWebQA24/1.0", audit.UserAgent ?? string.Empty);
        }

        // 5. Paging overflow (pageNumber = int.MaxValue) returns 200 OK empty cleanly on all 5 fixed endpoints
        string[] overflowEndpoints =
        [
            "/api/memories?pageNumber=2147483647&pageSize=20",
            "/api/notifications?pageNumber=2147483647&pageSize=20",
            "/api/couples/history?pageNumber=2147483647&pageSize=20",
            $"/api/couples/{coupleId}/disconnection-requests?pageNumber=2147483647&pageSize=20",
            "/api/couple-invitations?pageNumber=2147483647&pageSize=20"
        ];

        foreach (var endpoint in overflowEndpoints)
        {
            using var pageReq = new HttpRequestMessage(HttpMethod.Get, endpoint);
            pageReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
            var pageResp = await client.SendAsync(pageReq);
            Assert.Equal(HttpStatusCode.OK, pageResp.StatusCode);
        }
    }

    private static async Task AssertTimestampFieldsEndWithZAsync(
        HttpClient client,
        string token,
        string url,
        IReadOnlyList<string> propertyPath)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var current = doc.RootElement.GetProperty("data");
        foreach (var segment in propertyPath)
        {
            if (int.TryParse(segment, out var index))
            {
                current = current[index];
            }
            else
            {
                current = current.GetProperty(segment);
            }
        }

        var rawString = current.GetString();
        Assert.NotNull(rawString);
        Assert.Matches(IsoDateTimeRegex, rawString!);
    }
}

internal static class TestEmailSenderExtensions
{
    public static string GetLastCodeOrThrow(this TestEmailSender sender, string email)
    {
        return sender.GetLastVerificationCode(email)
            ?? throw new InvalidOperationException($"No verification code was sent to {email}.");
    }
}
