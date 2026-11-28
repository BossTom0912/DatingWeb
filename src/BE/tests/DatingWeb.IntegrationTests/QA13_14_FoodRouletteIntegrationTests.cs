using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Food;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.Food;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Food;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA13_14_FoodRouletteIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA13_14_FoodRouletteIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record TestAccount(Guid UserId, string Email, string Token, string AuraId);

    private sealed class DeterministicRandomizer : IFoodRouletteRandomizer
    {
        public Func<int, int> Selector { get; set; } = _ => 0;
        public int CallCount { get; private set; }
        public int? LastCandidateCount { get; private set; }

        public int NextIndex(int candidateCount)
        {
            CallCount++;
            LastCandidateCount = candidateCount;
            return Selector(candidateCount);
        }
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
        using var sendReq = new HttpRequestMessage(HttpMethod.Post, "/api/couple-invitations")
        {
            Content = JsonContent.Create(new SendCoupleInvitationRequest(receiver.AuraId, "Connect"))
        };
        sendReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sender.Token);
        var sendResp = await client.SendAsync(sendReq);
        Assert.Equal(HttpStatusCode.Created, sendResp.StatusCode);
        var inv = (await sendResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

        using var accReq = new HttpRequestMessage(HttpMethod.Post, $"/api/couple-invitations/{inv.Id}/accept")
        {
            Content = JsonContent.Create(new AcceptCoupleInvitationRequest(new DateOnly(2025, 1, 1)))
        };
        accReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", receiver.Token);
        var accResp = await client.SendAsync(accReq);
        Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
        var couple = (await accResp.Content.ReadFromJsonAsync<ApiResponse<CoupleSummaryResponse>>())!.Data!;
        return couple.CoupleId;
    }

    private static async Task DisconnectCoupleAsync(HttpClient client, TestAccount requester, TestAccount partner)
    {
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/couples/current/disconnection-requests")
        {
            Content = JsonContent.Create(new CreateCoupleDisconnectionRequest("Disconnecting for Food Roulette integration test."))
        };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", requester.Token);
        var createResp = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var disc = (await createResp.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!;

        using var respReq = new HttpRequestMessage(HttpMethod.Post, $"/api/couples/current/disconnection-requests/{disc.Id}/respond")
        {
            Content = JsonContent.Create(new RespondToCoupleDisconnectionRequest(true, "Agreed to disconnect for test validation."))
        };
        respReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", partner.Token);
        var respResp = await client.SendAsync(respReq);
        Assert.Equal(HttpStatusCode.OK, respResp.StatusCode);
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

    private static async Task<HttpResponseMessage> SendRawJsonAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        string bearerToken,
        string rawJson,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        if (idempotencyKey is not null)
        {
            req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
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
    public async Task QA09_QA10_QA13_FoodCrudCategoriesFilteringSnapshotAndIsolation_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        var randomizer = new DeterministicRandomizer();
        using var baseFactory = new CustomWebApplicationFactory(_fixture);
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                var existing = services.Where(d => d.ServiceType == typeof(IFoodRouletteRandomizer)).ToList();
                foreach (var d in existing)
                {
                    services.Remove(d);
                }
                services.AddSingleton<IFoodRouletteRandomizer>(randomizer);
            });
        });

        var client = factory.CreateClient();

        // Setup Couple 1 (A+B), Couple 2 (C+D), plus separate ADMIN & MANAGER accounts
        var userA = await RegisterAndLoginAsync(baseFactory, client, "qa13_a");
        var userB = await RegisterAndLoginAsync(baseFactory, client, "qa13_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var userC = await RegisterAndLoginAsync(baseFactory, client, "qa13_c");
        var userD = await RegisterAndLoginAsync(baseFactory, client, "qa13_d");
        await PairUsersAsync(client, userC, userD);

        var adminAccount = await RegisterAndLoginAsync(baseFactory, client, "qa13_admin");
        var managerAccount = await RegisterAndLoginAsync(baseFactory, client, "qa13_mgr");
        var adminToken = await MintUserTokenWithRoleAsync(baseFactory, adminAccount.UserId, AuthRoles.Admin, AuthorizationPolicyNames.All);
        var managerToken = await MintUserTokenWithRoleAsync(baseFactory, managerAccount.UserId, AuthRoles.Manager, AuthorizationPolicyNames.All);
        var limitedToken = await MintUserTokenWithRoleAsync(baseFactory, userA.UserId, AuthRoles.User, [AuthPolicies.CanUseUserApp]);

        // Unauthenticated -> 401; missing CanManageOwnFoodItems -> 403
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-categories", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-items", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-items", limitedToken)).StatusCode);

        // Seed active and inactive FoodCategories
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..6];
        var catMain = FoodCategory.Create($"MAIN_{uniqueSuffix}", "Main Course", isActive: true);
        var catDessert = FoodCategory.Create($"DESSERT_{uniqueSuffix}", "Desserts", isActive: true);
        var catInactive = FoodCategory.Create($"INACTIVE_{uniqueSuffix}", "Archived Category", isActive: false);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            db.FoodCategories.AddRange(catMain, catDessert, catInactive);
            await db.SaveChangesAsync();
        }

        // 1. GET /api/food-categories returns active categories only
        var catResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-categories", userA.Token);
        Assert.Equal(HttpStatusCode.OK, catResp.StatusCode);
        var cats = (await catResp.Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<FoodCategoryResponse>>>())!.Data!;
        Assert.Contains(cats, c => c.Id == catMain.Id && c.IsActive);
        Assert.Contains(cats, c => c.Id == catDessert.Id && c.IsActive);
        Assert.DoesNotContain(cats, c => c.Id == catInactive.Id);

        // 2. Category validation on create/update/spin (missing -> 404, inactive -> 422)
        var missingCatCreate = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("Test Missing Cat", null, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, missingCatCreate.StatusCode);
        Assert.Equal(ErrorCodes.FoodCategoryNotFound, (await missingCatCreate.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);

        var inactiveCatCreate = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("Test Inactive Cat", null, catInactive.Id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inactiveCatCreate.StatusCode);
        Assert.Equal(ErrorCodes.FoodCategoryInactive, (await inactiveCatCreate.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);

        // 3. QA-09: A creates items (trimmed name), B reads/creates/updates
        var createPhoResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("  Pho Bo  ", " #FFD1DC ", catMain.Id));
        Assert.Equal(HttpStatusCode.Created, createPhoResp.StatusCode);
        var phoItem = (await createPhoResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;
        Assert.Equal("Pho Bo", phoItem.Name);
        Assert.Equal("#FFD1DC", phoItem.Color);
        Assert.Equal(catMain.Id, phoItem.CategoryId);

        baseFactory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        var comTamItem = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userB.Token,
            new CreateFoodItemRequest("Com Tam", "#C3ECF6", catMain.Id)))
            .Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;

        var inactiveItem = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("Bun Rieu", "#D0E1D4", catMain.Id)))
            .Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;
        var deactivateResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{inactiveItem.Id}", userB.Token,
            new UpdateFoodItemRequest("Bun Rieu", "#D0E1D4", catMain.Id, IsActive: false));
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);

        var toDeleteItem = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userB.Token,
            new CreateFoodItemRequest("Deleted Temp", null, catMain.Id)))
            .Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;
        var delTempResp = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/food-items/{toDeleteItem.Id}", userA.Token);
        Assert.Equal(HttpStatusCode.NoContent, delTempResp.StatusCode);

        // Duplicate name checks in Couple 1 (case-insensitive trimmed, including inactive non-deleted item!)
        var dupActiveResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userB.Token,
            new CreateFoodItemRequest("  PHO BO  ", null, catMain.Id));
        Assert.Equal(HttpStatusCode.Conflict, dupActiveResp.StatusCode);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, (await dupActiveResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);

        var dupInactiveResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("bun rieu", null, catMain.Id));
        Assert.Equal(HttpStatusCode.Conflict, dupInactiveResp.StatusCode);
        Assert.Equal(ErrorCodes.FoodItemDuplicateName, (await dupInactiveResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);

        // Soft-deleted item name CAN be reused
        var reuseDeletedResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("deleted temp", null, catDessert.Id));
        Assert.Equal(HttpStatusCode.Created, reuseDeletedResp.StatusCode);
        var dessertItem = (await reuseDeletedResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;
        // Deactivate dessert item for empty-category spin test later, OR keep separate category
        await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{dessertItem.Id}", userA.Token,
            new UpdateFoodItemRequest("Deleted Temp", null, catDessert.Id, IsActive: false));

        // Cross-couple uniqueness: Couple 2 CAN create "Pho Bo"
        var c2CreateResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userC.Token,
            new CreateFoodItemRequest("Pho Bo", null, catMain.Id));
        Assert.Equal(HttpStatusCode.Created, c2CreateResp.StatusCode);
        var c2Item = (await c2CreateResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;

        // Direct SQL verification of UX_FoodItems_Couple_Name constraint (case-insensitive, trimmed, including inactive)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, 'pho bo', {1}, 1, 0)",
                couple1Id, userA.UserId));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, N'  PHO BO  ', {1}, 1, 0)",
                couple1Id, userA.UserId));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, N'  bun rieu  ', {1}, 1, 0)",
                couple1Id, userA.UserId));
        }

        // 4. QA-10: Cross-couple & Admin/Manager BOLA isolation (404)
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-items?coupleId={couple1Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-items?coupleId={couple1Id}", adminToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-items?coupleId={couple1Id}", managerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{phoItem.Id}", userC.Token, new UpdateFoodItemRequest("Hijack"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{phoItem.Id}", adminToken, new UpdateFoodItemRequest("Hijack"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/food-items/{phoItem.Id}", userD.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-roulette/spins?coupleId={couple1Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-roulette/spins?coupleId={couple1Id}", managerToken)).StatusCode);

        // Filtering & Sort whitelist check (no raw dynamic column from client)
        var invalidSortResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-items?sortBy=CreatedAt;SELECT%201", userA.Token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSortResp.StatusCode);

        var activeMainList = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-items?categoryId={catMain.Id}&isActive=true&sortBy=name&sortDirection=asc", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<FoodItemResponse>>>())!.Data!;
        Assert.Equal(2, activeMainList.Count);
        Assert.Equal(["Com Tam", "Pho Bo"], activeMainList.Select(i => i.Name).ToArray());

        // 5. Empty spin on catDessert (where only item is inactive) -> 409 FOOD_ROULETTE_EMPTY & 0 spins written
        var emptyKey = Guid.NewGuid().ToString();
        var emptySpinResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token,
            new SpinFoodRouletteRequest(catDessert.Id, "Empty test"), emptyKey);
        Assert.Equal(HttpStatusCode.Conflict, emptySpinResp.StatusCode);
        Assert.Equal(ErrorCodes.FoodRouletteEmpty, (await emptySpinResp.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>())!.Errors.First().Code);

        // Inactive category on spin -> 422 FOOD_CATEGORY_INACTIVE
        var inactiveSpinResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token,
            new SpinFoodRouletteRequest(catInactive.Id, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inactiveSpinResp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            Assert.Equal(0, await db.FoodRouletteSpins.CountAsync(s => s.CoupleId == couple1Id));
            Assert.Equal(0, await db.IdempotencyRecords.CountAsync(r => r.ActorUserId == userA.UserId));
        }

        // 6. Deterministic spin ignoring client-supplied selectedFoodItemId + snapshot persistence
        // Candidates in catMain for Couple 1 ordered by CreatedAt, Id: [0]=Pho Bo, [1]=Com Tam
        randomizer.Selector = _ => 0; // Deterministic pick: Pho Bo
        var spinKey = Guid.NewGuid().ToString();
        var spoofedPayload = $"{{\"categoryId\":\"{catMain.Id}\",\"note\":\"Date night\",\"selectedFoodItemId\":\"{c2Item.Id}\",\"selectedFoodId\":\"{comTamItem.Id}\"}}";
        var spinResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, spoofedPayload, spinKey);
        Assert.Equal(HttpStatusCode.OK, spinResp.StatusCode);

        var spinData = (await spinResp.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>())!.Data!;
        Assert.Equal(2, randomizer.LastCandidateCount);
        Assert.Equal(phoItem.Id, spinData.SelectedFoodItemId);
        Assert.Equal("Pho Bo", spinData.SelectedFoodItemNameSnapshot);
        Assert.Equal(userA.UserId, spinData.SpunByUserId);
        Assert.Equal("Date night", spinData.Note);
        Assert.Equal(phoItem.Id, spinData.SelectedFoodItem.Id);

        // 7. Rename Pho Bo -> Pho Dac Biet, then soft-delete it, then deactivate category -> history still intact!
        var renameResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{phoItem.Id}", userB.Token,
            new UpdateFoodItemRequest("Pho Dac Biet", "#123456", catMain.Id, IsActive: true));
        Assert.Equal(HttpStatusCode.OK, renameResp.StatusCode);

        var deleteWinnerResp = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/food-items/{phoItem.Id}", userA.Token);
        Assert.Equal(HttpStatusCode.NoContent, deleteWinnerResp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.FoodCategories.Where(c => c.Id == catMain.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false));
        }

        var historyResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-roulette/spins?pageNumber=1&pageSize=10", userB.Token);
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        var historyPage = (await historyResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(1, historyPage.TotalItems);
        var historyItem = historyPage.Items.Single();
        Assert.Equal(spinData.SpinId, historyItem.Id);
        Assert.Equal(phoItem.Id, historyItem.SelectedFoodItemId);
        Assert.Equal("Pho Bo", historyItem.SelectedFoodItemNameSnapshot); // Preserved snapshot!
        Assert.Equal("Date night", historyItem.Note);
    }

    [Fact]
    public async Task QA13_ConcurrentDuplicateFoodNameRace_ExactlyOneCreatedAndOthersReturn409OnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "qa13race_a");
        var userB = await RegisterAndLoginAsync(factory, client, "qa13race_b");
        var coupleId = await PairUsersAsync(client, userA, userB);

        var names = new[] { "  Banh Mi  ", "banh mi", "BANH MI", "Banh mi", "  bAnH mI " };
        var barrier = new Barrier(names.Length);

        var tasks = names.Select((name, idx) => Task.Run(async () =>
        {
            var token = idx % 2 == 0 ? userA.Token : userB.Token;
            barrier.SignalAndWait();
            var resp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", token, new CreateFoodItemRequest(name));
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>();
            return (resp.StatusCode, Code: body?.Errors.FirstOrDefault()?.Code);
        })).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, results.Count(r => r.StatusCode == HttpStatusCode.Conflict && r.Code == ErrorCodes.FoodItemDuplicateName));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        Assert.Equal(1, await db.FoodItems.CountAsync(f => f.CoupleId == coupleId && !f.IsDeleted));
    }

    [Fact]
    public async Task QA14_FoodSpinIdempotency_ReplayMismatchConcurrentRaceAndActorIsolation_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "qa14food_a");
        var userB = await RegisterAndLoginAsync(factory, client, "qa14food_b");
        var coupleId = await PairUsersAsync(client, userA, userB);

        await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token, new CreateFoodItemRequest("Pizza"));
        await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token, new CreateFoodItemRequest("Pasta"));

        // 1. Missing or invalid Idempotency-Key -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, "{}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, "{}", "not-a-uuid")).StatusCode);

        // 2. Concurrent same-key race (5 parallel requests with barrier)
        var sharedKey = Guid.NewGuid().ToString();
        const string canonicalPayload1 = "{\"categoryId\":null,\"note\":\"Friday night\"}";
        const string canonicalPayload2 = "{\"note\":\"  Friday night  \",\"categoryId\":null}";
        var barrier = new Barrier(5);

        var raceTasks = Enumerable.Range(0, 5).Select(i => Task.Run(async () =>
        {
            barrier.SignalAndWait();
            var payload = i % 2 == 0 ? canonicalPayload1 : canonicalPayload2;
            var resp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, payload, sharedKey);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>();
            return (resp.StatusCode, body!.Data!);
        })).ToArray();

        var raceResults = await Task.WhenAll(raceTasks);
        Assert.All(raceResults, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var firstSpinId = raceResults[0].Item2.SpinId;
        var firstWinnerId = raceResults[0].Item2.SelectedFoodItemId;
        Assert.All(raceResults, r =>
        {
            Assert.Equal(firstSpinId, r.Item2.SpinId);
            Assert.Equal(firstWinnerId, r.Item2.SelectedFoodItemId);
        });

        // 3. Subsequent HTTP replay sets X-Cache-Lookup: HIT-IDEMPOTENT
        var replayResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, canonicalPayload2, sharedKey);
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        Assert.True(replayResp.Headers.TryGetValues("X-Cache-Lookup", out var cacheHeaders));
        Assert.Contains("HIT-IDEMPOTENT", cacheHeaders);
        var replayBody = (await replayResp.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>())!.Data!;
        Assert.Equal(firstSpinId, replayBody.SpinId);

        // 4. Same key with different payload -> 409 COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH
        var mismatchResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, "{\"note\":\"Changed\"}", sharedKey);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResp.StatusCode);
        var mismatchBody = await mismatchResp.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>();
        Assert.Equal(ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch, mismatchBody!.Errors.First().Code);

        // 5. Partner B using same Idempotency-Key -> scoped by actor, executes independent spin
        var partnerSpinResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userB.Token, canonicalPayload1, sharedKey);
        Assert.Equal(HttpStatusCode.OK, partnerSpinResp.StatusCode);
        var partnerSpinBody = (await partnerSpinResp.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>())!.Data!;
        Assert.NotEqual(firstSpinId, partnerSpinBody.SpinId);

        // DB assertions: exactly 2 spins (1 for A, 1 for B) and 2 idempotency records
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        Assert.Equal(2, await db.FoodRouletteSpins.CountAsync(s => s.CoupleId == coupleId));
        Assert.Equal(2, await db.IdempotencyRecords.CountAsync(r => r.IdempotencyKey == Guid.Parse(sharedKey)));
    }

    [Fact]
    public async Task QA18_QA19_FoodDisconnectReadOnlyHistoryIsolationAndWriteRace_EnforcedOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "qa18food_a");
        var userB = await RegisterAndLoginAsync(factory, client, "qa18food_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var phoResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token, new CreateFoodItemRequest("Pho Couple 1"));
        Assert.Equal(HttpStatusCode.Created, phoResp.StatusCode);
        var phoItem = (await phoResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;

        var spinKeyBeforeDisconnect = Guid.NewGuid().ToString();
        const string spinPayload = "{\"note\":\"Before disconnect\"}";
        var spinBeforeResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, spinPayload, spinKeyBeforeDisconnect);
        Assert.Equal(HttpStatusCode.OK, spinBeforeResp.StatusCode);

        // 1. QA-19: Shared food write (create & spin) racing disconnect under SQL Server UPDLOCK, ROWLOCK
        var dbOpts = new DbContextOptionsBuilder<DatingWebDbContext>().UseSqlServer(_fixture.ConnectionString).Options;
        var disconnectLockAcquired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writesStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var disconnectTask = Task.Run(async () =>
        {
            await using var dDb = new DatingWebDbContext(dbOpts);
            await using var tx = await dDb.Database.BeginTransactionAsync();
            var couple = await dDb.Couples
                .FromSqlRaw("SELECT * FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", couple1Id)
                .SingleAsync();
            var members = await dDb.CoupleMembers
                .Where(m => m.CoupleId == couple1Id && m.Status == CoupleMemberStatus.Active)
                .ToListAsync();

            disconnectLockAcquired.SetResult(true);
            await writesStarted.Task;
            await Task.Delay(150);

            var now = DateTime.UtcNow;
            couple.Disconnect(now);
            foreach (var member in members)
            {
                member.Leave(now);
            }
            await dDb.SaveChangesAsync();
            await tx.CommitAsync();
        });

        var racingCreateTask = Task.Run(async () =>
        {
            await disconnectLockAcquired.Task;
            await using var wDb = new DatingWebDbContext(dbOpts);
            var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var svc = new FoodService(
                wDb,
                new CoupleAccessGuard(wDb),
                new TransactionLockHelper(wDb),
                new IdempotencyService(wDb, clock),
                new AuditWriter(wDb, clock),
                new DbExceptionMapper(),
                new CryptoFoodRouletteRandomizer(),
                new PagingOptions(),
                clock);

            var call = svc.CreateItemAsync(userA.UserId, new CreateFoodItemRequest("Racing Food"));
            writesStarted.TrySetResult(true);
            return await call;
        });

        await Task.WhenAll(disconnectTask, racingCreateTask);
        var racingCreateResult = await racingCreateTask;
        Assert.False(racingCreateResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, racingCreateResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, racingCreateResult.Error?.Code);

        // 2. QA-18: After disconnect, writes & idempotent spin replay are blocked; history remains readable
        var putAfterDisconnect = await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{phoItem.Id}", userA.Token,
            new UpdateFoodItemRequest("Edit After Disconnect"));
        Assert.Equal(HttpStatusCode.Conflict, putAfterDisconnect.StatusCode);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, (await putAfterDisconnect.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);

        var delAfterDisconnect = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/food-items/{phoItem.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.Conflict, delAfterDisconnect.StatusCode);

        var replayAfterDisconnect = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, spinPayload, spinKeyBeforeDisconnect);
        Assert.Equal(HttpStatusCode.Conflict, replayAfterDisconnect.StatusCode);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, (await replayAfterDisconnect.Content.ReadFromJsonAsync<ApiResponse<FoodRouletteSpinResultResponse>>())!.Errors.First().Code);

        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token, new CreateFoodItemRequest("No Couple"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, "{}", Guid.NewGuid().ToString())).StatusCode);

        // Former members read Couple 1 food items and spin history
        var oldItemsB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-items?coupleId={couple1Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<FoodItemResponse>>>())!.Data!;
        Assert.Single(oldItemsB);
        Assert.Equal("Pho Couple 1", oldItemsB[0].Name);

        var oldSpinsB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-roulette/spins?coupleId={couple1Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(1, oldSpinsB.TotalItems);

        // 3. Reconnect A + B creates new Couple 2 with clean food list and spin history (no bleed)
        var couple2Id = await PairUsersAsync(client, userA, userB);
        Assert.NotEqual(couple1Id, couple2Id);

        var activeItemsAfterReconnect = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-items", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<FoodItemResponse>>>())!.Data!;
        Assert.Empty(activeItemsAfterReconnect);

        var activeSpinsAfterReconnect = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-roulette/spins", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(0, activeSpinsAfterReconnect.TotalItems);

        // Couple 1 history still isolated and readable by former member A
        var stillReadableOldSpins = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/food-roulette/spins?coupleId={couple1Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(1, stillReadableOldSpins.TotalItems);

        // 4. QA-19 (SpinAsync): Spin racing Disconnect on Couple 2 under SQL Server UPDLOCK, ROWLOCK
        var c2FoodResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token, new CreateFoodItemRequest("Couple 2 Bun Bo"));
        Assert.Equal(HttpStatusCode.Created, c2FoodResp.StatusCode);

        var spinDisconnectLock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var spinStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var disconnectC2Task = Task.Run(async () =>
        {
            await using var dDb = new DatingWebDbContext(dbOpts);
            await using var tx = await dDb.Database.BeginTransactionAsync();
            var couple = await dDb.Couples
                .FromSqlRaw("SELECT * FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", couple2Id)
                .SingleAsync();
            var members = await dDb.CoupleMembers
                .Where(m => m.CoupleId == couple2Id && m.Status == CoupleMemberStatus.Active)
                .ToListAsync();

            spinDisconnectLock.SetResult(true);
            await spinStarted.Task;
            await Task.Delay(150);

            var now = DateTime.UtcNow;
            couple.Disconnect(now);
            foreach (var member in members)
            {
                member.Leave(now);
            }
            await dDb.SaveChangesAsync();
            await tx.CommitAsync();
        });

        var racingSpinKey = Guid.NewGuid().ToString();
        var racingSpinTask = Task.Run(async () =>
        {
            await spinDisconnectLock.Task;
            await using var wDb = new DatingWebDbContext(dbOpts);
            var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var svc = new FoodService(
                wDb,
                new CoupleAccessGuard(wDb),
                new TransactionLockHelper(wDb),
                new IdempotencyService(wDb, clock),
                new AuditWriter(wDb, clock),
                new DbExceptionMapper(),
                new CryptoFoodRouletteRandomizer(),
                new PagingOptions(),
                clock);

            var call = svc.SpinAsync(userA.UserId, racingSpinKey, new SpinFoodRouletteRequest(), "{}");
            spinStarted.SetResult(true);
            return await call;
        });

        await Task.WhenAll(disconnectC2Task, racingSpinTask);
        var racingSpinResult = await racingSpinTask;
        Assert.False(racingSpinResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, racingSpinResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, racingSpinResult.Error?.Code);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            Assert.Equal(0, await db.FoodRouletteSpins.CountAsync(s => s.CoupleId == couple2Id));
            Assert.Equal(0, await db.IdempotencyRecords.CountAsync(r => r.IdempotencyKey == Guid.Parse(racingSpinKey)));
        }
    }

    [Fact]
    public async Task Regression_Finding1_LegacyPaddedFoodNameUpgrade_BlocksEquivalentCreateAndUpdateOnSqlServer()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_FoodLegacyPad_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();
        var scriptsPath = SqlServerDatabaseFixture.FindScriptsRootPath();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var targetConnStr = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb }.ConnectionString;

            var preScripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql"))
            };

            var userAId = Guid.NewGuid();
            var userBId = Guid.NewGuid();
            var userCId = Guid.NewGuid();
            var couple1Id = Guid.NewGuid();
            var couple2Id = Guid.NewGuid();
            var phoItemId = Guid.NewGuid();
            var crlfItemId = Guid.NewGuid();
            var unicodeItemId = Guid.NewGuid();
            var internalTabItemId = Guid.NewGuid();
            var inactiveItemId = Guid.NewGuid();
            var deletedItemId = Guid.NewGuid();

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using (var initCmd = new SqlCommand(initVersionSql, conn))
                {
                    await initCmd.ExecuteNonQueryAsync();
                }

                foreach (var (scriptName, path) in preScripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                var seedSql = @"
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES
                        (@uA, 'legacy_a@example.com', 'LEGACY_A@EXAMPLE.COM', 'legacy_a', 'LEGACY_A', 'hash', 1),
                        (@uB, 'legacy_b@example.com', 'LEGACY_B@EXAMPLE.COM', 'legacy_b', 'LEGACY_B', 'hash', 1),
                        (@uC, 'legacy_c@example.com', 'LEGACY_C@EXAMPLE.COM', 'legacy_c', 'LEGACY_C', 'hash', 1);
                    INSERT INTO app.UserProfiles (Id, UserId, DisplayName, AuraId)
                    VALUES
                        (NEWID(), @uA, 'Legacy A', 'LEGACY_A1'),
                        (NEWID(), @uB, 'Legacy B', 'LEGACY_B1'),
                        (NEWID(), @uC, 'Legacy C', 'LEGACY_C1');
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status)
                    VALUES (@c1, '2025-01-01', 1), (@c2, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status)
                    VALUES
                        (NEWID(), @c1, @uA, 1, 1),
                        (NEWID(), @c1, @uB, 2, 1),
                        (NEWID(), @c2, @uC, 1, 1);

                    -- Legacy Couple 1: TAB-padded, CR/LF-padded, Unicode-whitespace-padded (U+00A0, U+1680, U+202F, U+205F, U+3000, U+2003, U+2028, U+2029, U+0085),
                    -- internal TAB item (must preserve middle TAB), inactive item, soft-deleted item + spin snapshot.
                    -- Plus Couple 2 sharing equivalent name (must stay isolated per couple).
                    INSERT INTO app.FoodItems (Id, CoupleId, Name, CreatedByUserId, IsActive, IsDeleted)
                    VALUES
                        (@phoId, @c1, NCHAR(9) + N'Pho Bo' + NCHAR(9), @uA, 1, 0),
                        (@crlfId, @c1, NCHAR(13) + NCHAR(10) + N'Hu Tieu' + NCHAR(13) + NCHAR(10), @uA, 1, 0),
                        (@uniId, @c1, NCHAR(160) + NCHAR(5760) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288) + N'Mi Quang' + NCHAR(8195) + NCHAR(8232) + NCHAR(8233) + NCHAR(133), @uA, 1, 0),
                        (@intTabId, @c1, NCHAR(9) + N'Bun' + NCHAR(9) + N'Cha' + NCHAR(13) + NCHAR(10), @uA, 1, 0),
                        (@inactiveId, @c1, NCHAR(9) + N'Bun Rieu' + NCHAR(8239), @uA, 0, 0),
                        (@deletedId, @c1, NCHAR(9) + NCHAR(12288) + N'Banh Cuon' + NCHAR(13) + NCHAR(10), @uA, 1, 1),
                        (NEWID(), @c2, NCHAR(9) + N'pho bo' + NCHAR(12288), @uC, 1, 0);

                    INSERT INTO app.FoodRouletteSpins (Id, CoupleId, SelectedFoodItemId, SpunByUserId, ResultAt, Note)
                    VALUES (NEWID(), @c1, @phoId, @uA, '2026-11-25T10:00:00', 'Pre-upgrade spin');";

                await using var seedCmd = new SqlCommand(seedSql, conn);
                seedCmd.Parameters.AddWithValue("@uA", userAId);
                seedCmd.Parameters.AddWithValue("@uB", userBId);
                seedCmd.Parameters.AddWithValue("@uC", userCId);
                seedCmd.Parameters.AddWithValue("@c1", couple1Id);
                seedCmd.Parameters.AddWithValue("@c2", couple2Id);
                seedCmd.Parameters.AddWithValue("@phoId", phoItemId);
                seedCmd.Parameters.AddWithValue("@crlfId", crlfItemId);
                seedCmd.Parameters.AddWithValue("@uniId", unicodeItemId);
                seedCmd.Parameters.AddWithValue("@intTabId", internalTabItemId);
                seedCmd.Parameters.AddWithValue("@inactiveId", inactiveItemId);
                seedCmd.Parameters.AddWithValue("@deletedId", deletedItemId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // Upgrade DB via Script 04, then re-execute RAW Script 04 batches directly (true idempotency check!)
            await runner.ApplyMigrationsAsync(targetConnStr, scriptsPath);
            var g04Batches = SqlMigrationRunner.SanitizeAndSplitBatches(
                await File.ReadAllTextAsync(Path.Combine(scriptsPath, "migrations", "2026-11-20-04-g04-food-roulette.sql")),
                targetDb);
            await using (var rawRerunConn = new SqlConnection(targetConnStr))
            {
                await rawRerunConn.OpenAsync();
                foreach (var batch in g04Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, rawRerunConn);
                    await rawCmd.ExecuteNonQueryAsync();
                }
            }

            // Verify legacy normalization + middle-whitespace preservation + historical spin snapshot preservation in DB
            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();

                await using var phoCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @id", verifyConn);
                phoCmd.Parameters.AddWithValue("@id", phoItemId);
                Assert.Equal("Pho Bo", (string)(await phoCmd.ExecuteScalarAsync())!);

                await using var crlfCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @id", verifyConn);
                crlfCmd.Parameters.AddWithValue("@id", crlfItemId);
                Assert.Equal("Hu Tieu", (string)(await crlfCmd.ExecuteScalarAsync())!);

                await using var uniCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @id", verifyConn);
                uniCmd.Parameters.AddWithValue("@id", unicodeItemId);
                Assert.Equal("Mi Quang", (string)(await uniCmd.ExecuteScalarAsync())!);

                await using var intTabCmd = new SqlCommand("SELECT Name, NormalizedName FROM app.FoodItems WHERE Id = @id", verifyConn);
                intTabCmd.Parameters.AddWithValue("@id", internalTabItemId);
                await using (var intReader = await intTabCmd.ExecuteReaderAsync())
                {
                    Assert.True(await intReader.ReadAsync());
                    Assert.Equal("Bun\tCha", intReader.GetString(0)); // middle TAB preserved!
                    Assert.Equal("bun\tcha", intReader.GetString(1));
                }

                await using var inactCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @id", verifyConn);
                inactCmd.Parameters.AddWithValue("@id", inactiveItemId);
                Assert.Equal("Bun Rieu", (string)(await inactCmd.ExecuteScalarAsync())!);

                await using var snapCmd = new SqlCommand("SELECT SelectedFoodItemNameSnapshot FROM app.FoodRouletteSpins WHERE CoupleId = @c1", verifyConn);
                snapCmd.Parameters.AddWithValue("@c1", couple1Id);
                Assert.Equal("\tPho Bo\t", (string)(await snapCmd.ExecuteScalarAsync())!);
            }

            // Mount HTTP server against this upgraded legacy DB
            using var baseFactory = new CustomWebApplicationFactory(_fixture);
            using var factory = baseFactory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = targetConnStr
                    });
                });
                builder.ConfigureServices(services =>
                {
                    var dbDescriptors = services.Where(d =>
                        d.ServiceType == typeof(DbContextOptions<DatingWebDbContext>) ||
                        d.ServiceType == typeof(DbContextOptions) ||
                        d.ServiceType == typeof(DatingWebDbContext)).ToList();
                    foreach (var d in dbDescriptors)
                    {
                        services.Remove(d);
                    }
                    services.AddDbContext<DatingWebDbContext>(o => o.UseSqlServer(targetConnStr));
                });
            });

            var client = factory.CreateClient();
            var userAToken = await MintUserTokenWithRoleAsync(factory, userAId, AuthRoles.User, AuthorizationPolicyNames.All);
            var userCToken = await MintUserTokenWithRoleAsync(factory, userCId, AuthRoles.User, AuthorizationPolicyNames.All);

            // Create equivalent of legacy TAB-padded, CR/LF-padded, Unicode-padded, internal-TAB, and inactive items -> 409 FOOD_ITEM_DUPLICATE_NAME
            foreach (var dupPayload in new[]
                     {
                         "pho bo",
                         "\tPHO BO\t",
                         "\r\nhu tieu\r\n",
                         "\u1680\u202Fmi quang\u3000",
                         "\u00A0bun\tcha\u202F",
                         "\r\n\u3000BUN RIEU\u0085"
                     })
            {
                var dupResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userAToken,
                    new CreateFoodItemRequest(dupPayload));
                Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);
                Assert.Equal(ErrorCodes.FoodItemDuplicateName,
                    (await dupResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);
            }

            // Internal whitespace is NOT altered/collapsed: "bun cha" (space) is distinct from "Bun\tCha" (tab)
            var spaceVariantResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userAToken,
                new CreateFoodItemRequest("bun cha"));
            Assert.Equal(HttpStatusCode.Created, spaceVariantResp.StatusCode);

            // Create item with leading/trailing Unicode whitespace + middle spaces/tab -> stored cleanly with middle whitespace intact
            var comTamResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userAToken,
                new CreateFoodItemRequest("\u3000Com  Tam\tSpec\r\n"));
            Assert.Equal(HttpStatusCode.Created, comTamResp.StatusCode);
            var comTamData = (await comTamResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;
            Assert.Equal("Com  Tam\tSpec", comTamData.Name);

            // Attempt UpdateItem on Com Tam to equivalent TAB/CRLF/Unicode names -> 409 FOOD_ITEM_DUPLICATE_NAME
            foreach (var updateDupName in new[] { "\tPHO BO\t", "\r\nhu tieu\r\n", "\u1680\u202Fmi quang\u3000" })
            {
                var updateDupResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{comTamData.Id}", userAToken,
                    new UpdateFoodItemRequest(updateDupName, null, null, IsActive: true));
                Assert.Equal(HttpStatusCode.Conflict, updateDupResp.StatusCode);
                Assert.Equal(ErrorCodes.FoodItemDuplicateName,
                    (await updateDupResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);
            }

            // Whitespace-only payloads (TAB/CR/LF/Unicode whitespace) must be rejected with 400 VALIDATION_REQUIRED
            foreach (var wsOnly in new[] { "\t\r\n", "\u1680\u202F\u3000", "\u00A0\u0085\u2028\u2029" })
            {
                var wsCreateResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userAToken,
                    new CreateFoodItemRequest(wsOnly));
                Assert.Equal(HttpStatusCode.BadRequest, wsCreateResp.StatusCode);
                Assert.Equal(ErrorCodes.ValidationRequired,
                    (await wsCreateResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);
            }

            var wsUpdateResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{comTamData.Id}", userAToken,
                new UpdateFoodItemRequest("\t\r\n\u3000", null, null, IsActive: true));
            Assert.Equal(HttpStatusCode.BadRequest, wsUpdateResp.StatusCode);
            Assert.Equal(ErrorCodes.ValidationRequired,
                (await wsUpdateResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Errors.First().Code);

            // Soft-deleted legacy item name CAN be reused
            var reuseDeletedResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userAToken,
                new CreateFoodItemRequest("banh cuon"));
            Assert.Equal(HttpStatusCode.Created, reuseDeletedResp.StatusCode);

            // Couple 2 already has normalized "pho bo" -> duplicate in Couple 2 returns 409
            var c2DupResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userCToken,
                new CreateFoodItemRequest("\u202FPHO BO\u3000"));
            Assert.Equal(HttpStatusCode.Conflict, c2DupResp.StatusCode);

            // Direct SQL verification: DB UX_FoodItems_Couple_Name blocks TAB, CR/LF, Unicode whitespace, internal-TAB, and inactive equivalents
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
                Assert.Contains(targetDb, db.Database.GetConnectionString()!, StringComparison.OrdinalIgnoreCase);

                var phoCount = await db.FoodItems.CountAsync(f =>
                    f.CoupleId == couple1Id && !f.IsDeleted && EF.Property<string?>(f, "NormalizedName") == "pho bo");
                Assert.Equal(1, phoCount);

                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, NCHAR(9) + N'pho bo' + NCHAR(9), {1}, 1, 0)",
                    couple1Id, userAId));
                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, NCHAR(13) + NCHAR(10) + N'HU TIEU' + NCHAR(160), {1}, 1, 0)",
                    couple1Id, userAId));
                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, NCHAR(5760) + N'mi quang' + NCHAR(8239) + NCHAR(12288), {1}, 1, 0)",
                    couple1Id, userAId));
                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, NCHAR(9) + N'bun' + NCHAR(9) + N'cha' + NCHAR(8287), {1}, 1, 0)",
                    couple1Id, userAId));
                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO app.FoodItems (CoupleId, Name, CreatedByUserId, IsActive, IsDeleted) VALUES ({0}, NCHAR(11) + N'bun rieu' + NCHAR(8202), {1}, 0, 0)",
                    couple1Id, userAId));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _fixture.ConnectionString);
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task Regression_Finding2_FoodTimestampsPreserveUtcOverHttpAndSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var tCreated = new DateTimeOffset(2026, 11, 26, 4, 41, 48, 648, TimeSpan.Zero).AddTicks(7181);
        factory.FakeTime.SetUtcNow(tCreated);

        var client = factory.CreateClient();
        var userA = await RegisterAndLoginAsync(factory, client, "reg2_a");
        var userB = await RegisterAndLoginAsync(factory, client, "reg2_b");
        await PairUsersAsync(client, userA, userB);

        // 1. POST /api/food-items -> CreatedAt has UTC marker & exact ticks
        var createResp = await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token,
            new CreateFoodItemRequest("Pho Bo"));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var createJson = await createResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(createJson))
        {
            var data = doc.RootElement.GetProperty("data");
            AssertUtcJsonTimestamp(data.GetProperty("createdAt").GetString(), tCreated.UtcDateTime, "POST /api/food-items createdAt");
            Assert.Equal(JsonValueKind.Null, data.GetProperty("updatedAt").ValueKind);
        }
        var createdItem = JsonSerializer.Deserialize<ApiResponse<FoodItemResponse>>(createJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Data!;
        Assert.Equal(DateTimeKind.Utc, createdItem.CreatedAt.Kind);

        // 2. PUT /api/food-items/{id} -> CreatedAt (read from SQL DATETIME2) AND UpdatedAt BOTH preserve UTC
        var tUpdated = tCreated.AddMinutes(15);
        factory.FakeTime.SetUtcNow(tUpdated);
        var updateResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/food-items/{createdItem.Id}", userB.Token,
            new UpdateFoodItemRequest("Pho Dac Biet", "#AABBCC", null, IsActive: true));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updateJson = await updateResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(updateJson))
        {
            var data = doc.RootElement.GetProperty("data");
            AssertUtcJsonTimestamp(data.GetProperty("createdAt").GetString(), tCreated.UtcDateTime, "PUT /api/food-items createdAt");
            AssertUtcJsonTimestamp(data.GetProperty("updatedAt").GetString(), tUpdated.UtcDateTime, "PUT /api/food-items updatedAt");
        }

        // 3. GET /api/food-items (materialized from SQL DATETIME2 as Unspecified) -> CreatedAt & UpdatedAt preserve UTC
        var listItemsResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-items", userA.Token);
        Assert.Equal(HttpStatusCode.OK, listItemsResp.StatusCode);
        var listItemsJson = await listItemsResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(listItemsJson))
        {
            var firstItem = doc.RootElement.GetProperty("data")[0];
            AssertUtcJsonTimestamp(firstItem.GetProperty("createdAt").GetString(), tCreated.UtcDateTime, "GET /api/food-items createdAt");
            AssertUtcJsonTimestamp(firstItem.GetProperty("updatedAt").GetString(), tUpdated.UtcDateTime, "GET /api/food-items updatedAt");
        }
        var listedItems = JsonSerializer.Deserialize<ApiResponse<IReadOnlyList<FoodItemResponse>>>(listItemsJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Data!;
        Assert.Equal(DateTimeKind.Utc, listedItems[0].CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, listedItems[0].UpdatedAt!.Value.Kind);

        // 4. POST /api/food-roulette/spins -> ResultAt has UTC marker & exact ticks
        var tSpin = tUpdated.AddMinutes(5);
        factory.FakeTime.SetUtcNow(tSpin);
        var spinKey = Guid.NewGuid().ToString();
        var spinResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, "{}", spinKey);
        Assert.Equal(HttpStatusCode.OK, spinResp.StatusCode);
        var spinJson = await spinResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(spinJson))
        {
            var data = doc.RootElement.GetProperty("data");
            AssertUtcJsonTimestamp(data.GetProperty("resultAt").GetString(), tSpin.UtcDateTime, "POST /api/food-roulette/spins resultAt");
        }

        // 5. Idempotent replay -> ResultAt has exact same UTC instant & marker
        factory.FakeTime.Advance(TimeSpan.FromHours(2));
        var replayResp = await SendRawJsonAsync(client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token, "{}", spinKey);
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        Assert.True(replayResp.Headers.TryGetValues("X-Cache-Lookup", out var cacheHeaders));
        Assert.Contains("HIT-IDEMPOTENT", cacheHeaders);
        var replayJson = await replayResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(replayJson))
        {
            var data = doc.RootElement.GetProperty("data");
            AssertUtcJsonTimestamp(data.GetProperty("resultAt").GetString(), tSpin.UtcDateTime, "Replay POST /api/food-roulette/spins resultAt");
        }

        // 6. GET /api/food-roulette/spins (materialized from SQL DATETIME2 as Unspecified) -> ResultAt has exact same UTC instant & marker
        var historyResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-roulette/spins?pageNumber=1&pageSize=20", userB.Token);
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        var historyJson = await historyResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(historyJson))
        {
            var firstSpin = doc.RootElement.GetProperty("data").GetProperty("items")[0];
            AssertUtcJsonTimestamp(firstSpin.GetProperty("resultAt").GetString(), tSpin.UtcDateTime, "GET /api/food-roulette/spins resultAt");
        }
        var historyDto = JsonSerializer.Deserialize<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>(
            historyJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Data!;
        Assert.Equal(DateTimeKind.Utc, historyDto.Items.Single().ResultAt.Kind);
        Assert.Equal(tSpin.UtcDateTime.Ticks, historyDto.Items.Single().ResultAt.Ticks);
    }

    [Fact]
    public async Task Regression_Finding3_SpinHistoryPaginationOverflowAndNormalPaging_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "reg3_a");
        var userB = await RegisterAndLoginAsync(factory, client, "reg3_b");
        await PairUsersAsync(client, userA, userB);

        await SendJsonAsync(client, HttpMethod.Post, "/api/food-items", userA.Token, new CreateFoodItemRequest("Pho"));

        // Seed 5 distinct spins on real SQL Server
        for (var i = 0; i < 5; i++)
        {
            factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
            var spinResp = await SendRawJsonAsync(
                client, HttpMethod.Post, "/api/food-roulette/spins", userA.Token,
                $"{{\"note\":\"Spin #{i + 1}\"}}", Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.OK, spinResp.StatusCode);
        }

        // 1. Repro overflow case: pageNumber=107374184&pageSize=20
        var reproResp = await SendJsonAsync<object>(client, HttpMethod.Get,
            "/api/food-roulette/spins?pageNumber=107374184&pageSize=20", userA.Token);
        Assert.Equal(HttpStatusCode.OK, reproResp.StatusCode);
        var reproPage = (await reproResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Empty(reproPage.Items);
        Assert.Equal(107374184, reproPage.PageNumber);
        Assert.Equal(20, reproPage.PageSize);
        Assert.Equal(5, reproPage.TotalItems);
        Assert.Equal(1, reproPage.TotalPages);
        Assert.True(reproPage.HasPreviousPage);
        Assert.False(reproPage.HasNextPage);

        // 2. Maximum 32-bit int pageNumber (2147483647) with both pageSize=20 and pageSize=100
        var maxIntResp = await SendJsonAsync<object>(client, HttpMethod.Get,
            $"/api/food-roulette/spins?pageNumber={int.MaxValue}&pageSize=20", userB.Token);
        Assert.Equal(HttpStatusCode.OK, maxIntResp.StatusCode);
        var maxIntPage = (await maxIntResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Empty(maxIntPage.Items);
        Assert.Equal(int.MaxValue, maxIntPage.PageNumber);
        Assert.Equal(5, maxIntPage.TotalItems);
        Assert.Equal(1, maxIntPage.TotalPages);
        Assert.True(maxIntPage.HasPreviousPage);
        Assert.False(maxIntPage.HasNextPage);

        var maxIntPage100Resp = await SendJsonAsync<object>(client, HttpMethod.Get,
            $"/api/food-roulette/spins?pageNumber={int.MaxValue}&pageSize=100", userB.Token);
        Assert.Equal(HttpStatusCode.OK, maxIntPage100Resp.StatusCode);

        // 3. Normal pagination remains completely accurate
        var p1 = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-roulette/spins?pageNumber=1&pageSize=2", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(2, p1.Items.Count);
        Assert.Equal(5, p1.TotalItems);
        Assert.Equal(3, p1.TotalPages);
        Assert.False(p1.HasPreviousPage);
        Assert.True(p1.HasNextPage);
        Assert.Equal(["Spin #5", "Spin #4"], p1.Items.Select(x => x.Note).ToArray());

        var p2 = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-roulette/spins?pageNumber=2&pageSize=2", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(["Spin #3", "Spin #2"], p2.Items.Select(x => x.Note).ToArray());
        Assert.True(p2.HasPreviousPage);
        Assert.True(p2.HasNextPage);

        var p3 = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/food-roulette/spins?pageNumber=3&pageSize=2", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>())!.Data!;
        Assert.Equal(["Spin #1"], p3.Items.Select(x => x.Note).ToArray());
        Assert.True(p3.HasPreviousPage);
        Assert.False(p3.HasNextPage);
    }

    private static void AssertUtcJsonTimestamp(string? rawTimestamp, DateTime expectedUtcInstant, string context)
    {
        Assert.False(string.IsNullOrWhiteSpace(rawTimestamp), $"{context}: timestamp is null or empty.");
        var hasUtcSuffix = rawTimestamp!.EndsWith("Z", StringComparison.Ordinal)
            || rawTimestamp.EndsWith("+00:00", StringComparison.Ordinal);
        Assert.True(hasUtcSuffix, $"{context}: expected UTC timezone marker ('Z' or '+00:00'), actual '{rawTimestamp}'.");

        var parsedOffset = DateTimeOffset.Parse(rawTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        Assert.Equal(TimeSpan.Zero, parsedOffset.Offset);
        Assert.Equal(expectedUtcInstant.Ticks, parsedOffset.UtcDateTime.Ticks);

        var parsedDateTime = DateTime.Parse(rawTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        Assert.Equal(DateTimeKind.Utc, parsedDateTime.Kind);
        Assert.Equal(expectedUtcInstant.Ticks, parsedDateTime.Ticks);
    }
}
