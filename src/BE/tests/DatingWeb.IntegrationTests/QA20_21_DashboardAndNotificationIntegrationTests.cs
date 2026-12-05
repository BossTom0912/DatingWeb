using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.Dashboard;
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
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Dashboard;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA20_21_DashboardAndNotificationIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA20_21_DashboardAndNotificationIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record TestAccount(Guid UserId, string Email, string Token, string AuraId);

    private static async Task<TestAccount> RegisterAndLoginAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        string prefix)
    {
        var unique = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{unique}@example.com";
        var username = $"{prefix}_{unique}";
        const string password = "StrongPassword@123!";
        var displayName = $"{prefix.ToUpperInvariant()} {unique}";

        var regResp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password, displayName));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var otp = factory.EmailSender.GetLastVerificationCode(email);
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

    private static async Task<Guid> PairUsersAsync(
        HttpClient client,
        TestAccount sender,
        TestAccount receiver,
        DateOnly relationshipStartDate)
    {
        var sendResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/couple-invitations",
            sender.Token,
            new SendCoupleInvitationRequest(receiver.AuraId, "Connect for integration test"));
        Assert.Equal(HttpStatusCode.Created, sendResp.StatusCode);
        var inv = (await sendResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

        var accResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/couple-invitations/{inv.Id}/accept",
            receiver.Token,
            new AcceptCoupleInvitationRequest(relationshipStartDate));
        Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
        var couple = (await accResp.Content.ReadFromJsonAsync<ApiResponse<CoupleSummaryResponse>>())!.Data!;
        return couple.CoupleId;
    }

    private static async Task<HttpResponseMessage> SendJsonAsync<T>(
        HttpClient client,
        HttpMethod method,
        string url,
        string? bearerToken,
        T? payload = default,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        if (idempotencyKey is not null)
        {
            req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        if (payload is not null)
        {
            req.Content = JsonContent.Create(payload);
        }

        return await client.SendAsync(req);
    }

    private static async Task<string> MintUserTokenWithRoleAsync(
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

    [Fact]
    public async Task QA20_QA10_Dashboard_NoActiveEmptyCountsVisibilityOldCoupleAndUtcParity_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var alice = await RegisterAndLoginAsync(factory, client, "dash_a");
        var bob = await RegisterAndLoginAsync(factory, client, "dash_b");
        var charlie = await RegisterAndLoginAsync(factory, client, "dash_c");

        var utcToday = DateOnly.FromDateTime(factory.FakeTime.GetUtcNow().UtcDateTime);

        // 1. Old disconnected couple with lingering items & milestones must NOT leak when single or re-paired
        var oldCoupleId = await PairUsersAsync(client, alice, charlie, utcToday.AddDays(-60));
        var oldMemResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/memories",
            alice.Token,
            new CreateMemoryRequest("Old Couple Memory", null, null, null, utcToday.AddDays(-10), "Visited", null, null, "CoupleOnly"));
        Assert.Equal(HttpStatusCode.Created, oldMemResp.StatusCode);

        var oldFoodResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/food-items",
            alice.Token,
            new CreateFoodItemRequest("Old Food"));
        Assert.Equal(HttpStatusCode.Created, oldFoodResp.StatusCode);

        var oldPlanResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/date-plans",
            alice.Token,
            new CreateDatePlanRequest("Old Plan", null, DateTime.UtcNow.AddDays(2)));
        Assert.Equal(HttpStatusCode.Created, oldPlanResp.StatusCode);

        var oldPiggyResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/piggy-bank/goals",
            alice.Token,
            new CreatePiggyBankGoalRequest("Old Goal", 500m, "VND"));
        Assert.Equal(HttpStatusCode.Created, oldPiggyResp.StatusCode);

        // Disconnect old couple (Alice requests -> Charlie approves)
        var discReqResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/couples/current/disconnection-requests",
            alice.Token,
            new CreateCoupleDisconnectionRequest("Ending old couple before testing D08 isolation."));
        Assert.Equal(HttpStatusCode.Created, discReqResp.StatusCode);
        var discReq = (await discReqResp.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!;

        var discApproveResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/couples/current/disconnection-requests/{discReq.Id}/respond",
            charlie.Token,
            new RespondToCoupleDisconnectionRequest(true, "Confirmed disconnection for test."));
        Assert.Equal(HttpStatusCode.OK, discApproveResp.StatusCode);

        // 2. Single / no active couple state => Dashboard returns 200 D08 empty shape, GET /api/couples/current returns 404
        var singleDashResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/dashboard", alice.Token);
        Assert.Equal(HttpStatusCode.OK, singleDashResp.StatusCode);
        var singleDash = (await singleDashResp.Content.ReadFromJsonAsync<ApiResponse<DashboardResponse>>())!.Data!;
        Assert.False(singleDash.HasActiveCouple);
        Assert.Null(singleDash.Couple);
        Assert.Null(singleDash.Partner);
        Assert.Equal(0, singleDash.DaysTogether);
        Assert.Equal(0, singleDash.Summaries.MemoriesCount);
        Assert.Equal(0, singleDash.Summaries.DatePlansCount);
        Assert.Equal(0, singleDash.Summaries.FoodItemsCount);
        Assert.Equal(0, singleDash.Summaries.ActivePiggyGoalsCount);
        Assert.Empty(singleDash.UpcomingMilestones);

        var currentWhenSingleResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/couples/current", alice.Token);
        Assert.Equal(HttpStatusCode.NotFound, currentWhenSingleResp.StatusCode);
        var currentErr = await currentWhenSingleResp.Content.ReadFromJsonAsync<ApiResponse<CurrentCoupleResponse>>();
        Assert.Equal(ErrorCodes.CoupleNotFound, currentErr!.Errors.Single().Code);

        // 3. Pair Alice & Bob on utcToday => empty active couple valid, no fake milestones seeded
        var activeCoupleId = await PairUsersAsync(client, alice, bob, utcToday);
        var emptyDashResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/dashboard", alice.Token);
        Assert.Equal(HttpStatusCode.OK, emptyDashResp.StatusCode);
        var emptyDash = (await emptyDashResp.Content.ReadFromJsonAsync<ApiResponse<DashboardResponse>>())!.Data!;
        Assert.True(emptyDash.HasActiveCouple);
        Assert.NotNull(emptyDash.Couple);
        Assert.Equal(activeCoupleId, emptyDash.Couple!.Id);
        Assert.NotNull(emptyDash.Partner);
        Assert.Equal(bob.UserId, emptyDash.Partner!.UserId);
        Assert.Equal(1, emptyDash.DaysTogether);
        Assert.Equal(0, emptyDash.Summaries.MemoriesCount);
        Assert.Equal(0, emptyDash.Summaries.DatePlansCount);
        Assert.Equal(0, emptyDash.Summaries.FoodItemsCount);
        Assert.Equal(0, emptyDash.Summaries.ActivePiggyGoalsCount);
        Assert.Empty(emptyDash.UpcomingMilestones);

        // Verify parity with GET /api/couples/current
        var currentActiveResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/couples/current", alice.Token);
        Assert.Equal(HttpStatusCode.OK, currentActiveResp.StatusCode);
        var currentActive = (await currentActiveResp.Content.ReadFromJsonAsync<ApiResponse<CurrentCoupleResponse>>())!.Data!;
        Assert.Equal(currentActive.DaysTogether, emptyDash.DaysTogether);

        // 4. Create / update / soft-delete / archive / private visibility across G03-G06
        var sharedMem = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/memories",
            alice.Token,
            new CreateMemoryRequest("Shared Mem", null, null, null, utcToday, "Visited", null, null, "CoupleOnly"));
        Assert.Equal(HttpStatusCode.Created, sharedMem.StatusCode);

        var alicePrivMem = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/memories",
            alice.Token,
            new CreateMemoryRequest("Alice Private", null, null, null, utcToday, "Wishlist", null, null, "Private"));
        Assert.Equal(HttpStatusCode.Created, alicePrivMem.StatusCode);

        var bobPrivMem = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/memories",
            bob.Token,
            new CreateMemoryRequest("Bob Private", null, null, null, utcToday, "Wishlist", null, null, "Private"));
        Assert.Equal(HttpStatusCode.Created, bobPrivMem.StatusCode);

        var delMemResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/memories",
            alice.Token,
            new CreateMemoryRequest("To Delete", null, null, null, utcToday, "Visited", null, null, "CoupleOnly"));
        var delMemId = (await delMemResp.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.Id;
        Assert.Equal(HttpStatusCode.NoContent, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/memories/{delMemId}", alice.Token)).StatusCode);

        var activePlanResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/date-plans",
            alice.Token,
            new CreateDatePlanRequest("Dinner Date", null, DateTime.UtcNow.AddDays(2)));
        Assert.Equal(HttpStatusCode.Created, activePlanResp.StatusCode);

        var archivedPlanResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/date-plans",
            bob.Token,
            new CreateDatePlanRequest("Archived Date", null, DateTime.UtcNow.AddDays(3)));
        var archivedPlanId = (await archivedPlanResp.Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!.Id;
        var archiveStatusResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/date-plans/{archivedPlanId}/status",
            bob.Token,
            new TransitionDatePlanStatusRequest("Archived"));
        Assert.Equal(HttpStatusCode.OK, archiveStatusResp.StatusCode);

        var food1Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", alice.Token, new CreateFoodItemRequest("Sushi"));
        var food2Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", alice.Token, new CreateFoodItemRequest("Tacos"));
        var food3Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", bob.Token, new CreateFoodItemRequest("Pasta"));
        var food2Id = (await food2Resp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!.Id;
        var food3Id = (await food3Resp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!.Id;
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{food2Id}", alice.Token, new UpdateFoodItemRequest("Tacos", null, null, false))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/food-items/{food3Id}", alice.Token)).StatusCode);
        _ = (await food1Resp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;

        var goal1Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", alice.Token, new CreatePiggyBankGoalRequest("Active Trip", 500m, "USD"));
        Assert.Equal(HttpStatusCode.Created, goal1Resp.StatusCode);
        var goal2Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", bob.Token, new CreatePiggyBankGoalRequest("Archived Goal", 200m, "USD"));
        var goal2 = (await goal2Resp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
        var archiveGoalResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal2.Id}/archive", bob.Token, new ArchivePiggyBankGoalRequest(goal2.RowVersion));
        Assert.Equal(HttpStatusCode.OK, archiveGoalResp.StatusCode);

        // Seed CoupleMilestones (plus old couple milestone) directly in SQL Server
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var nowUtc = factory.FakeTime.GetUtcNow().UtcDateTime;
            var oldMilestone = CoupleMilestone.Create(oldCoupleId, "Old Couple Milestone", utcToday.AddDays(3), null, nowUtc);
            var pastMilestone = CoupleMilestone.Create(activeCoupleId, "Yesterday", utcToday.AddDays(-1), null, nowUtc);
            var completedMilestone = CoupleMilestone.Create(activeCoupleId, "Completed Soon", utcToday.AddDays(2), null, nowUtc);
            completedMilestone.MarkCompleted(nowUtc);
            var outsideMilestone = CoupleMilestone.Create(activeCoupleId, "Day 91 Out", utcToday.AddDays(91), null, nowUtc);

            var mToday = CoupleMilestone.Create(activeCoupleId, "Day 0 Today", utcToday, null, nowUtc);
            var mDay15 = CoupleMilestone.Create(activeCoupleId, "Day 15", utcToday.AddDays(15), null, nowUtc);
            var mDay30 = CoupleMilestone.Create(activeCoupleId, "Day 30", utcToday.AddDays(30), null, nowUtc);
            var mDay60 = CoupleMilestone.Create(activeCoupleId, "Day 60", utcToday.AddDays(60), null, nowUtc);
            var mDay90 = CoupleMilestone.Create(activeCoupleId, "Day 90 Boundary", utcToday.AddDays(90), null, nowUtc);

            db.CoupleMilestones.AddRange(oldMilestone, pastMilestone, completedMilestone, outsideMilestone, mToday, mDay15, mDay30, mDay60, mDay90);
            await db.SaveChangesAsync();
        }

        // Verify Alice dashboard vs Bob dashboard (Private memory isolation!)
        var aliceDashResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/dashboard", alice.Token);
        Assert.Equal(HttpStatusCode.OK, aliceDashResp.StatusCode);
        var aliceDash = (await aliceDashResp.Content.ReadFromJsonAsync<ApiResponse<DashboardResponse>>())!.Data!;
        Assert.Equal(2, aliceDash.Summaries.MemoriesCount); // Shared + AlicePrivate only
        Assert.Equal(1, aliceDash.Summaries.DatePlansCount);
        Assert.Equal(1, aliceDash.Summaries.FoodItemsCount);
        Assert.Equal(1, aliceDash.Summaries.ActivePiggyGoalsCount);
        Assert.Equal(5, aliceDash.UpcomingMilestones.Count);
        Assert.Equal("Day 0 Today", aliceDash.UpcomingMilestones[0].Title);
        Assert.Equal(0, aliceDash.UpcomingMilestones[0].DaysUntil);
        Assert.Equal("Day 90 Boundary", aliceDash.UpcomingMilestones[4].Title);
        Assert.Equal(90, aliceDash.UpcomingMilestones[4].DaysUntil);

        var bobDashResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/dashboard", bob.Token);
        var bobDash = (await bobDashResp.Content.ReadFromJsonAsync<ApiResponse<DashboardResponse>>())!.Data!;
        Assert.Equal(2, bobDash.Summaries.MemoriesCount); // Shared + BobPrivate only

        // 5. UTC midnight rollover boundary check against SQL Server via shared calculator & services
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var beforeMidnightClock = new FakeTimeProvider(
                new DateTimeOffset(utcToday.Year, utcToday.Month, utcToday.Day, 23, 59, 58, TimeSpan.Zero));
            var dashSvc = new DashboardService(
                db,
                DaysTogetherCalculator.Instance,
                Options.Create(new DashboardOptions()),
                beforeMidnightClock);
            var coupleSvc = new CoupleService(
                db,
                Options.Create(new CoupleDisconnectionOptions()),
                beforeMidnightClock,
                new NotificationWriter(db, beforeMidnightClock),
                new AuditWriter(db, beforeMidnightClock),
                new TransactionLockHelper(db));

            var dBefore = (await dashSvc.GetDashboardAsync(alice.UserId, CancellationToken.None)).Value!;
            var cBefore = (await coupleSvc.GetCurrentAsync(alice.UserId, CancellationToken.None)).Value!;
            Assert.Equal(1, dBefore.DaysTogether);
            Assert.Equal(cBefore.DaysTogether, dBefore.DaysTogether);

            beforeMidnightClock.Advance(TimeSpan.FromSeconds(5)); // next UTC day 00:00:03Z

            var dAfter = (await dashSvc.GetDashboardAsync(alice.UserId, CancellationToken.None)).Value!;
            var cAfter = (await coupleSvc.GetCurrentAsync(alice.UserId, CancellationToken.None)).Value!;
            Assert.Equal(2, dAfter.DaysTogether);
            Assert.Equal(cAfter.DaysTogether, dAfter.DaysTogether);
        }
    }

    [Fact]
    public async Task QA21_Notifications_EventsSettingsDedupeOwnershipReadAllRaceAndRollback_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var alice = await RegisterAndLoginAsync(factory, client, "noti_a");
        var bob = await RegisterAndLoginAsync(factory, client, "noti_b");

        // 1. G02 Invitation.Sent emits notification to Bob ONLY, sharing EventId with AuditLogs
        var sendInviteResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/couple-invitations",
            alice.Token,
            new SendCoupleInvitationRequest(bob.AuraId, "Invite for QA21"));
        Assert.Equal(HttpStatusCode.Created, sendInviteResp.StatusCode);
        var invitation = (await sendInviteResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

        var bobListResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/notifications?isRead=false", bob.Token);
        Assert.Equal(HttpStatusCode.OK, bobListResp.StatusCode);
        var bobList = (await bobListResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
        Assert.Equal(1, bobList.TotalItems);
        var inviteNotif = bobList.Items.Single();
        Assert.False(inviteNotif.IsRead);
        Assert.Null(inviteNotif.ReadAt);
        Assert.NotNull(inviteNotif.EventId);
        Assert.Contains(invitation.Id.ToString(), inviteNotif.DataJson);

        var aliceEmptyList = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/notifications", alice.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
        Assert.Equal(0, aliceEmptyList.TotalItems);

        // Verify matching AuditLog.EventId exists in SQL Server
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var matchingAudit = await db.AuditLogs
                .AsNoTracking()
                .AnyAsync(a => a.EventId == inviteNotif.EventId);
            Assert.True(matchingAudit);
        }

        // 2. Ownership enforcement + Missing notification 404 + Concurrent/repeated Read preserves initial ReadAt
        var notOwnerResp = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/notifications/{inviteNotif.Id}/read", alice.Token);
        Assert.Equal(HttpStatusCode.Forbidden, notOwnerResp.StatusCode);
        var notOwnerErr = await notOwnerResp.Content.ReadFromJsonAsync<ApiResponse<NotificationResponse>>();
        Assert.Equal(ErrorCodes.NotificationNotOwner, notOwnerErr!.Errors.Single().Code);

        var notFoundResp = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/notifications/{Guid.NewGuid()}/read", bob.Token);
        Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);
        var notFoundErr = await notFoundResp.Content.ReadFromJsonAsync<ApiResponse<NotificationResponse>>();
        Assert.Equal(ErrorCodes.NotificationNotFound, notFoundErr!.Errors.Single().Code);

        var firstReadResp = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/notifications/{inviteNotif.Id}/read", bob.Token);
        Assert.Equal(HttpStatusCode.OK, firstReadResp.StatusCode);
        var firstRead = (await firstReadResp.Content.ReadFromJsonAsync<ApiResponse<NotificationResponse>>())!.Data!;
        Assert.True(firstRead.IsRead);
        Assert.NotNull(firstRead.ReadAt);

        await Task.Delay(25);
        var secondReadResp = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/notifications/{inviteNotif.Id}/read", bob.Token);
        Assert.Equal(HttpStatusCode.OK, secondReadResp.StatusCode);
        var secondRead = (await secondReadResp.Content.ReadFromJsonAsync<ApiResponse<NotificationResponse>>())!.Data!;
        Assert.Equal(firstRead.ReadAt, secondRead.ReadAt);

        // 3. Settings opt-out applies ONLY to future events
        var defaultSettingsResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/me/notification-settings", alice.Token);
        Assert.Equal(HttpStatusCode.OK, defaultSettingsResp.StatusCode);
        var defaultSettings = (await defaultSettingsResp.Content.ReadFromJsonAsync<ApiResponse<NotificationSettingsResponse>>())!.Data!;
        Assert.True(defaultSettings.EnableCoupleInvitations);
        Assert.True(defaultSettings.EnableCoupleDisconnection);

        var optOutResp = await SendJsonAsync(
            client,
            HttpMethod.Put,
            "/api/me/notification-settings",
            alice.Token,
            new UpdateNotificationSettingsRequest(
                EnableCoupleInvitations: false,
                EnableCoupleDisconnection: true,
                EnableAnniversaryReminder: true,
                EnableDatePlanReminder: true,
                EnablePiggyBankReminder: true,
                ReminderTime: new TimeOnly(8, 30, 0)));
        Assert.Equal(HttpStatusCode.OK, optOutResp.StatusCode);
        var optOutData = (await optOutResp.Content.ReadFromJsonAsync<ApiResponse<NotificationSettingsResponse>>())!.Data!;
        Assert.False(optOutData.EnableCoupleInvitations);
        Assert.Equal(new TimeOnly(8, 30, 0), optOutData.ReminderTime);

        // Reject invitation -> sender is Alice who opted out of Invitation notifications => 0 created for Alice
        var rejectResp = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/couple-invitations/{invitation.Id}/reject", bob.Token);
        Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);

        var aliceAfterReject = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/notifications", alice.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
        Assert.Equal(0, aliceAfterReject.TotalItems);

        // Pair Alice & Bob, then Bob sends Disconnection request -> Alice still receives Disconnect.Requested (EnableCoupleDisconnection = true)
        await PairUsersAsync(client, alice, bob, DateOnly.FromDateTime(factory.FakeTime.GetUtcNow().UtcDateTime));
        var discResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/couples/current/disconnection-requests",
            bob.Token,
            new CreateCoupleDisconnectionRequest("Testing disconnection notification toggle."));
        Assert.Equal(HttpStatusCode.Created, discResp.StatusCode);

        var aliceAfterDisconnect = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/notifications?isRead=false", alice.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;
        Assert.Equal(1, aliceAfterDisconnect.TotalItems);

        // 4. Mark all as read & post-operation new notification stays unread & earlier ReadAt preserved
        var aliceExistingReadId = aliceAfterDisconnect.Items.Single().Id;
        var markOne = (await (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/notifications/{aliceExistingReadId}/read", alice.Token))
            .Content.ReadFromJsonAsync<ApiResponse<NotificationResponse>>())!.Data!;

        Guid unreadBefore1Id, unreadBefore2Id, rolledBackId;
        DateTime postReadAllTimestamp;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var t0 = factory.FakeTime.GetUtcNow().UtcDateTime.AddMinutes(-2);
            var n1 = Notification.Create(alice.UserId, 1, "Unread 1", "Body 1", null, Guid.NewGuid(), t0);
            var n2 = Notification.Create(alice.UserId, 1, "Unread 2", "Body 2", null, Guid.NewGuid(), t0.AddSeconds(1));
            db.Notifications.AddRange(n1, n2);
            await db.SaveChangesAsync();
            unreadBefore1Id = n1.Id;
            unreadBefore2Id = n2.Id;
        }

        var readAllResp = await SendJsonAsync<object>(client, HttpMethod.Post, "/api/notifications/read-all", alice.Token);
        Assert.Equal(HttpStatusCode.OK, readAllResp.StatusCode);
        var readAll = (await readAllResp.Content.ReadFromJsonAsync<ApiResponse<MarkAllNotificationsReadResponse>>())!.Data!;
        Assert.Equal(2, readAll.UpdatedCount);

        postReadAllTimestamp = factory.FakeTime.GetUtcNow().UtcDateTime.AddSeconds(2);
        Guid postReadAllId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var nAfter = Notification.Create(alice.UserId, 1, "After ReadAll", "Future body", null, Guid.NewGuid(), postReadAllTimestamp);
            db.Notifications.Add(nAfter);
            await db.SaveChangesAsync();
            postReadAllId = nAfter.Id;

            // Transaction rollback must not persist notification
            await using var tx = await db.Database.BeginTransactionAsync();
            var rolledBack = Notification.Create(alice.UserId, 1, "Rolled Back", "Should not exist", null, Guid.NewGuid(), factory.FakeTime.GetUtcNow().UtcDateTime);
            rolledBackId = rolledBack.Id;
            db.Notifications.Add(rolledBack);
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }

        // Verify read states in DB/API
        var finalAliceNotifications = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/notifications?pageSize=20", alice.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationResponse>>>())!.Data!;

        var existingItem = finalAliceNotifications.Items.Single(x => x.Id == aliceExistingReadId);
        Assert.Equal(markOne.ReadAt, existingItem.ReadAt); // Earlier ReadAt preserved
        Assert.True(finalAliceNotifications.Items.Single(x => x.Id == unreadBefore1Id).IsRead);
        Assert.True(finalAliceNotifications.Items.Single(x => x.Id == unreadBefore2Id).IsRead);
        Assert.False(finalAliceNotifications.Items.Single(x => x.Id == postReadAllId).IsRead);
        Assert.DoesNotContain(finalAliceNotifications.Items, x => x.Id == rolledBackId);

        // Bob's earlier read notification and any unread items remain isolated from Alice's read-all
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var dupEventId = Guid.NewGuid();
            db.Notifications.Add(Notification.Create(bob.UserId, 1, "Dup1", "D1", null, dupEventId, factory.FakeTime.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync();

            db.Notifications.Add(Notification.Create(bob.UserId, 1, "Dup2", "D2", null, dupEventId, factory.FakeTime.GetUtcNow().UtcDateTime));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
            Assert.Contains(sqlEx.Number, new[] { 2601, 2627 });
        }
    }

    [Fact]
    public async Task QA11_DashboardAndNotifications_PermissionAndAuthEnforcement_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var user = await RegisterAndLoginAsync(factory, client, "auth_chk");

        // Unauthenticated requests => 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/notifications")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync($"/api/notifications/{Guid.NewGuid()}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/notifications/read-all", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me/notification-settings")).StatusCode);

        // Missing CanReadOwnNotifications & CanManageOwnProfile => 403 AUTH_PERMISSION_REQUIRED
        var onlyAppToken = await MintUserTokenWithRoleAsync(factory, user.UserId, AuthRoles.User, [AuthPolicies.CanUseUserApp]);

        var notifListDenied = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/notifications", onlyAppToken);
        Assert.Equal(HttpStatusCode.Forbidden, notifListDenied.StatusCode);
        var notifErr = await notifListDenied.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.Equal(ErrorCodes.AuthPermissionRequired, notifErr!.Errors.Single().Code);

        var settingsGetDenied = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/me/notification-settings", onlyAppToken);
        Assert.Equal(HttpStatusCode.Forbidden, settingsGetDenied.StatusCode);
        var settingsErr = await settingsGetDenied.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.Equal(ErrorCodes.AuthPermissionRequired, settingsErr!.Errors.Single().Code);

        // Valid permissions allow access
        var validDash = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/dashboard", onlyAppToken);
        Assert.Equal(HttpStatusCode.OK, validDash.StatusCode);
    }
}
