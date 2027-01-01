using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Contracts.Notifications;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class AppSettingsRuntimeIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public AppSettingsRuntimeIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record UserSession(Guid UserId, string Email, string UserName, string AccessToken, string AuraId);

    private static HttpRequestMessage Authed(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    private static async Task<UserSession> RegisterAndVerifyAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{suffix}@example.com";
        var userName = $"{prefix}_{suffix}";
        const string password = "StrongPassword@123!";

        var reg = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, userName, password, $"{prefix.ToUpperInvariant()} {suffix}"));
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);

        var code = factory.EmailSender.GetLastCodeOrThrow(email);
        var verify = await client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, code));
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var auth = (await verify.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        using var meReq = Authed(HttpMethod.Get, "/api/me", auth.AccessToken);
        var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var profile = (await meResp.Content.ReadFromJsonAsync<ApiResponse<CurrentProfileResponse>>())!.Data!;

        return new UserSession(auth.User.Id, email, userName, auth.AccessToken, profile.AuraId);
    }

    private static async Task<UserSession> PromoteAdminAndReloginAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        UserSession baseUser)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var role = await db.Roles.SingleAsync(r => r.Code == AuthRoles.Admin);
            var exists = await db.UserRoles.AnyAsync(ur => ur.UserId == baseUser.UserId && ur.RoleId == role.Id);
            if (!exists)
            {
                db.UserRoles.Add(UserRole.Create(baseUser.UserId, role.Id, null, DateTime.UtcNow));
                await db.SaveChangesAsync();
            }
        }

        var loginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(baseUser.Email, "StrongPassword@123!"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var auth = (await loginResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        return baseUser with { AccessToken = auth.AccessToken };
    }

    private static async Task UpdateSettingAsync(HttpClient client, string adminToken, string key, string value)
    {
        using var req = Authed(
            HttpMethod.Put,
            $"/api/admin/settings/{key}",
            adminToken,
            new UpdateAppSettingRequest(value));
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task AdminSettings_UpdateViaApi_ReflectsImmediatelyInInvitationDisconnectionPiggyBankAndDatePlan()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var admin = await PromoteAdminAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "cfg_adm"));
        var userA = await RegisterAndVerifyAsync(factory, client, "cfg_ua");
        var userB = await RegisterAndVerifyAsync(factory, client, "cfg_ub");

        try
        {
            // 1. Invitation.ExpiryDays updated via Admin API reflects immediately
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.InvitationExpiryDays, "15");
            using (var sendReq1 = Authed(
                HttpMethod.Post,
                "/api/couple-invitations",
                userA.AccessToken,
                new SendCoupleInvitationRequest(userB.AuraId, "First invite 15d")))
            {
                var sendResp1 = await client.SendAsync(sendReq1);
                Assert.Equal(HttpStatusCode.Created, sendResp1.StatusCode);
                var inv1 = (await sendResp1.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;
                Assert.Equal(inv1.CreatedAt.AddDays(15), inv1.ExpiresAt);

                using var cancelReq = Authed(HttpMethod.Post, $"/api/couple-invitations/{inv1.Id}/cancel", userA.AccessToken);
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(cancelReq)).StatusCode);
            }

            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.InvitationExpiryDays, "3");
            Guid activeInvId;
            using (var sendReq2 = Authed(
                HttpMethod.Post,
                "/api/couple-invitations",
                userA.AccessToken,
                new SendCoupleInvitationRequest(userB.AuraId, "Second invite 3d")))
            {
                var sendResp2 = await client.SendAsync(sendReq2);
                Assert.Equal(HttpStatusCode.Created, sendResp2.StatusCode);
                var inv2 = (await sendResp2.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;
                Assert.Equal(inv2.CreatedAt.AddDays(3), inv2.ExpiresAt);
                activeInvId = inv2.Id;
            }

            using (var acceptReq = Authed(
                HttpMethod.Post,
                $"/api/couple-invitations/{activeInvId}/accept",
                userB.AccessToken,
                new AcceptCoupleInvitationRequest(new DateOnly(2025, 6, 1))))
            {
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(acceptReq)).StatusCode);
            }

            // 2. CoupleDisconnection.* settings updated via Admin API reflect immediately
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.CoupleDisconnectionPartnerResponseHours, "12");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.CoupleDisconnectionRequestExpiryDays, "5");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.CoupleDisconnectionAdminRejectCooldownDays, "2");

            using (var discReq = Authed(
                HttpMethod.Post,
                "/api/couples/current/disconnection-requests",
                userA.AccessToken,
                new CreateCoupleDisconnectionRequest("Testing dynamic disconnection settings from Admin API.")))
            {
                var discResp = await client.SendAsync(discReq);
                Assert.Equal(HttpStatusCode.Created, discResp.StatusCode);
                var createdDisc = (await discResp.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!;
                Assert.Equal(createdDisc.CreatedAt.AddHours(12), createdDisc.PartnerDeadlineAt);
                Assert.Equal(createdDisc.CreatedAt.AddDays(5), createdDisc.ExpiresAt);
            }

            // Advance FakeTime past 5-day RequestExpiryDays -> inline expiry formats "after 5 days"
            factory.FakeTime.Advance(TimeSpan.FromDays(5));
            using (var currDiscReq = Authed(HttpMethod.Get, "/api/couples/current/disconnection-request", userA.AccessToken))
            {
                Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(currDiscReq)).StatusCode);
            }

            using (var notifReq = Authed(HttpMethod.Get, "/api/notifications?pageNumber=1&pageSize=20", userA.AccessToken))
            {
                var notifResp = await client.SendAsync(notifReq);
                Assert.Equal(HttpStatusCode.OK, notifResp.StatusCode);
                var notifs = (await notifResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
                Assert.Contains(notifs.Items, n =>
                    n.Title == "Couple cancellation request expired"
                    && n.Message.Contains("after 5 days without response or escalation."));
            }

            // Partner rejects -> escalate -> Admin rejects -> AdminRejectCooldownDays = 2
            Guid escalatedId;
            using (var discReq2 = Authed(
                HttpMethod.Post,
                "/api/couples/current/disconnection-requests",
                userA.AccessToken,
                new CreateCoupleDisconnectionRequest("Second disconnection request to test admin cooldown.")))
            {
                var discResp2 = await client.SendAsync(discReq2);
                Assert.Equal(HttpStatusCode.Created, discResp2.StatusCode);
                escalatedId = (await discResp2.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!.Id;
            }

            using (var respondReq = Authed(
                HttpMethod.Post,
                $"/api/couples/current/disconnection-requests/{escalatedId}/respond",
                userB.AccessToken,
                new RespondToCoupleDisconnectionRequest(false, "Let us stay together and talk.")))
            {
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(respondReq)).StatusCode);
            }

            using (var escReq = Authed(
                HttpMethod.Post,
                $"/api/couples/current/disconnection-requests/{escalatedId}/escalate",
                userA.AccessToken))
            {
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(escReq)).StatusCode);
            }

            using (var adminDecideReq = Authed(
                HttpMethod.Post,
                $"/api/admin/couple-disconnection-requests/{escalatedId}/decision",
                admin.AccessToken,
                new ReviewCoupleDisconnectionRequestByAdmin(false, "Declined for cooldown verification.")))
            {
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(adminDecideReq)).StatusCode);
            }

            factory.FakeTime.Advance(TimeSpan.FromDays(1));
            using (var blockedCooldownReq = Authed(
                HttpMethod.Post,
                "/api/couples/current/disconnection-requests",
                userA.AccessToken,
                new CreateCoupleDisconnectionRequest("Blocked after 1 day when cooldown is 2 days.")))
            {
                var blockedResp = await client.SendAsync(blockedCooldownReq);
                Assert.Equal(HttpStatusCode.Conflict, blockedResp.StatusCode);
            }

            factory.FakeTime.Advance(TimeSpan.FromDays(1));
            using (var allowedCooldownReq = Authed(
                HttpMethod.Post,
                "/api/couples/current/disconnection-requests",
                userA.AccessToken,
                new CreateCoupleDisconnectionRequest("Allowed once 2-day cooldown has elapsed.")))
            {
                var allowedResp = await client.SendAsync(allowedCooldownReq);
                Assert.Equal(HttpStatusCode.Created, allowedResp.StatusCode);
                var createdAfterCooldown = (await allowedResp.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!;
                using var withdrawReq = Authed(
                    HttpMethod.Post,
                    $"/api/couples/current/disconnection-requests/{createdAfterCooldown.Id}/withdraw",
                    userA.AccessToken);
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(withdrawReq)).StatusCode);
            }

            // 3. PiggyBank & DatePlan runtime settings via Admin API
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowOverTargetContribution, "false");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowCompletedGoalTransaction, "false");

            PiggyBankGoalDetailResponse goal;
            using (var createGoalReq = Authed(
                HttpMethod.Post,
                "/api/piggy-bank/goals",
                userA.AccessToken,
                new CreatePiggyBankGoalRequest("Runtime Piggy Goal", 100m, "VND")))
            {
                var createGoalResp = await client.SendAsync(createGoalReq);
                Assert.Equal(HttpStatusCode.Created, createGoalResp.StatusCode);
                goal = (await createGoalResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
            }

            // Over-target blocked when AllowOverTargetContribution = false
            using (var txBlockedReq = Authed(
                HttpMethod.Post,
                $"/api/piggy-bank/goals/{goal.Id}/transactions",
                userA.AccessToken,
                new CreatePiggyBankTransactionRequest(120m, "Contribution", null, "Too much", goal.RowVersion)))
            {
                txBlockedReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                var txBlockedResp = await client.SendAsync(txBlockedReq);
                Assert.Equal(HttpStatusCode.Conflict, txBlockedResp.StatusCode);
                var body = await txBlockedResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>();
                Assert.Contains(body!.Errors, e => e.Code == ErrorCodes.PiggyAmountExceedsTarget);
            }

            // Enable AllowOverTargetContribution -> over-target succeeds & completes goal
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowOverTargetContribution, "true");
            PiggyBankTransactionResultResponse completedTxResult;
            using (var txAllowedReq = Authed(
                HttpMethod.Post,
                $"/api/piggy-bank/goals/{goal.Id}/transactions",
                userA.AccessToken,
                new CreatePiggyBankTransactionRequest(120m, "Contribution", null, "Allowed over target", goal.RowVersion)))
            {
                txAllowedReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                var txAllowedResp = await client.SendAsync(txAllowedReq);
                Assert.Equal(HttpStatusCode.Created, txAllowedResp.StatusCode);
                completedTxResult = (await txAllowedResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
                Assert.Equal("Completed", completedTxResult.Status);
            }

            // Completed goal transaction blocked while AllowCompletedGoalTransaction = false
            using (var completedBlockedReq = Authed(
                HttpMethod.Post,
                $"/api/piggy-bank/goals/{goal.Id}/transactions",
                userA.AccessToken,
                new CreatePiggyBankTransactionRequest(10m, "Contribution", null, "Blocked completed", completedTxResult.RowVersion)))
            {
                completedBlockedReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                var completedBlockedResp = await client.SendAsync(completedBlockedReq);
                Assert.Equal(HttpStatusCode.Conflict, completedBlockedResp.StatusCode);
                var body = await completedBlockedResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>();
                Assert.Contains(body!.Errors, e => e.Code == ErrorCodes.PiggyGoalCompletedTransactionBlocked);
            }

            // Enable AllowCompletedGoalTransaction -> completed goal transaction succeeds immediately
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowCompletedGoalTransaction, "true");
            using (var completedAllowedReq = Authed(
                HttpMethod.Post,
                $"/api/piggy-bank/goals/{goal.Id}/transactions",
                userA.AccessToken,
                new CreatePiggyBankTransactionRequest(10m, "Contribution", null, "Allowed completed", completedTxResult.RowVersion)))
            {
                completedAllowedReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                var completedAllowedResp = await client.SendAsync(completedAllowedReq);
                Assert.Equal(HttpStatusCode.Created, completedAllowedResp.StatusCode);
                var txResult = (await completedAllowedResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
                Assert.Equal(130m, txResult.CurrentAmount);
            }

            // DatePlan linked goal over-target budget check respects AllowOverTargetContribution toggle
            DatePlanDetailResponse plan;
            using (var createPlanReq = Authed(
                HttpMethod.Post,
                "/api/date-plans",
                userA.AccessToken,
                new CreateDatePlanRequest("Weekend Picnic", "Runtime test", factory.FakeTime.GetUtcNow().UtcDateTime.AddDays(5), "Park", 200m, "VND", null, "Planned")))
            {
                var createPlanResp = await client.SendAsync(createPlanReq);
                Assert.Equal(HttpStatusCode.Created, createPlanResp.StatusCode);
                plan = (await createPlanResp.Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
            }

            var linkedGoalId = plan.LinkedPiggyGoal!.GoalId;
            PiggyBankGoalDetailResponse linkedGoalDetail;
            using (var getGoalReq = Authed(HttpMethod.Get, $"/api/piggy-bank/goals/{linkedGoalId}", userA.AccessToken))
            {
                linkedGoalDetail = (await (await client.SendAsync(getGoalReq)).Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
            }

            using (var overPlanTxReq = Authed(
                HttpMethod.Post,
                $"/api/piggy-bank/goals/{linkedGoalId}/transactions",
                userA.AccessToken,
                new CreatePiggyBankTransactionRequest(250m, "Contribution", null, "Over plan budget", linkedGoalDetail.RowVersion)))
            {
                overPlanTxReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(overPlanTxReq)).StatusCode);
            }

            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowOverTargetContribution, "false");
            using (var updatePlanBlockedReq = Authed(
                HttpMethod.Put,
                $"/api/date-plans/{plan.Id}",
                userA.AccessToken,
                new UpdateDatePlanRequest("Weekend Picnic Renamed", "Runtime test", plan.PlannedAt, "Park", 200m, "VND", null)))
            {
                var resp = await client.SendAsync(updatePlanBlockedReq);
                Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
            }

            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowOverTargetContribution, "true");
            using (var updatePlanAllowedReq = Authed(
                HttpMethod.Put,
                $"/api/date-plans/{plan.Id}",
                userA.AccessToken,
                new UpdateDatePlanRequest("Weekend Picnic Renamed", "Runtime test", plan.PlannedAt, "Park", 200m, "VND", null)))
            {
                var resp = await client.SendAsync(updatePlanAllowedReq);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            }
        }
        finally
        {
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.InvitationExpiryDays, "7");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.CoupleDisconnectionPartnerResponseHours, "72");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.CoupleDisconnectionRequestExpiryDays, "14");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.CoupleDisconnectionAdminRejectCooldownDays, "7");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowOverTargetContribution, "false");
            await UpdateSettingAsync(client, admin.AccessToken, AppSettingKeys.PiggyBankAllowCompletedGoalTransaction, "false");
        }
    }
}
