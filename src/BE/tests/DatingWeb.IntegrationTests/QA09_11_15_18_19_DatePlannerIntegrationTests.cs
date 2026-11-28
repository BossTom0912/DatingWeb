using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.DatePlans;
using DatingWeb.Infrastructure.Files;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA09_11_15_18_19_DatePlannerIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA09_11_15_18_19_DatePlannerIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record TestAccount(Guid UserId, string Email, string Token, string AuraId);

    [Fact]
    public async Task QA09_QA15_EmptyStateCreateBudgetTimeRoundTripChecklistProgressAndLifecycle_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        // 0. Single unpaired user -> 404 COUPLE_NOT_FOUND
        var lonely = await RegisterAndLoginAsync(factory, client, "g05_single");
        var lonelyList = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans", lonely.Token);
        Assert.Equal(HttpStatusCode.NotFound, lonelyList.StatusCode);
        await AssertErrorCodeAsync(lonelyList, ErrorCodes.CoupleNotFound);

        var lonelyCreate = await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", lonely.Token,
            new CreateDatePlanRequest("Lonely Plan", PlannedAt: new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(HttpStatusCode.NotFound, lonelyCreate.StatusCode);

        // Setup Couple 1 (A + B)
        var userA = await RegisterAndLoginAsync(factory, client, "g05_q09_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g05_q09_b");
        var coupleId = await PairUsersAsync(client, userA, userB);

        // 1. Empty state for newly paired couple
        var emptyResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans", userA.Token);
        Assert.Equal(HttpStatusCode.OK, emptyResp.StatusCode);
        var emptyPage = (await emptyResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Empty(emptyPage.Items);
        Assert.Equal(0, emptyPage.TotalItems);

        // 2. Reject invalid initial statuses (Done, Cancelled, Archived)
        foreach (var badStatus in new[] { "Done", "Cancelled", "Archived" })
        {
            var resp = await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
                new CreateDatePlanRequest(
                    "Invalid Status Plan",
                    PlannedAt: new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc),
                    Status: badStatus));
            Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
            await AssertErrorCodeAsync(resp, ErrorCodes.DatePlanInvalidStatusTransition);
        }

        // 3. Reject invalid budget combinations & precision & currency format
        var invalidBudgets = new (decimal? Amount, string? Currency)[]
        {
            (100m, null),
            (null, "VND"),
            (0m, "VND"),
            (-50m, "VND"),
            (10.123m, "USD"),
            (100m, "usd"),
            (100m, "VN")
        };

        foreach (var (amount, currency) in invalidBudgets)
        {
            var badBudgetResp = await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
                new CreateDatePlanRequest(
                    "Bad Budget",
                    PlannedAt: new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc),
                    BudgetAmount: amount,
                    CurrencyCode: currency));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, badBudgetResp.StatusCode);
        }

        // 4. Create Plan 1 with +07:00 PlannedAt, budget, AND spoofed progressPercent=99 (must ignore and return 0)
        // 2026-12-25T23:30:00+07:00 == 2026-12-25T16:30:00Z (local date in Asia/Ho_Chi_Minh = 2026-12-25)
        var createPlan1Json = """
            {
              "title": "Christmas Rooftop Dinner",
              "description": "Candlelight evening",
              "plannedAt": "2026-12-25T23:30:00+07:00",
              "locationName": "District 1 Skybar",
              "budgetAmount": 1250000.50,
              "currencyCode": "VND",
              "status": "Draft",
              "progressPercent": 99
            }
            """;
        var createPlan1Resp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token, createPlan1Json);
        Assert.Equal(HttpStatusCode.Created, createPlan1Resp.StatusCode);
        var plan1RawBody = await createPlan1Resp.Content.ReadAsStringAsync();
        Assert.Contains("\"plannedAt\":\"2026-12-25T16:30:00Z\"", plan1RawBody);

        var plan1 = JsonSerializer.Deserialize<ApiResponse<DatePlanDetailResponse>>(plan1RawBody, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Data!;
        Assert.Equal("Draft", plan1.Status);
        Assert.Equal((byte)0, plan1.ProgressPercent);
        Assert.Equal(DateTimeKind.Utc, plan1.PlannedAt.Kind);
        Assert.Equal(new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc), plan1.PlannedAt);
        Assert.Equal(new DateOnly(2026, 12, 25), plan1.PlannedLocalDate);
        Assert.Equal("Asia/Ho_Chi_Minh", plan1.TimeZoneId);
        Assert.Equal(1250000.50m, plan1.BudgetAmount);
        Assert.Equal("VND", plan1.CurrencyCode);

        // Create Plan 2 in Planned at 2026-12-25T17:30:00Z == 2026-12-26T00:30:00+07:00 -> PlannedLocalDate = 2026-12-26
        var createPlan2Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userB.Token,
            new CreateDatePlanRequest(
                "Midnight Coffee",
                PlannedAt: new DateTime(2026, 12, 25, 17, 30, 0, DateTimeKind.Utc),
                LocationName: "Saigon",
                Status: "Planned"));
        Assert.Equal(HttpStatusCode.Created, createPlan2Resp.StatusCode);
        var plan2 = (await createPlan2Resp.Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal("Planned", plan2.Status);
        Assert.Equal(new DateOnly(2026, 12, 26), plan2.PlannedLocalDate);
        Assert.Null(plan2.BudgetAmount);
        Assert.Null(plan2.CurrencyCode);

        // Reject non-ISO plannedAt formats on POST create (G05-F01)
        foreach (var badPlannedAtJson in new[]
        {
            """{"title":"Time Only","plannedAt":"12:30:00"}""",
            """{"title":"Slash Date","plannedAt":"01/02/2026"}""",
            """{"title":"Date Only","plannedAt":"2026-12-25"}"""
        })
        {
            var badCreateResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token, badPlannedAtJson);
            Assert.Equal(HttpStatusCode.BadRequest, badCreateResp.StatusCode);
        }

        // 5. Local date range filter respects Asia/Ho_Chi_Minh boundary (only Plan 1 on 2026-12-25) & toDate=9999-12-31 (G05-F03)
        var filterDay1Resp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans?fromDate=2026-12-25&toDate=2026-12-25", userA.Token);
        Assert.Equal(HttpStatusCode.OK, filterDay1Resp.StatusCode);
        var filterDay1 = (await filterDay1Resp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(1, filterDay1.TotalItems);
        Assert.Equal(plan1.Id, filterDay1.Items.Single().Id);

        var maxToDateResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans?toDate=9999-12-31", userA.Token);
        Assert.Equal(HttpStatusCode.OK, maxToDateResp.StatusCode);
        var maxToDatePage = (await maxToDateResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(2, maxToDatePage.TotalItems);

        // Reject non-ISO plannedAt formats on PUT update without mutating existing plan (G05-F01)
        foreach (var badPutJson in new[]
        {
            """{"title":"Mutated Time","plannedAt":"12:30:00"}""",
            """{"title":"Mutated Slash","plannedAt":"01/02/2026"}"""
        })
        {
            var badUpdateResp = await SendRawJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userA.Token, badPutJson);
            Assert.Equal(HttpStatusCode.BadRequest, badUpdateResp.StatusCode);
        }

        var unchangedAfterBadPut = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal("Christmas Rooftop Dinner", unchangedAfterBadPut.Title);
        Assert.Equal(new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc), unchangedAfterBadPut.PlannedAt);

        // Update Plan 1 clearing budget back to null/null
        var clearBudgetResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userA.Token,
            new UpdateDatePlanRequest(
                "Christmas Rooftop Dinner Updated",
                "Candlelight evening updated",
                new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc),
                "District 1 Skybar",
                BudgetAmount: null,
                CurrencyCode: null));
        Assert.Equal(HttpStatusCode.OK, clearBudgetResp.StatusCode);
        var updatedPlan1 = (await clearBudgetResp.Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Null(updatedPlan1.BudgetAmount);
        Assert.Null(updatedPlan1.CurrencyCode);
        Assert.Equal("Christmas Rooftop Dinner Updated", updatedPlan1.Title);

        // Description-only update on Plan 1 must persist and record distinct Old/New Description in AuditLogs (G05-F02)
        factory.FakeTime.Advance(TimeSpan.FromSeconds(1));
        var descOnlyPlanResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userA.Token,
            new UpdateDatePlanRequest(
                updatedPlan1.Title,
                "Candlelight evening description-only v2",
                updatedPlan1.PlannedAt,
                updatedPlan1.LocationName,
                BudgetAmount: null,
                CurrencyCode: null));
        Assert.Equal(HttpStatusCode.OK, descOnlyPlanResp.StatusCode);
        Assert.Equal("Candlelight evening description-only v2",
            (await descOnlyPlanResp.Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!.Description);

        // 6. Direct SQL Server CHECK constraint enforcement (CK_DatePlans_Budget & CK_DatePlanActivities_TimeRange)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.DatePlans (CoupleId, Title, PlannedAt, BudgetAmount, CurrencyCode, CreatedByUserId) VALUES ({0}, 'Bad Budget', SYSUTCDATETIME(), 100.00, NULL, {1})",
                coupleId, userA.UserId));

            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.DatePlans (CoupleId, Title, PlannedAt, BudgetAmount, CurrencyCode, CreatedByUserId) VALUES ({0}, 'Bad ISO', SYSUTCDATETIME(), 100.00, 'usd', {1})",
                coupleId, userA.UserId));

            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.DatePlanActivities (DatePlanId, StartTime, EndTime, Title) VALUES ({0}, '21:00:00', '20:00:00', 'Overnight')",
                plan1.Id));
        }

        // 7. Activity validation (reject startAt/endAt, HH:mm, overnight; allow equal StartTime==EndTime) + CRUD
        var legacyStartAtJson = """{"title":"Bad","startTime":"18:00:00","startAt":"2026-12-25T18:00:00Z"}""";
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userA.Token, legacyStartAtJson)).StatusCode);

        var shortFormatResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("Short Time", "18:00", "19:00"));
        Assert.Equal(HttpStatusCode.BadRequest, shortFormatResp.StatusCode);

        var overnightResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("Overnight", "22:00:00", "01:00:00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overnightResp.StatusCode);

        var act1Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("Dinner Reservation", "18:30:00", "20:00:00", "2nd floor window", "Rooftop", 1));
        Assert.Equal(HttpStatusCode.Created, act1Resp.StatusCode);
        var act1 = (await act1Resp.Content.ReadFromJsonAsync<ApiResponse<DatePlanActivityResponse>>())!.Data!;
        Assert.Equal("18:30:00", act1.StartTime);
        Assert.Equal("20:00:00", act1.EndTime);

        var act2Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userB.Token,
            new CreateDatePlanActivityRequest("Midnight Toast", "23:59:00", "23:59:00", null, "Terrace", 2));
        Assert.Equal(HttpStatusCode.Created, act2Resp.StatusCode);
        var act2 = (await act2Resp.Content.ReadFromJsonAsync<ApiResponse<DatePlanActivityResponse>>())!.Data!;

        var updActResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/activities/{act1.Id}", userB.Token,
            new UpdateDatePlanActivityRequest("Dinner Reservation Updated", "19:00:00", "20:30:00", "Balcony", "Rooftop", 1));
        Assert.Equal(HttpStatusCode.OK, updActResp.StatusCode);

        // Description-only update on Activity 1 must record distinct Old/New Description in AuditLogs (G05-F02)
        factory.FakeTime.Advance(TimeSpan.FromSeconds(1));
        var descOnlyActResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/activities/{act1.Id}", userB.Token,
            new UpdateDatePlanActivityRequest("Dinner Reservation Updated", "19:00:00", "20:30:00", "Window table description v2", "Rooftop", 1));
        Assert.Equal(HttpStatusCode.OK, descOnlyActResp.StatusCode);
        Assert.Equal("Window table description v2",
            (await descOnlyActResp.Content.ReadFromJsonAsync<ApiResponse<DatePlanActivityResponse>>())!.Data!.Description);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();

            var latestPlanAudit = await db.AuditLogs.AsNoTracking()
                .Where(a => a.EntityName == "DatePlan" && a.EntityId == plan1.Id && a.Action == "DatePlan.Updated")
                .OrderByDescending(a => a.CreatedAt)
                .FirstAsync();
            Assert.Contains("Candlelight evening updated", latestPlanAudit.OldValueJson);
            Assert.Contains("Candlelight evening description-only v2", latestPlanAudit.NewValueJson);
            Assert.NotEqual(latestPlanAudit.OldValueJson, latestPlanAudit.NewValueJson);

            var latestActAudit = await db.AuditLogs.AsNoTracking()
                .Where(a => a.EntityName == "DatePlanActivity" && a.EntityId == act1.Id && a.Action == "DatePlanActivity.Updated")
                .OrderByDescending(a => a.CreatedAt)
                .FirstAsync();
            Assert.Contains("Balcony", latestActAudit.OldValueJson);
            Assert.Contains("Window table description v2", latestActAudit.NewValueJson);
            Assert.NotEqual(latestActAudit.OldValueJson, latestActAudit.NewValueJson);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/activities/{act2.Id}", userA.Token)).StatusCode);

        // 8. Checklist items (accept both 'title' and 'text' alias) & progress recalculation
        var chk1Resp = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items", userA.Token,
            """{"title":"Book table","sortOrder":1}""");
        Assert.Equal(HttpStatusCode.Created, chk1Resp.StatusCode);
        var chk1 = (await chk1Resp.Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
        Assert.Equal("Book table", chk1.Title);
        Assert.Equal((byte)0, chk1.ProgressPercent);

        var chk2Resp = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items", userB.Token,
            """{"text":"Bring flowers","sortOrder":2}""");
        Assert.Equal(HttpStatusCode.Created, chk2Resp.StatusCode);
        var chk2 = (await chk2Resp.Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;

        var chk3Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items", userA.Token,
            new CreateDatePlanChecklistItemRequest(Title: "Charge camera", SortOrder: 3));
        Assert.Equal(HttpStatusCode.Created, chk3Resp.StatusCode);
        var chk3 = (await chk3Resp.Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;

        // 1/3 -> 33%, 2/3 -> 67%, 3/3 -> 100%, untick -> 67%, delete uncompleted -> 100%
        var comp1 = (await (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{chk1.Id}/complete", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
        Assert.True(comp1.IsCompleted);
        Assert.Equal((byte)33, comp1.ProgressPercent);

        var comp2 = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{chk2.Id}/complete", userB.Token,
            new CompleteDatePlanChecklistItemRequest(true))).Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
        Assert.True(comp2.IsCompleted);
        Assert.Equal((byte)67, comp2.ProgressPercent);

        var comp3 = (await (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{chk3.Id}/complete", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
        Assert.Equal((byte)100, comp3.ProgressPercent);

        var untick3 = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{chk3.Id}/complete", userA.Token,
            new CompleteDatePlanChecklistItemRequest(false))).Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
        Assert.False(untick3.IsCompleted);
        Assert.Equal((byte)67, untick3.ProgressPercent);

        Assert.Equal(HttpStatusCode.NoContent, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/checklist-items/{chk3.Id}", userA.Token)).StatusCode);

        var detailAfterChkDelete = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal((byte)100, detailAfterChkDelete.ProgressPercent);

        // 9. Lifecycle transitions & freeze checks
        // Draft cannot transition directly to Done
        var draftToDoneResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Done"));
        Assert.Equal(HttpStatusCode.Conflict, draftToDoneResp.StatusCode);
        await AssertErrorCodeAsync(draftToDoneResp, ErrorCodes.DatePlanInvalidStatusTransition);

        // Diary cannot be added in Draft or Planned
        var diaryDraftResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("Too early"));
        Assert.Equal(HttpStatusCode.Conflict, diaryDraftResp.StatusCode);

        // Plan 1: Draft -> Planned -> Done
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Planned"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userB.Token,
            new TransitionDatePlanStatusRequest("Done"))).StatusCode);

        // In Done: core update, activity CRUD, and checklist mutations are ALL blocked!
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userA.Token,
            new UpdateDatePlanRequest("Frozen", PlannedAt: new DateTime(2026, 12, 25, 16, 30, 0, DateTimeKind.Utc)))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("Late act", "10:00:00"))).StatusCode);

        var blockedChecklistAdd = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items", userA.Token,
            new CreateDatePlanChecklistItemRequest(Title: "Late item"));
        Assert.Equal(HttpStatusCode.Conflict, blockedChecklistAdd.StatusCode);
        await AssertErrorCodeAsync(blockedChecklistAdd, ErrorCodes.DatePlanChecklistMutationBlocked);

        var blockedChecklistComplete = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{chk1.Id}/complete", userA.Token);
        Assert.Equal(HttpStatusCode.Conflict, blockedChecklistComplete.StatusCode);
        await AssertErrorCodeAsync(blockedChecklistComplete, ErrorCodes.DatePlanChecklistMutationBlocked);

        // Diary creation IS allowed in Done
        var noteResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("Wonderful night", "Happy", "CoupleOnly"));
        Assert.Equal(HttpStatusCode.Created, noteResp.StatusCode);

        // Plan 2: Planned -> Cancelled; Cancelled cannot -> Done/Planned, checklist blocked, CAN -> Archived
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Cancelled"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Done"))).StatusCode);
        var cancelledChkResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/checklist-items", userA.Token,
            new CreateDatePlanChecklistItemRequest(Title: "Blocked in cancelled"));
        Assert.Equal(HttpStatusCode.Conflict, cancelledChkResp.StatusCode);
        await AssertErrorCodeAsync(cancelledChkResp, ErrorCodes.DatePlanChecklistMutationBlocked);

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Archived"))).StatusCode);

        // Default list excludes Archived (only Plan 1); ?status=Archived returns Plan 2; ?includeArchived=true returns both
        var defaultList = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(1, defaultList.TotalItems);
        Assert.Equal(plan1.Id, defaultList.Items.Single().Id);

        var archivedOnly = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans?status=Archived", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(1, archivedOnly.TotalItems);
        Assert.Equal(plan2.Id, archivedOnly.Items.Single().Id);

        var includeArchived = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans?includeArchived=true", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(2, includeArchived.TotalItems);

        // Done -> Archived, and Archived is terminal
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Archived"))).StatusCode);
        var archivedBackToDone = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Done"));
        Assert.Equal(HttpStatusCode.Conflict, archivedBackToDone.StatusCode);
        await AssertErrorCodeAsync(archivedBackToDone, ErrorCodes.DatePlanInvalidStatusTransition);
    }

    [Fact]
    public async Task QA10_QA11_CrossCoupleParentChildSubstitutionPartnerSettingFileAuthAndPrivateDiary_EnforcedOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        // Setup Couple 1 (A+B) and Couple 2 (C+D)
        var userA = await RegisterAndLoginAsync(factory, client, "g05_q10_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g05_q10_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var userC = await RegisterAndLoginAsync(factory, client, "g05_q10_c");
        var userD = await RegisterAndLoginAsync(factory, client, "g05_q10_d");
        _ = await PairUsersAsync(client, userC, userD);

        // Upload DatePlanCover & MemoryImage files
        var coverA1 = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "cover_a1.jpg", "image/jpeg", "DatePlanCover");
        var coverA2 = await UploadValidFileAsync(client, userA.Token, ValidPngBytes(), "cover_a2.png", "image/png", "DatePlanCover");
        var memImgA = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "mem_a.jpg", "image/jpeg", "MemoryImage");
        var coverB = await UploadValidFileAsync(client, userB.Token, ValidWebpBytes(), "cover_b.webp", "image/webp", "DatePlanCover");

        // File ownership & purpose rules
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Wrong Purpose", PlannedAt: DateTime.UtcNow.AddDays(1), CoverFileId: memImgA.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Partner Unattached", PlannedAt: DateTime.UtcNow.AddDays(1), CoverFileId: coverB.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userC.Token,
            new CreateDatePlanRequest("Cross Couple File", PlannedAt: DateTime.UtcNow.AddDays(1), CoverFileId: coverA1.Id))).StatusCode);

        // Create Plan 1 (with coverA1) & Plan 2 (no cover) in Couple 1
        var plan1 = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Plan One", PlannedAt: new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc), CoverFileId: coverA1.Id, Status: "Planned")))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal($"/api/files/{coverA1.Id}/content", plan1.CoverUrl);

        var plan2 = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userB.Token,
            new CreateDatePlanRequest("Plan Two", PlannedAt: new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc), Status: "Planned")))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;

        // Cover content auth: A=200, B=200, C=404
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA1.Id}/content", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA1.Id}/content", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA1.Id}/content", userC.Token)).StatusCode);

        // Duplicate attachment of coverA1 onto Plan 2 must fail; UX_DatePlans_CoverFileId also enforces uniqueness in SQL
        var dupCoverResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan2.Id}", userA.Token,
            new UpdateDatePlanRequest("Plan Two", PlannedAt: plan2.PlannedAt, CoverFileId: coverA1.Id));
        Assert.True(dupCoverResp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);

        // Populate Plan 1 & Plan 2 child entities
        var p1Act = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("P1 Activity", "10:00:00"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanActivityResponse>>())!.Data!;
        var p2Act = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/activities", userB.Token,
            new CreateDatePlanActivityRequest("P2 Activity", "11:00:00"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanActivityResponse>>())!.Data!;

        var p1Chk = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items", userA.Token,
            new CreateDatePlanChecklistItemRequest(Title: "P1 Check"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
        var p2Chk = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/checklist-items", userB.Token,
            new CreateDatePlanChecklistItemRequest(Title: "P2 Check"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;

        // Cross-couple C & ADMIN/MANAGER outside couple -> 404; missing CanManageOwnDatePlans -> 403
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans?coupleId={couple1Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userC.Token,
            new UpdateDatePlanRequest("Hack", PlannedAt: DateTime.UtcNow))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{p1Chk.Id}/complete", userC.Token)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var adminUser = await TestUserHelper.CreateAndSaveUserAsync(db, "g05_admin");
            var mgrUser = await TestUserHelper.CreateAndSaveUserAsync(db, "g05_mgr");
            var aEntity = await db.Users.SingleAsync(u => u.Id == userA.UserId);

            var adminToken = tokenService.GenerateAccessToken(adminUser, "Admin", [AuthRoles.Admin], AuthorizationPolicyNames.All).AccessToken;
            var mgrToken = tokenService.GenerateAccessToken(mgrUser, "Mgr", [AuthRoles.Manager], AuthorizationPolicyNames.All).AccessToken;
            var missingPermToken = tokenService.GenerateAccessToken(aEntity, "NoDatePerm", [AuthRoles.User], [AuthPolicies.CanUseUserApp]).AccessToken;

            Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}", adminToken)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA1.Id}/content", mgrToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans", missingPermToken)).StatusCode);
        }

        // Same-couple parent-child ID substitution (Plan 1 ID + Plan 2 child ID) -> 404
        var subActPut = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/activities/{p2Act.Id}", userA.Token,
            new UpdateDatePlanActivityRequest("Substituted", "12:00:00"));
        Assert.Equal(HttpStatusCode.NotFound, subActPut.StatusCode);
        await AssertErrorCodeAsync(subActPut, ErrorCodes.DatePlanActivityNotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/activities/{p2Act.Id}", userA.Token)).StatusCode);

        var subChkComp = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{p2Chk.Id}/complete", userA.Token);
        Assert.Equal(HttpStatusCode.NotFound, subChkComp.StatusCode);
        await AssertErrorCodeAsync(subChkComp, ErrorCodes.DatePlanChecklistItemNotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/checklist-items/{p2Chk.Id}", userA.Token)).StatusCode);

        // AllowPartnerEditDatePlan = false blocks partner B (non-creator) with 403 DATE_PLAN_PARTNER_EDIT_DISABLED
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.CoupleSettings
                .Where(s => s.CoupleId == couple1Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllowPartnerEditDatePlan, false));
        }

        var blockedPartnerPut = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userB.Token,
            new UpdateDatePlanRequest("Blocked Edit", PlannedAt: plan1.PlannedAt, CoverFileId: coverA1.Id));
        Assert.Equal(HttpStatusCode.Forbidden, blockedPartnerPut.StatusCode);
        await AssertErrorCodeAsync(blockedPartnerPut, ErrorCodes.DatePlanPartnerEditDisabled);

        var blockedPartnerStatus = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userB.Token,
            new TransitionDatePlanStatusRequest("Done"));
        Assert.Equal(HttpStatusCode.Forbidden, blockedPartnerStatus.StatusCode);
        await AssertErrorCodeAsync(blockedPartnerStatus, ErrorCodes.DatePlanPartnerEditDisabled);

        var blockedPartnerAct = await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/activities", userB.Token,
            new CreateDatePlanActivityRequest("Blocked Act", "14:00:00"));
        Assert.Equal(HttpStatusCode.Forbidden, blockedPartnerAct.StatusCode);
        await AssertErrorCodeAsync(blockedPartnerAct, ErrorCodes.DatePlanPartnerEditDisabled);

        var blockedPartnerChk = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/checklist-items/{p1Chk.Id}/complete", userB.Token);
        Assert.Equal(HttpStatusCode.Forbidden, blockedPartnerChk.StatusCode);
        await AssertErrorCodeAsync(blockedPartnerChk, ErrorCodes.DatePlanPartnerEditDisabled);

        // Creator A replaces cover with coverA2 and transitions Plan 1 & Plan 2 to Done
        var updateCoverResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}", userA.Token,
            new UpdateDatePlanRequest("Plan One Updated", PlannedAt: plan1.PlannedAt, CoverFileId: coverA2.Id));
        Assert.Equal(HttpStatusCode.OK, updateCoverResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA1.Id}/content", userB.Token)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Done"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/status", userB.Token,
            new TransitionDatePlanStatusRequest("Done"))).StatusCode);

        // Partner B CAN still write their own diary note on Plan 1 even when AllowPartnerEditDatePlan = false
        var noteACouple = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("Shared dinner joy", "Happy", "CoupleOnly"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;
        var noteAPrivate = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("TOP_SECRET_PROPOSAL_RING", "Secret", "Private"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;
        var noteBCouple = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/diary-notes", userB.Token,
            new CreateDatePlanDiaryNoteRequest("B shared memory", "Warm", "CoupleOnly"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;
        var noteBPrivate = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/diary-notes", userB.Token,
            new CreateDatePlanDiaryNoteRequest("B_SECRET_GIFT_NOTE", "Excited", "Private"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;
        var noteOnPlan2 = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan2.Id}/diary-notes", userB.Token,
            new CreateDatePlanDiaryNoteRequest("Plan 2 note", "Calm", "CoupleOnly"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;

        // Parent-child substitution for diary notes -> 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND
        var subNoteGet = await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}/diary-notes/{noteOnPlan2.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.NotFound, subNoteGet.StatusCode);
        await AssertErrorCodeAsync(subNoteGet, ErrorCodes.DatePlanDiaryNoteNotFound);

        // Visibility isolation in detail, list counts, list notes, and AuditLogs
        var detailB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal(3, detailB.DiaryNotes.Count);
        Assert.DoesNotContain(detailB.DiaryNotes, n => n.Id == noteAPrivate.Id);
        Assert.Contains(detailB.DiaryNotes, n => n.Id == noteACouple.Id);
        Assert.Contains(detailB.DiaryNotes, n => n.Id == noteBPrivate.Id);

        var summaryB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!.Items.Single(p => p.Id == plan1.Id);
        Assert.Equal(3, summaryB.VisibleDiaryNoteCount);

        var searchSecretB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans?search=TOP_SECRET_PROPOSAL_RING", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Empty(searchSecretB.Items);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var privateAudit = await db.AuditLogs.AsNoTracking()
                .SingleAsync(a => a.EntityName == "DatePlanDiaryNote" && a.EntityId == noteAPrivate.Id && a.Action == "DatePlanDiaryNote.Created");
            Assert.DoesNotContain("TOP_SECRET_PROPOSAL_RING", privateAudit.NewValueJson ?? string.Empty);
        }

        // B on A's Private -> 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND (GET/PUT/DELETE)
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Put, HttpMethod.Delete })
        {
            HttpResponseMessage resp = method == HttpMethod.Put
                ? await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/diary-notes/{noteAPrivate.Id}", userB.Token,
                    new UpdateDatePlanDiaryNoteRequest("Sniff", Visibility: "Private"))
                : await SendJsonAsync<object>(client, method, $"/api/date-plans/{plan1.Id}/diary-notes/{noteAPrivate.Id}", userB.Token);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
            await AssertErrorCodeAsync(resp, ErrorCodes.DatePlanDiaryNoteNotFound);
        }

        // B on A's CoupleOnly -> 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY (PUT/DELETE)
        var bEditACouple = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/diary-notes/{noteACouple.Id}", userB.Token,
            new UpdateDatePlanDiaryNoteRequest("Hijack"));
        Assert.Equal(HttpStatusCode.Forbidden, bEditACouple.StatusCode);
        await AssertErrorCodeAsync(bEditACouple, ErrorCodes.DatePlanDiaryNoteAuthorOnly);

        var bDelACouple = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/diary-notes/{noteACouple.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.Forbidden, bDelACouple.StatusCode);
        await AssertErrorCodeAsync(bDelACouple, ErrorCodes.DatePlanDiaryNoteAuthorOnly);

        // Author B soft-deletes noteBCouple -> 204, IsDeleted = 1, DeletedAt != null
        Assert.Equal(HttpStatusCode.NoContent, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/diary-notes/{noteBCouple.Id}", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan1.Id}/diary-notes/{noteBCouple.Id}", userA.Token)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var softDeleted = await db.DatePlanDiaryNotes.AsNoTracking().SingleAsync(n => n.Id == noteBCouple.Id);
            Assert.True(softDeleted.IsDeleted);
            Assert.NotNull(softDeleted.DeletedAt);
        }

        // Archive Plan 1 -> check R3-01 Visibility First -> Author-Only -> Read-Only!
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan1.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Archived"))).StatusCode);

        // B -> A's Private in Archived: MUST still be 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND
        var bPrivArch = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/diary-notes/{noteAPrivate.Id}", userB.Token,
            new UpdateDatePlanDiaryNoteRequest("Probe", Visibility: "Private"));
        Assert.Equal(HttpStatusCode.NotFound, bPrivArch.StatusCode);
        await AssertErrorCodeAsync(bPrivArch, ErrorCodes.DatePlanDiaryNoteNotFound);

        // B -> A's CoupleOnly in Archived: MUST still be 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY
        var bCoupleArch = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/diary-notes/{noteACouple.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.Forbidden, bCoupleArch.StatusCode);
        await AssertErrorCodeAsync(bCoupleArch, ErrorCodes.DatePlanDiaryNoteAuthorOnly);

        // Author A -> A's own Private & CoupleOnly in Archived -> 409 DATE_PLAN_DIARY_NOTE_READONLY
        var aPrivArch = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{plan1.Id}/diary-notes/{noteAPrivate.Id}", userA.Token,
            new UpdateDatePlanDiaryNoteRequest("Late edit", Visibility: "Private"));
        Assert.Equal(HttpStatusCode.Conflict, aPrivArch.StatusCode);
        await AssertErrorCodeAsync(aPrivArch, ErrorCodes.DatePlanDiaryNoteReadonly);

        var aDelArch = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{plan1.Id}/diary-notes/{noteAPrivate.Id}", userA.Token);
        Assert.Equal(HttpStatusCode.Conflict, aDelArch.StatusCode);
        await AssertErrorCodeAsync(aDelArch, ErrorCodes.DatePlanDiaryNoteReadonly);

        // Verify unique index UX_DatePlans_CoverFileId at SQL level
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.DatePlans (CoupleId, Title, PlannedAt, CoverFileId, CreatedByUserId) VALUES ({0}, 'Dup Cover Row', SYSUTCDATETIME(), {1}, {2})",
                couple1Id, coverA2.Id, userA.UserId));
        }
    }

    [Fact]
    public async Task QA15_ConcurrentChecklistTickRace_NoLostUpdateAndAccurateProgressOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "g05_q15_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g05_q15_b");
        _ = await PairUsersAsync(client, userA, userB);

        var plan = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Concurrent Checklist Plan", PlannedAt: DateTime.UtcNow.AddDays(3), Status: "Planned")))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;

        var itemIds = new List<Guid>(4);
        for (var i = 1; i <= 4; i++)
        {
            var item = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan.Id}/checklist-items", userA.Token,
                new CreateDatePlanChecklistItemRequest(Title: $"Task {i}", SortOrder: i)))
                .Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;
            itemIds.Add(item.Id);
        }

        // 1. Fire 4 concurrent POST .../complete calls simultaneously -> 100%, no lost update
        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tickTasks = itemIds.Select((itemId, idx) => Task.Run(async () =>
        {
            await barrier.Task;
            var token = idx % 2 == 0 ? userA.Token : userB.Token;
            return await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan.Id}/checklist-items/{itemId}/complete", token,
                new CompleteDatePlanChecklistItemRequest(true));
        })).ToArray();

        barrier.SetResult(true);
        var tickResponses = await Task.WhenAll(tickTasks);
        Assert.All(tickResponses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var afterAllTicks = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan.Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal((byte)100, afterAllTicks.ProgressPercent);
        Assert.Equal(4, afterAllTicks.ChecklistItems.Count(c => c.IsCompleted));

        // 2. Fire 2 concurrent unticks -> exactly 50%
        var untickBarrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var untickTasks = itemIds.Take(2).Select(itemId => Task.Run(async () =>
        {
            await untickBarrier.Task;
            return await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{plan.Id}/checklist-items/{itemId}/complete", userA.Token,
                new CompleteDatePlanChecklistItemRequest(false));
        })).ToArray();

        untickBarrier.SetResult(true);
        var untickResponses = await Task.WhenAll(untickTasks);
        Assert.All(untickResponses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var afterUnticks = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{plan.Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal((byte)50, afterUnticks.ProgressPercent);
        Assert.Equal(2, afterUnticks.ChecklistItems.Count(c => c.IsCompleted));

        // 3. Direct lock contention race: Thread 1 holds DatePlans UPDLOCK while Thread 2 calls TransitionStatusAsync(Done)
        var dbOptions = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        var lockHeldTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transitionStartedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var holderTask = Task.Run(async () =>
        {
            await using var holderDb = new DatingWebDbContext(dbOptions);
            await using var tx = await holderDb.Database.BeginTransactionAsync();

            var lockedPlan = await holderDb.DatePlans
                .FromSqlRaw("SELECT * FROM app.DatePlans WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", plan.Id)
                .SingleAsync();
            var uncompletedItem = await holderDb.DatePlanChecklistItems
                .SingleAsync(c => c.Id == itemIds[0]);
            Assert.False(uncompletedItem.IsCompleted);

            lockHeldTcs.SetResult(true);
            await transitionStartedTcs.Task;
            await Task.Delay(150);

            uncompletedItem.SetCompleted(true, DateTime.UtcNow);
            lockedPlan.UpdateProgress(75, userA.UserId, DateTime.UtcNow);
            await holderDb.SaveChangesAsync();
            await tx.CommitAsync();
        });

        var racerTask = Task.Run(async () =>
        {
            await lockHeldTcs.Task;
            await using var racerDb = new DatingWebDbContext(dbOptions);
            var clock = factory.FakeTime;
            var svc = new DatePlanService(
                racerDb,
                new CoupleAccessGuard(racerDb),
                new TransactionLockHelper(racerDb),
                new FileStorageService(
                    racerDb,
                    factory.Services.GetRequiredService<IFileContentStore>(),
                    Options.Create(new FileStorageOptions()),
                    clock,
                    new AuditWriter(racerDb, clock),
                    new DbExceptionMapper()),
                new AuditWriter(racerDb, clock),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new DatePlannerOptions()),
                clock);

            var callTask = svc.TransitionStatusAsync(userB.UserId, plan.Id, new TransitionDatePlanStatusRequest("Done"));
            transitionStartedTcs.SetResult(true);
            return await callTask;
        });

        await holderTask;
        var transitionResult = await racerTask;
        Assert.True(transitionResult.IsSuccess);
        Assert.Equal("Done", transitionResult.Value!.Status);
        Assert.Equal((byte)75, transitionResult.Value.ProgressPercent);

        // Verify from an independent DbContext that persisted checklist state matches ProgressPercent=75 (3/4 completed) and Status=Done (G05-F04)
        await using var verifyDb = new DatingWebDbContext(dbOptions);
        var persistedPlan = await verifyDb.DatePlans
            .AsNoTracking()
            .SingleAsync(p => p.Id == plan.Id);
        var persistedItems = await verifyDb.DatePlanChecklistItems
            .AsNoTracking()
            .Where(c => c.DatePlanId == plan.Id)
            .ToListAsync();

        Assert.Equal(DatePlanStatus.Done, persistedPlan.Status);
        Assert.Equal(4, persistedItems.Count);
        Assert.Equal(3, persistedItems.Count(c => c.IsCompleted));
        Assert.Equal((byte)75, persistedPlan.ProgressPercent);
    }

    [Fact]
    public async Task QA18_QA19_ArchiveDisconnectOldPrivateDiaryReadOnlyHistoryReconnectAndWriteRace_EnforcedOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        // 1. Couple 1 (A+B) setup with Done plan (Private + CoupleOnly diary + Cover) and Planned plan
        var userA = await RegisterAndLoginAsync(factory, client, "g05_q18_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g05_q18_b");
        var userC = await RegisterAndLoginAsync(factory, client, "g05_q18_c");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var coverA = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "c1_cover.jpg", "image/jpeg", "DatePlanCover");
        var planDone = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Couple 1 Done Date", PlannedAt: DateTime.UtcNow.AddDays(-1), CoverFileId: coverA.Id, Status: "Planned")))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planDone.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Done"))).StatusCode);

        var aPrivateNote = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planDone.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("A old private journal", "Reflective", "Private"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;
        var aCoupleNote = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planDone.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("A old shared journal", "Happy", "CoupleOnly"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanDiaryNoteResponse>>())!.Data!;

        var planPlanned = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Couple 1 Planned Date", PlannedAt: DateTime.UtcNow.AddDays(5), Status: "Planned")))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        var actPlanned = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planPlanned.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("Walk", "17:00:00"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanActivityResponse>>())!.Data!;
        var chkPlanned = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planPlanned.Id}/checklist-items", userA.Token,
            new CreateDatePlanChecklistItemRequest(Title: "Tickets"))).Content.ReadFromJsonAsync<ApiResponse<DatePlanChecklistItemResponse>>())!.Data!;

        // 2. QA-19: DatePlanService.UpdateAsync racing direct Couple UPDLOCK + Disconnect
        var dbOptions = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        var lockHeldTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeStartedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var disconnectTask = Task.Run(async () =>
        {
            await using var dDb = new DatingWebDbContext(dbOptions);
            await using var tx = await dDb.Database.BeginTransactionAsync();

            var couple = await dDb.Couples
                .FromSqlRaw("SELECT * FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", couple1Id)
                .SingleAsync();

            lockHeldTcs.SetResult(true);
            await writeStartedTcs.Task;
            await Task.Delay(150);

            couple.Disconnect(DateTime.UtcNow);
            await dDb.CoupleMembers
                .Where(m => m.CoupleId == couple1Id && m.Status == CoupleMemberStatus.Active)
                .ExecuteUpdateAsync(m => m
                    .SetProperty(x => x.Status, CoupleMemberStatus.Left)
                    .SetProperty(x => x.LeftAt, DateTime.UtcNow));

            await dDb.SaveChangesAsync();
            await tx.CommitAsync();
        });

        var racingWriteTask = Task.Run(async () =>
        {
            await lockHeldTcs.Task;
            await using var wDb = new DatingWebDbContext(dbOptions);
            var clock = factory.FakeTime;
            var svc = new DatePlanService(
                wDb,
                new CoupleAccessGuard(wDb),
                new TransactionLockHelper(wDb),
                new FileStorageService(
                    wDb,
                    factory.Services.GetRequiredService<IFileContentStore>(),
                    Options.Create(new FileStorageOptions()),
                    clock,
                    new AuditWriter(wDb, clock),
                    new DbExceptionMapper()),
                new AuditWriter(wDb, clock),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new DatePlannerOptions()),
                clock);

            var callTask = svc.UpdateAsync(userA.UserId, planPlanned.Id,
                new UpdateDatePlanRequest("Raced Title Should Fail", PlannedAt: planPlanned.PlannedAt));
            writeStartedTcs.SetResult(true);
            return await callTask;
        });

        await disconnectTask;
        var raceResult = await racingWriteTask;
        Assert.False(raceResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, raceResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, raceResult.Error!.Code);

        // 3. Verify clean HTTP disconnection flow + QA-18 post-disconnect read-only behavior via HTTP
        // Re-pair or spin up a fresh couple for HTTP DisconnectCoupleAsync, AND verify the disconnected Couple 1 read-only matrix!
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{planPlanned.Id}", userA.Token,
            new UpdateDatePlanRequest("After Disconnect", PlannedAt: planPlanned.PlannedAt))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planPlanned.Id}/status", userA.Token,
            new TransitionDatePlanStatusRequest("Cancelled"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planPlanned.Id}/activities", userA.Token,
            new CreateDatePlanActivityRequest("Blocked", "10:00:00"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{planPlanned.Id}/activities/{actPlanned.Id}", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/date-plans/{planPlanned.Id}/checklist-items/{chkPlanned.Id}/complete", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/api/date-plans/{planDone.Id}/diary-notes", userA.Token,
            new CreateDatePlanDiaryNoteRequest("Blocked post-disconnect"))).StatusCode);

        // Critical QA-18 / R3-01 check after disconnect:
        // Author A CANNOT edit/delete own old Private OR CoupleOnly diary note -> 409 DATE_PLAN_DIARY_NOTE_READONLY
        var aEditOldPriv = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{planDone.Id}/diary-notes/{aPrivateNote.Id}", userA.Token,
            new UpdateDatePlanDiaryNoteRequest("Overwrite old private", Visibility: "Private"));
        Assert.Equal(HttpStatusCode.Conflict, aEditOldPriv.StatusCode);
        await AssertErrorCodeAsync(aEditOldPriv, ErrorCodes.DatePlanDiaryNoteReadonly);

        var aDelOldPriv = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{planDone.Id}/diary-notes/{aPrivateNote.Id}", userA.Token);
        Assert.Equal(HttpStatusCode.Conflict, aDelOldPriv.StatusCode);
        await AssertErrorCodeAsync(aDelOldPriv, ErrorCodes.DatePlanDiaryNoteReadonly);

        var aEditOldCouple = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{planDone.Id}/diary-notes/{aCoupleNote.Id}", userA.Token,
            new UpdateDatePlanDiaryNoteRequest("Overwrite old shared"));
        Assert.Equal(HttpStatusCode.Conflict, aEditOldCouple.StatusCode);
        await AssertErrorCodeAsync(aEditOldCouple, ErrorCodes.DatePlanDiaryNoteReadonly);

        // Partner B after disconnect: Private -> STILL 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND; CoupleOnly -> STILL 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY
        var bGetOldPriv = await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{planDone.Id}/diary-notes/{aPrivateNote.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.NotFound, bGetOldPriv.StatusCode);
        await AssertErrorCodeAsync(bGetOldPriv, ErrorCodes.DatePlanDiaryNoteNotFound);

        var bDelOldPriv = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/date-plans/{planDone.Id}/diary-notes/{aPrivateNote.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.NotFound, bDelOldPriv.StatusCode);
        await AssertErrorCodeAsync(bDelOldPriv, ErrorCodes.DatePlanDiaryNoteNotFound);

        var bEditOldCouple = await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{planDone.Id}/diary-notes/{aCoupleNote.Id}", userB.Token,
            new UpdateDatePlanDiaryNoteRequest("Partner edit old shared"));
        Assert.Equal(HttpStatusCode.Forbidden, bEditOldCouple.StatusCode);
        await AssertErrorCodeAsync(bEditOldCouple, ErrorCodes.DatePlanDiaryNoteAuthorOnly);

        // Disconnected members CAN read history + cover file, and B still does NOT see A's old Private note
        var histBDetail = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans/{planDone.Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<DatePlanDetailResponse>>())!.Data!;
        Assert.Single(histBDetail.DiaryNotes);
        Assert.Equal(aCoupleNote.Id, histBDetail.DiaryNotes[0].Id);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA.Id}/content", userB.Token)).StatusCode);

        // 4. Reconnect A with C (Couple 2) -> A starts clean in Couple 2, cannot attach Couple 1's cover,
        // can read Couple 1 history via ?coupleId={couple1Id}, and still cannot edit Couple 1's old Private diary!
        var couple2Id = await PairUsersAsync(client, userA, userC);
        Assert.NotEqual(couple1Id, couple2Id);

        var activeListA = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/date-plans", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(0, activeListA.TotalItems);

        var couple1HistListA = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/date-plans?coupleId={couple1Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<DatePlanSummaryResponse>>>())!.Data!;
        Assert.Equal(2, couple1HistListA.TotalItems);

        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Put, $"/api/date-plans/{planDone.Id}/diary-notes/{aPrivateNote.Id}", userA.Token,
            new UpdateDatePlanDiaryNoteRequest("Still readonly after reconnect", Visibility: "Private"))).StatusCode);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Steal old cover", PlannedAt: DateTime.UtcNow.AddDays(1), CoverFileId: coverA.Id))).StatusCode);

        // Verify real HTTP disconnect also leaves new Couple 2 in read-only state
        await DisconnectCoupleAsync(client, userA, userC);
        var postHttpDisconnectCreate = await SendJsonAsync(client, HttpMethod.Post, "/api/date-plans", userA.Token,
            new CreateDatePlanRequest("Post HTTP Disconnect", PlannedAt: DateTime.UtcNow.AddDays(2)));
        Assert.Equal(HttpStatusCode.NotFound, postHttpDisconnectCreate.StatusCode);
    }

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

        var regResp = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, username, password, displayName));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var otp = factory.EmailSender.GetLastVerificationCode(email);
        Assert.NotNull(otp);

        var verifyResp = await client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, otp));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var tokens = (await verifyResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var profile = (await meResp.Content.ReadFromJsonAsync<ApiResponse<CurrentProfileResponse>>())!.Data!;

        return new TestAccount(tokens.User.Id, email, tokens.AccessToken, profile.AuraId);
    }

    private static async Task<Guid> PairUsersAsync(HttpClient client, TestAccount sender, TestAccount receiver)
    {
        var sendResp = await SendJsonAsync(client, HttpMethod.Post, "/api/couple-invitations", sender.Token,
            new SendCoupleInvitationRequest(receiver.AuraId, "Connect"));
        Assert.Equal(HttpStatusCode.Created, sendResp.StatusCode);
        var inv = (await sendResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

        var accResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/couple-invitations/{inv.Id}/accept", receiver.Token,
            new AcceptCoupleInvitationRequest(new DateOnly(2025, 1, 1)));
        Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
        var couple = (await accResp.Content.ReadFromJsonAsync<ApiResponse<CoupleSummaryResponse>>())!.Data!;
        return couple.CoupleId;
    }

    private static async Task DisconnectCoupleAsync(HttpClient client, TestAccount requester, TestAccount partner)
    {
        var createResp = await SendJsonAsync(client, HttpMethod.Post, "/api/couples/current/disconnection-requests", requester.Token,
            new CreateCoupleDisconnectionRequest("Disconnecting for Date Planner integration test."));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var disc = (await createResp.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!;

        var respResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/couples/current/disconnection-requests/{disc.Id}/respond", partner.Token,
            new RespondToCoupleDisconnectionRequest(true, "Agreed to disconnect for test verification."));
        Assert.Equal(HttpStatusCode.OK, respResp.StatusCode);
    }

    private static async Task<UploadedFileDto> UploadValidFileAsync(
        HttpClient client,
        string bearerToken,
        byte[] bytes,
        string fileName,
        string contentType,
        string purpose)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(purpose), "purpose");

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>())!.Data!;
    }

    private static async Task<HttpResponseMessage> SendJsonAsync<T>(
        HttpClient client,
        HttpMethod method,
        string url,
        string? bearerToken,
        T? payload = default)
    {
        using var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        if (payload is not null)
        {
            req.Content = JsonContent.Create(payload);
        }

        return await client.SendAsync(req);
    }

    private static async Task<HttpResponseMessage> SendRawJsonAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        string bearerToken,
        string rawJson)
    {
        using var req = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return await client.SendAsync(req);
    }

    private static async Task AssertErrorCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.NotNull(body);
        Assert.Contains(body!.Errors, e => e.Code == expectedCode);
    }

    private static byte[] ValidJpegBytes() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    private static byte[] ValidPngBytes() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    private static byte[] ValidWebpBytes() =>
    [
        (byte)'R', (byte)'I', (byte)'F', (byte)'F',
        0x10, 0x00, 0x00, 0x00,
        (byte)'W', (byte)'E', (byte)'B', (byte)'P',
        (byte)'V', (byte)'P', (byte)'8', (byte)' '
    ];
}
