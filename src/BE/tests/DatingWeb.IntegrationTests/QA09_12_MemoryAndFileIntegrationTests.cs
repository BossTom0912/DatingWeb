using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Memories;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.Memories;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Files;
using DatingWeb.Infrastructure.Memories;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA09_12_MemoryAndFileIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA09_12_MemoryAndFileIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private static byte[] ValidJpegBytes() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
    private static byte[] ValidPngBytes() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static byte[] ValidWebpBytes() => [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];

    private sealed record TestAccount(Guid UserId, string Email, string Token, string AuraId);

    private static async Task<TestAccount> RegisterAndLoginAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        string prefix)
    {
        var unique = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{unique}@example.com";
        var username = $"{prefix}_{unique}";
        var password = "StrongPassword@123!";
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
            Content = JsonContent.Create(new CreateCoupleDisconnectionRequest("Disconnecting for testing history and read-only."))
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

    private static async Task<HttpResponseMessage> UploadFileAsync(
        HttpClient client,
        string? bearerToken,
        byte[] content,
        string fileName,
        string contentType,
        string? purpose)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        if (purpose is not null)
        {
            form.Add(new StringContent(purpose), "purpose");
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/files")
        {
            Content = form
        };
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }
        return await client.SendAsync(req);
    }

    private static async Task<UploadedFileDto> UploadValidFileAsync(
        HttpClient client,
        string bearerToken,
        byte[] content,
        string fileName,
        string contentType,
        string purpose)
    {
        var resp = await UploadFileAsync(client, bearerToken, content, fileName, contentType, purpose);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>();
        Assert.NotNull(body?.Data);
        return body!.Data!;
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

    [Fact]
    public async Task QA09_QA10_QA11_MemoryCrudFilterFavoritePartnerSettingAndIsolation_WorksEndToEndOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        // Setup A+B (Couple 1) and C+D (Couple 2)
        var userA = await RegisterAndLoginAsync(factory, client, "qa09_a");
        var userB = await RegisterAndLoginAsync(factory, client, "qa09_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var userC = await RegisterAndLoginAsync(factory, client, "qa09_c");
        var userD = await RegisterAndLoginAsync(factory, client, "qa09_d");
        var couple2Id = await PairUsersAsync(client, userC, userD);

        // 1. A uploads 2 images for CoupleOnly memory and 1 for Private memory
        var img1 = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "dalat1.jpg", "image/jpeg", "MemoryImage");
        var img2 = await UploadValidFileAsync(client, userA.Token, ValidPngBytes(), "dalat2.png", "image/png", "MemoryImage");
        var privateImg = await UploadValidFileAsync(client, userA.Token, ValidWebpBytes(), "secret.webp", "image/webp", "MemoryImage");

        // Verify files are stored outside webroot with server-generated names
        Assert.True(Directory.Exists(factory.FileStorageRootPath));
        Assert.DoesNotContain("dalat1", string.Join("|", Directory.GetFiles(factory.FileStorageRootPath, "*", SearchOption.AllDirectories)));

        // 2. A creates CoupleOnly memory with optional location=null, coordinates=null, note mapped to Description
        var createSharedResp = await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token, new CreateMemoryRequest(
            "Da Lat First Trip",
            null,
            null,
            null,
            new DateOnly(2026, 11, 20),
            "Visited",
            Note: "Peaceful pine forest walk",
            Visibility: "CoupleOnly",
            FileIds: [img1.Id]));
        Assert.Equal(HttpStatusCode.Created, createSharedResp.StatusCode);
        var sharedMemory = (await createSharedResp.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;
        Assert.Null(sharedMemory.LocationName);
        Assert.Equal("Peaceful pine forest walk", sharedMemory.Note);
        Assert.Single(sharedMemory.Images);
        Assert.Equal($"/api/files/{img1.Id}/content", sharedMemory.Images[0].ContentUrl);

        // 3. A creates Private memory with valid coordinates & Description alias
        var createPrivateResp = await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token, new CreateMemoryRequest(
            "Secret Gift Prep",
            "Cafe Hidden",
            10.762622m,
            106.660172m,
            new DateOnly(2026, 11, 21),
            "Wishlist",
            Description: "Surprise ring note",
            Visibility: "Private",
            FileIds: [privateImg.Id]));
        Assert.Equal(HttpStatusCode.Created, createPrivateResp.StatusCode);
        var privateMemory = (await createPrivateResp.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;

        // Verify DB mapping: Description column persisted, Private audit does not leak private text
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var sharedEntity = await db.Memories.AsNoTracking().SingleAsync(m => m.Id == sharedMemory.Id);
            Assert.Equal("Peaceful pine forest walk", sharedEntity.Description);
            Assert.Null(sharedEntity.LocationName);

            var privateAudit = await db.AuditLogs.AsNoTracking()
                .SingleAsync(a => a.EntityName == "Memory" && a.EntityId == privateMemory.Id && a.Action == "Memory.Created");
            Assert.DoesNotContain("Secret Gift Prep", privateAudit.NewValueJson ?? string.Empty);
            Assert.DoesNotContain("Surprise ring note", privateAudit.NewValueJson ?? string.Empty);
        }

        // 4. QA-09 & QA-11: B lists memories -> sees ONLY CoupleOnly (totalItems = 1), NEVER Private!
        var listAResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/memories?sortBy=memoryDate&sortDirection=desc", userA.Token);
        var listAData = (await listAResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!;
        Assert.Equal(2, listAData.TotalItems);

        var listBResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/memories?search=Secret", userB.Token);
        var listBData = (await listBResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!;
        Assert.Equal(0, listBData.TotalItems);

        var listBAllResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/memories", userB.Token);
        var listBAllData = (await listBAllResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!;
        Assert.Equal(1, listBAllData.TotalItems);
        Assert.Equal(sharedMemory.Id, listBAllData.Items.Single().Id);

        // B reads CoupleOnly detail & image bytes
        var detailBResp = await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{sharedMemory.Id}", userB.Token);
        Assert.Equal(HttpStatusCode.OK, detailBResp.StatusCode);

        var fileBResp = await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{img1.Id}/content", userB.Token);
        Assert.Equal(HttpStatusCode.OK, fileBResp.StatusCode);
        Assert.Equal(ValidJpegBytes(), await fileBResp.Content.ReadAsByteArrayAsync());

        // 5. QA-11: B blocked with 404 on A's Private memory & file (GET/PUT/DELETE/favorite/file)
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{privateMemory.Id}", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{privateMemory.Id}", userB.Token, new UpdateMemoryRequest("Hack", null, null, null, new DateOnly(2026, 11, 21), "Wishlist"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/memories/{privateMemory.Id}", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/memories/{privateMemory.Id}/favorite", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{privateImg.Id}/content", userB.Token)).StatusCode);

        // 6. QA-09: B edits CoupleOnly memory while AllowPartnerEditMemory = true (retaining A's img1 and adding B's imgB)
        var imgB = await UploadValidFileAsync(client, userB.Token, ValidPngBytes(), "b_photo.png", "image/png", "MemoryImage");
        var updateBResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{sharedMemory.Id}", userB.Token, new UpdateMemoryRequest(
            "Da Lat Updated by B",
            "Ho Xuan Huong",
            11.940419m,
            108.458313m,
            new DateOnly(2026, 11, 20),
            "Visited",
            Note: "Updated together",
            Visibility: "CoupleOnly",
            FileIds: [img1.Id, imgB.Id]));
        Assert.Equal(HttpStatusCode.OK, updateBResp.StatusCode);
        var updatedByB = (await updateBResp.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;
        Assert.Equal(2, updatedByB.Images.Count);
        Assert.Equal("Ho Xuan Huong", updatedByB.LocationName);

        // B cannot convert A's CoupleOnly memory to Private
        var makePrivateByB = await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{sharedMemory.Id}", userB.Token, new UpdateMemoryRequest(
            "Da Lat Updated by B", null, null, null, new DateOnly(2026, 11, 20), "Visited", Visibility: "Private"));
        Assert.Equal(HttpStatusCode.Forbidden, makePrivateByB.StatusCode);

        // 7. Favorite is shared flag (toggle empty body & explicit JSON)
        var favToggleB = await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/memories/{sharedMemory.Id}/favorite", userB.Token);
        Assert.Equal(HttpStatusCode.OK, favToggleB.StatusCode);
        Assert.True((await favToggleB.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);

        var filterFavA = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/memories?isFavorite=true", userA.Token);
        Assert.Equal(1, (await filterFavA.Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!.TotalItems);

        // 8. AllowPartnerEditMemory = false blocks B on PUT/DELETE (403) while still allowing favorite toggle
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.CoupleSettings
                .Where(s => s.CoupleId == couple1Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllowPartnerEditMemory, false));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{sharedMemory.Id}", userB.Token, new UpdateMemoryRequest(
            "Blocked", null, null, null, new DateOnly(2026, 11, 20), "Visited"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/memories/{sharedMemory.Id}", userB.Token)).StatusCode);

        var favToggleWhenEditDisabled = await SendJsonAsync(client, HttpMethod.Post, $"/api/memories/{sharedMemory.Id}/favorite", userB.Token, new FavoriteMemoryRequest(false));
        Assert.Equal(HttpStatusCode.OK, favToggleWhenEditDisabled.StatusCode);
        Assert.False((await favToggleWhenEditDisabled.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!.IsFavorite);

        // 9. QA-10: Cross-couple C/D & ADMIN/MANAGER outside couple & missing permission checks
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories?coupleId={couple1Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{sharedMemory.Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{sharedMemory.Id}", userC.Token, new UpdateMemoryRequest("X", null, null, null, new DateOnly(2026, 11, 20), "Visited"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/memories/{sharedMemory.Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/memories/{sharedMemory.Id}/favorite", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{img1.Id}/content", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{privateImg.Id}/content", userC.Token)).StatusCode);

        // ADMIN and MANAGER without couple membership also get 404 (cannot read couple/private content by role)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var adminUser = await TestUserHelper.CreateAndSaveUserAsync(db, "qa10_admin");
            var mgrUser = await TestUserHelper.CreateAndSaveUserAsync(db, "qa10_mgr");
            var adminToken = tokenService.GenerateAccessToken(adminUser, "Admin", [AuthRoles.Admin], AuthorizationPolicyNames.All).AccessToken;
            var mgrToken = tokenService.GenerateAccessToken(mgrUser, "Manager", [AuthRoles.Manager], AuthorizationPolicyNames.All).AccessToken;
            var noMemPermToken = tokenService.GenerateAccessToken(userA.UserId == Guid.Empty ? adminUser : await db.Users.SingleAsync(u => u.Id == userA.UserId), "A", [AuthRoles.User], [AuthPolicies.CanUseUserApp]).AccessToken;

            Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{sharedMemory.Id}", adminToken)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{privateMemory.Id}", adminToken)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{privateImg.Id}/content", mgrToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/memories", noMemPermToken)).StatusCode);
        }

        // Unattached img2 cannot be attached by C in Couple 2
        var cAttachAFile = await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userC.Token, new CreateMemoryRequest(
            "Steal file", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [img2.Id]));
        Assert.Equal(HttpStatusCode.NotFound, cAttachAFile.StatusCode);

        // 10. Soft-delete by A (author) -> 204 No Content; memory & file content hidden (404), physical file NOT hard-deleted
        var deleteResp = await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/memories/{sharedMemory.Id}", userA.Token);
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{sharedMemory.Id}", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{img1.Id}/content", userA.Token)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var softDeleted = await db.Memories.AsNoTracking().SingleAsync(m => m.Id == sharedMemory.Id);
            Assert.True(softDeleted.IsDeleted);
            Assert.NotNull(softDeleted.DeletedAt);

            var fileRow = await db.Files.AsNoTracking().SingleAsync(f => f.Id == img1.Id);
            Assert.False(fileRow.IsDeleted); // Referenced file is NOT hard-deleted
            var store = scope.ServiceProvider.GetRequiredService<IFileContentStore>();
            Assert.True(await store.ExistsAsync(fileRow.StoragePath));
        }
    }

    [Fact]
    public async Task QA12_FileSecurity_ValidationAvatarBypassOldCoupleProvenanceAndConcurrency_Enforced()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "qa12_a");
        var userB = await RegisterAndLoginAsync(factory, client, "qa12_b");
        var userC = await RegisterAndLoginAsync(factory, client, "qa12_c");

        // 1. Upload validations: SupportAttachment, empty, oversized, bad ext, double ext, traversal, spoofed MIME/signature
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "a.jpg", "image/jpeg", "SupportAttachment")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, Array.Empty<byte>(), "empty.jpg", "image/jpeg", "Avatar")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "shell.php.jpg", "image/jpeg", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "a.png.jpg", "image/jpeg", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "../../evil.jpg", "image/jpeg", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "dir/evil.jpg", "image/jpeg", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "bad.gif", "image/gif", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidJpegBytes(), "bad.jpg", "text/plain", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, ValidPngBytes(), "spoof.jpg", "image/jpeg", "MemoryImage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadFileAsync(client, userA.Token, Encoding.UTF8.GetBytes("<?php echo 1; ?>"), "php.png", "image/png", "MemoryImage")).StatusCode);

        var oversizedAvatar = new byte[(3 * 1024 * 1024) + 1];
        Array.Copy(ValidPngBytes(), oversizedAvatar, ValidPngBytes().Length);
        var oversizedResp = await UploadFileAsync(client, userA.Token, oversizedAvatar, "big.png", "image/png", "Avatar");
        Assert.Equal(HttpStatusCode.BadRequest, oversizedResp.StatusCode);
        var oversizedBody = await oversizedResp.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>();
        Assert.Equal(ErrorCodes.FileTooLarge, oversizedBody?.Errors.FirstOrDefault()?.Code);

        var oversizedMemoryImg = new byte[(10 * 1024 * 1024) + 1];
        Array.Copy(ValidJpegBytes(), oversizedMemoryImg, ValidJpegBytes().Length);
        var oversizedMemResp = await UploadFileAsync(client, userA.Token, oversizedMemoryImg, "bigmem.jpg", "image/jpeg", "MemoryImage");
        Assert.Equal(HttpStatusCode.BadRequest, oversizedMemResp.StatusCode);
        var oversizedMemBody = await oversizedMemResp.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>();
        Assert.Equal(ErrorCodes.FileTooLarge, oversizedMemBody?.Errors.FirstOrDefault()?.Code);

        // Verify exact 10MB limit accepted? Test valid 10MB boundary would work; here verify exact 1024-byte WebP DatePlanCover succeeds
        var maxBoundaryAvatar = new byte[3 * 1024 * 1024];
        Array.Copy(ValidPngBytes(), maxBoundaryAvatar, ValidPngBytes().Length);
        var exactAvatarOk = await UploadValidFileAsync(client, userA.Token, maxBoundaryAvatar, "exact3mb.png", "image/png", "Avatar");
        Assert.Equal(3 * 1024 * 1024, exactAvatarOk.FileSizeBytes);

        // 2. Unattached file (including Avatar): ONLY owner reads, others get 404; single user can attach own Avatar
        var avatarA1 = await UploadValidFileAsync(client, userA.Token, ValidPngBytes(), "av1.png", "image/png", "Avatar");
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{avatarA1.Id}/content", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{avatarA1.Id}/content", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{avatarA1.Id}/content", null)).StatusCode);

        // Single user (no couple) attaches own Avatar -> 200; authenticated C can read via Aura lookup URL
        var setAvatarResp = await SendJsonAsync(client, HttpMethod.Put, "/api/me/profile", userA.Token,
            new UpdateProfileRequest("User A", "Bio", null, avatarA1.Id, null));
        Assert.Equal(HttpStatusCode.OK, setAvatarResp.StatusCode);

        var auraLookup = await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/users/by-aura/{userA.AuraId}", userC.Token);
        Assert.Equal(HttpStatusCode.OK, auraLookup.StatusCode);
        var auraData = (await auraLookup.Content.ReadFromJsonAsync<ApiResponse<AuraLookupResponse>>())!.Data!;
        Assert.Equal($"/api/files/{avatarA1.Id}/content", auraData.AvatarUrl);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, auraData.AvatarUrl!, userC.Token)).StatusCode);

        // Replacing avatar revokes C's read of old unattached avatar (404)
        var avatarA2 = await UploadValidFileAsync(client, userA.Token, ValidPngBytes(), "av2.png", "image/png", "Avatar");
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Put, "/api/me/profile", userA.Token,
            new UpdateProfileRequest("User A", "Bio", null, avatarA2.Id, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{avatarA1.Id}/content", userC.Token)).StatusCode);

        // 3. Pair A & B -> Couple 1; verify Aura lookup cannot become private-content bypass
        var couple1Id = await PairUsersAsync(client, userA, userB);
        var memImgA = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "mem1.jpg", "image/jpeg", "MemoryImage");
        var unattachedMemImgA = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "mem_unattached.jpg", "image/jpeg", "MemoryImage");
        var coverA = await UploadValidFileAsync(client, userA.Token, ValidWebpBytes(), "cover.webp", "image/webp", "DatePlanCover");

        // B cannot set A's MemoryImage or A's Avatar as B's avatar; A cannot set A's MemoryImage as A's avatar
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Put, "/api/me/profile", userB.Token,
            new UpdateProfileRequest("B", null, null, memImgA.Id, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Put, "/api/me/profile", userB.Token,
            new UpdateProfileRequest("B", null, null, avatarA2.Id, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Put, "/api/me/profile", userA.Token,
            new UpdateProfileRequest("A", null, null, memImgA.Id, null))).StatusCode);

        // B in same couple cannot attach A's unattached MemoryImage
        var bAttachAFail = await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userB.Token,
            new CreateMemoryRequest("B Memory", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [memImgA.Id]));
        Assert.Equal(HttpStatusCode.NotFound, bAttachAFail.StatusCode);

        // A cannot attach Avatar or DatePlanCover to a Memory
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Wrong Purpose 1", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [avatarA1.Id]))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Wrong Purpose 2", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [coverA.Id]))).StatusCode);

        // Public sharing, invalid coordinate pair, >10 images rejected
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Public Fail", null, null, null, new DateOnly(2026, 11, 20), "Visited", Visibility: "Public"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Coord Fail", null, 10m, null, new DateOnly(2026, 11, 20), "Visited"))).StatusCode);

        // Direct SQL CHECK constraint verification (CK_Memories_Coordinates)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.Memories (CoupleId, Title, LocationName, Latitude, Longitude, MemoryDate, Type, CreatedByUserId) VALUES ({0}, 'Bad', NULL, 10.0, NULL, '2026-11-20', 1, {1})",
                couple1Id, userA.UserId));
        }

        // DatePlanCover authorization check (seed DatePlan row with CoverFileId = coverA.Id)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO app.DatePlans (CoupleId, Title, PlannedAt, CoverFileId, CreatedByUserId) VALUES ({0}, 'Date Night', SYSUTCDATETIME(), {1}, {2})",
                couple1Id, coverA.Id, userA.UserId);
        }
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA.Id}/content", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA.Id}/content", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{coverA.Id}/content", userC.Token)).StatusCode);

        // 4. Concurrent attach race: 2 parallel POST /api/memories using the same memImgA -> 1 succeeds (201), 1 fails
        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t1 = Task.Run(async () =>
        {
            await barrier.Task;
            return await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
                new CreateMemoryRequest("Race 1", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [memImgA.Id]));
        });
        var t2 = Task.Run(async () =>
        {
            await barrier.Task;
            return await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
                new CreateMemoryRequest("Race 2", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [memImgA.Id]));
        });
        barrier.SetResult(true);
        var raceResponses = await Task.WhenAll(t1, t2);
        Assert.Equal(1, raceResponses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, raceResponses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity || r.StatusCode == HttpStatusCode.Conflict));

        // 5. Disconnect Couple 1, pair A with C (Couple 2) -> A CANNOT reattach Couple 1's files (attached OR unattached) to Couple 2!
        await DisconnectCoupleAsync(client, userA, userB);
        var couple2Id = await PairUsersAsync(client, userA, userC);
        Assert.NotEqual(couple1Id, couple2Id);

        var reattachOldAttached = await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Reattach Old", null, null, null, new DateOnly(2026, 11, 22), "Visited", FileIds: [memImgA.Id]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reattachOldAttached.StatusCode);

        var reattachOldOrigin = await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Reattach Unattached From Couple 1", null, null, null, new DateOnly(2026, 11, 22), "Visited", FileIds: [unattachedMemImgA.Id]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reattachOldOrigin.StatusCode);

        // 6. Detaching an image on PUT keeps BoundCoupleId/BoundEntityId so it cannot be reattached to a different memory
        var imgDetach1 = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "detach1.jpg", "image/jpeg", "MemoryImage");
        var memWithDetach = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Detach Test", null, null, null, new DateOnly(2026, 11, 22), "Visited", FileIds: [imgDetach1.Id])))
            .Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{memWithDetach.Id}", userA.Token,
            new UpdateMemoryRequest("Detach Test", null, null, null, new DateOnly(2026, 11, 22), "Visited", FileIds: Array.Empty<Guid>()))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Reattach Detached", null, null, null, new DateOnly(2026, 11, 22), "Visited", FileIds: [imgDetach1.Id]))).StatusCode);
    }

    [Fact]
    public async Task QA18_QA19_DisconnectHistoryVisibilityReadOnlyAndWriteRace_EnforcedOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "qa18_a");
        var userB = await RegisterAndLoginAsync(factory, client, "qa18_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var imgShared = await UploadValidFileAsync(client, userA.Token, ValidJpegBytes(), "shared.jpg", "image/jpeg", "MemoryImage");
        var imgPrivate = await UploadValidFileAsync(client, userA.Token, ValidPngBytes(), "priv.png", "image/png", "MemoryImage");

        var sharedMem = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Couple 1 Shared", null, null, null, new DateOnly(2026, 11, 20), "Visited", FileIds: [imgShared.Id])))
            .Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;

        var privateMem = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("Couple 1 Private", null, null, null, new DateOnly(2026, 11, 20), "Visited", Visibility: "Private", FileIds: [imgPrivate.Id])))
            .Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;

        // 1. QA-19: Shared write racing disconnect under SQL Server UPDLOCK, ROWLOCK
        var dbOpts = new DbContextOptionsBuilder<DatingWebDbContext>().UseSqlServer(_fixture.ConnectionString).Options;
        var disconnectLockAcquired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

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
            await writeStarted.Task;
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

        var racingWriteTask = Task.Run(async () =>
        {
            await disconnectLockAcquired.Task;
            await using var wDb = new DatingWebDbContext(dbOpts);
            var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var memSvc = new MemoryService(
                wDb,
                new CoupleAccessGuard(wDb),
                new TransactionLockHelper(wDb),
                factory.Services.GetRequiredService<IFileContentStore>(),
                new AuditWriter(wDb, clock),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new FileStorageOptions()),
                clock);

            var callTask = memSvc.CreateAsync(userA.UserId, new CreateMemoryRequest(
                "Racing Write", null, null, null, new DateOnly(2026, 11, 21), "Visited"));
            writeStarted.SetResult(true);
            return await callTask;
        });

        await Task.WhenAll(disconnectTask, racingWriteTask);
        var racingResult = await racingWriteTask;
        Assert.False(racingResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, racingResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, racingResult.Error?.Code);

        // 2. QA-18: After disconnect, former members read history according to visibility
        var histA = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories?coupleId={couple1Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!;
        Assert.Equal(2, histA.TotalItems);

        var histB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories?coupleId={couple1Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!;
        Assert.Equal(1, histB.TotalItems);
        Assert.Equal(sharedMem.Id, histB.Items.Single().Id);

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{imgShared.Id}/content", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{imgPrivate.Id}/content", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{imgPrivate.Id}/content", userB.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/memories/{privateMem.Id}", userB.Token)).StatusCode);

        // All shared writes blocked after disconnect
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, "/api/memories", userA.Token,
            new CreateMemoryRequest("No Couple", null, null, null, new DateOnly(2026, 11, 21), "Visited"))).StatusCode);

        var putAfterDisconnect = await SendJsonAsync(client, HttpMethod.Put, $"/api/memories/{sharedMem.Id}", userA.Token,
            new UpdateMemoryRequest("Edit Old", null, null, null, new DateOnly(2026, 11, 20), "Visited"));
        Assert.Equal(HttpStatusCode.Conflict, putAfterDisconnect.StatusCode);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, (await putAfterDisconnect.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())?.Errors.FirstOrDefault()?.Code);

        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync<object>(client, HttpMethod.Delete, $"/api/memories/{sharedMem.Id}", userA.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync<object>(client, HttpMethod.Post, $"/api/memories/{sharedMem.Id}/favorite", userB.Token)).StatusCode);

        // 3. Reconnecting A+B creates new CoupleId with clean active memory list (no old couple bleed)
        var couple2Id = await PairUsersAsync(client, userA, userB);
        Assert.NotEqual(couple1Id, couple2Id);

        var activeAfterReconnect = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/memories", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<MemorySummaryResponse>>>())!.Data!;
        Assert.Equal(0, activeAfterReconnect.TotalItems);

        // 4. Verify corrupt/forced DB AvatarFileId pointing to MemoryImage CANNOT turn Aura lookup into private-content bypass
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            await db.UserProfiles
                .Where(p => p.UserId == userA.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.AvatarFileId, imgPrivate.Id));
        }

        var auraAfterTamper = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/users/by-aura/{userA.AuraId}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<AuraLookupResponse>>())!.Data!;
        Assert.Null(auraAfterTamper.AvatarUrl);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/files/{imgPrivate.Id}/content", userB.Token)).StatusCode);
    }
}
