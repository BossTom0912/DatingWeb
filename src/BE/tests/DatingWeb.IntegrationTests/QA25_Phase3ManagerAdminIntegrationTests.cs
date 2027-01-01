using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.Dashboard;
using DatingWeb.Contracts.Food;
using DatingWeb.Contracts.Manager;
using DatingWeb.Contracts.Memories;
using DatingWeb.Contracts.Profile;
using DatingWeb.Contracts.Reports;
using DatingWeb.Contracts.SupportTickets;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA25_Phase3ManagerAdminIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA25_Phase3ManagerAdminIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record UserSession(Guid UserId, string Email, string UserName, string AccessToken, string RefreshToken, string AuraId);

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

        return new UserSession(auth.User.Id, email, userName, auth.AccessToken, auth.RefreshToken, profile.AuraId);
    }

    private static async Task<UserSession> PromoteAndReloginAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        UserSession baseUser,
        string roleCode)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var role = await db.Roles.SingleAsync(r => r.Code == roleCode);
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

        return baseUser with { AccessToken = auth.AccessToken, RefreshToken = auth.RefreshToken };
    }

    private static async Task<Guid> PairUsersAsync(HttpClient client, UserSession sender, UserSession receiver)
    {
        using var sendReq = Authed(
            HttpMethod.Post,
            "/api/couple-invitations",
            sender.AccessToken,
            new SendCoupleInvitationRequest(receiver.AuraId, "Let's connect!"));
        var sendResp = await client.SendAsync(sendReq);
        Assert.Equal(HttpStatusCode.Created, sendResp.StatusCode);
        var inv = (await sendResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

        using var accReq = Authed(
            HttpMethod.Post,
            $"/api/couple-invitations/{inv.Id}/accept",
            receiver.AccessToken,
            new AcceptCoupleInvitationRequest(new DateOnly(2025, 2, 14)));
        var accResp = await client.SendAsync(accReq);
        Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
        var couple = (await accResp.Content.ReadFromJsonAsync<ApiResponse<CoupleSummaryResponse>>())!.Data!;
        return couple.CoupleId;
    }

    private static byte[] ValidJpegBytes() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    private static async Task<UploadedFileDto> UploadImageAsync(HttpClient client, string token, string purpose)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ValidJpegBytes());
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(fileContent, "file", "evidence.jpg");
        form.Add(new StringContent(purpose), "purpose");

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/files") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ApiResponse<UploadedFileDto>>())!.Data!;
    }

    [Fact]
    public async Task QA25_UserAndManager_ReportModeration_SupportTicket_AndTemplates_EndToEnd()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var userA = await RegisterAndVerifyAsync(factory, client, "p3_usera");
        var userB = await RegisterAndVerifyAsync(factory, client, "p3_userb");
        var outsider = await RegisterAndVerifyAsync(factory, client, "p3_out");
        var manager = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p3_mgr"), AuthRoles.Manager);

        // RBAC isolation: USER cannot access /api/manager/*
        using (var forbiddenReq = Authed(HttpMethod.Get, "/api/manager/dashboard", userA.AccessToken))
        {
            var resp = await client.SendAsync(forbiddenReq);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }

        // Pair A & B, upload MemoryImage, create CoupleOnly Memory
        await PairUsersAsync(client, userA, userB);
        var memImage = await UploadImageAsync(client, userA.AccessToken, nameof(FilePurpose.MemoryImage));

        using var createMemReq = Authed(
            HttpMethod.Post,
            "/api/memories",
            userA.AccessToken,
            new CreateMemoryRequest("Sunset Trip", "Da Lat", 11.94m, 108.45m, new DateOnly(2026, 3, 10), "Visited", null, "Nice memory", "CoupleOnly", [memImage.Id]));
        var createMemResp = await client.SendAsync(createMemReq);
        Assert.Equal(HttpStatusCode.Created, createMemResp.StatusCode);
        var memory = (await createMemResp.Content.ReadFromJsonAsync<ApiResponse<MemoryDetailResponse>>())!.Data!;

        // BOLA: Outsider cannot report couple's memory (404)
        using (var bolaReq = Authed(HttpMethod.Post, "/api/reports", outsider.AccessToken, new CreateReportRequest("Memory", memory.Id, "HARASSMENT", "Outside")))
        {
            var resp = await client.SendAsync(bolaReq);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        // UserB reports memory -> 201
        using var reportReq = Authed(HttpMethod.Post, "/api/reports", userB.AccessToken, new CreateReportRequest("Memory", memory.Id, "INAPPROPRIATE", "Please review"));
        var reportResp = await client.SendAsync(reportReq);
        Assert.Equal(HttpStatusCode.Created, reportResp.StatusCode);
        var report = (await reportResp.Content.ReadFromJsonAsync<ApiResponse<UserReportDetailResponse>>())!.Data!;

        // Duplicate open report -> 409
        using (var dupReq = Authed(HttpMethod.Post, "/api/reports", userB.AccessToken, new CreateReportRequest("Memory", memory.Id, "INAPPROPRIATE", "Again")))
        {
            var resp = await client.SendAsync(dupReq);
            Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        }

        // Manager opens detail -> sees evidence & images, adds internal note, downloads reported evidence file
        using var mgrDetailReq = Authed(HttpMethod.Get, $"/api/manager/reports/{report.Id}", manager.AccessToken);
        var mgrDetailResp = await client.SendAsync(mgrDetailReq);
        Assert.Equal(HttpStatusCode.OK, mgrDetailResp.StatusCode);
        var mgrDetail = (await mgrDetailResp.Content.ReadFromJsonAsync<ApiResponse<ManagerReportDetailResponse>>())!.Data!;
        Assert.Equal("Sunset Trip", mgrDetail.Evidence.Title);
        Assert.Single(mgrDetail.Evidence.Images);

        using (var noteReq = Authed(HttpMethod.Post, $"/api/manager/reports/{report.Id}/notes", manager.AccessToken, new AddReportNoteRequest("Internal staff note - secret")))
        {
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(noteReq)).StatusCode);
        }

        // User's GET /api/reports/my/{id} must NOT leak internal ReportNotes
        using (var myReportReq = Authed(HttpMethod.Get, $"/api/reports/my/{report.Id}", userB.AccessToken))
        {
            var rawJson = await (await client.SendAsync(myReportReq)).Content.ReadAsStringAsync();
            Assert.DoesNotContain("Internal staff note - secret", rawJson);
        }

        // Manager hides reported memory -> USER can no longer view it, but Manager can STILL view evidence image!
        using (var hideReq = Authed(HttpMethod.Post, $"/api/manager/reports/{report.Id}/moderate-target", manager.AccessToken, new ModerateReportTargetRequest("Hide", "Policy violation verified", mgrDetail.RowVersion)))
        {
            var hideResp = await client.SendAsync(hideReq);
            Assert.Equal(HttpStatusCode.OK, hideResp.StatusCode);
            var afterHide = (await hideResp.Content.ReadFromJsonAsync<ApiResponse<ManagerReportDetailResponse>>())!.Data!;
            Assert.Equal("Hidden", afterHide.Evidence.ModerationStatus);
        }

        using (var userGetHidden = Authed(HttpMethod.Get, $"/api/memories/{memory.Id}", userA.AccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(userGetHidden)).StatusCode);
        }

        using (var mgrDownloadHiddenImg = Authed(HttpMethod.Get, $"/api/files/{memImage.Id}/content", manager.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(mgrDownloadHiddenImg)).StatusCode);
        }

        // Manager resolves report
        using (var freshDetailReq = Authed(HttpMethod.Get, $"/api/manager/reports/{report.Id}", manager.AccessToken))
        {
            var fresh = (await (await client.SendAsync(freshDetailReq)).Content.ReadFromJsonAsync<ApiResponse<ManagerReportDetailResponse>>())!.Data!;
            using var resolveReq = Authed(HttpMethod.Patch, $"/api/manager/reports/{report.Id}/status", manager.AccessToken, new UpdateReportStatusRequest("Resolved", "Content hidden per community guidelines", fresh.RowVersion));
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(resolveReq)).StatusCode);
        }

        // Solo outsider uploads SupportAttachment and creates SupportTicket -> Manager replies -> User closes -> Reply blocked 409
        var supportAtt = await UploadImageAsync(client, outsider.AccessToken, nameof(FilePurpose.SupportAttachment));
        using var createTicketReq = Authed(HttpMethod.Post, "/api/support-tickets", outsider.AccessToken, new CreateSupportTicketRequest("Login issue", "Cannot sync", "High", supportAtt.Id));
        var createTicketResp = await client.SendAsync(createTicketReq);
        Assert.Equal(HttpStatusCode.Created, createTicketResp.StatusCode);
        var ticket = (await createTicketResp.Content.ReadFromJsonAsync<ApiResponse<SupportTicketDetailResponse>>())!.Data!;

        // Manager can view SupportAttachment image
        using (var mgrAttReq = Authed(HttpMethod.Get, $"/api/files/{supportAtt.Id}/content", manager.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(mgrAttReq)).StatusCode);
        }

        using (var mgrReplyReq = Authed(HttpMethod.Post, $"/api/manager/support-tickets/{ticket.Id}/messages", manager.AccessToken, new ReplySupportTicketRequest("We fixed it!")))
        {
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(mgrReplyReq)).StatusCode);
        }

        using (var closeReq = Authed(HttpMethod.Post, $"/api/support-tickets/my/{ticket.Id}/close", outsider.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(closeReq)).StatusCode);
        }

        using (var replyAfterClose = Authed(HttpMethod.Post, $"/api/support-tickets/my/{ticket.Id}/messages", outsider.AccessToken, new ReplySupportTicketRequest("Still open?")))
        {
            Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(replyAfterClose)).StatusCode);
        }

        // Manager creates FoodCategory, User creates FoodItem in it, Manager deactivates category -> User can STILL update existing FoodItem!
        var catCode = $"P3_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        using var createCatReq = Authed(HttpMethod.Post, "/api/manager/templates/food-categories", manager.AccessToken, new CreateFoodCategoryRequest(catCode, "Phase3 Food", 5, true));
        var createCatResp = await client.SendAsync(createCatReq);
        Assert.Equal(HttpStatusCode.Created, createCatResp.StatusCode);
        var cat = (await createCatResp.Content.ReadFromJsonAsync<ApiResponse<ManagerFoodCategoryResponse>>())!.Data!;

        using var createFoodReq = Authed(HttpMethod.Post, "/api/food-items", userA.AccessToken, new CreateFoodItemRequest("Bun Bo Hue", "#e11d48", cat.Id));
        var createFoodResp = await client.SendAsync(createFoodReq);
        Assert.Equal(HttpStatusCode.Created, createFoodResp.StatusCode);
        var food = (await createFoodResp.Content.ReadFromJsonAsync<ApiResponse<FoodItemResponse>>())!.Data!;

        using (var deactReq = Authed(HttpMethod.Put, $"/api/manager/templates/food-categories/{cat.Id}", manager.AccessToken, new UpdateFoodCategoryRequest(catCode, "Phase3 Food (Old)", 5, false)))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(deactReq)).StatusCode);
        }

        using (var updateFoodReq = Authed(HttpMethod.Put, $"/api/food-items/{food.Id}", userA.AccessToken, new UpdateFoodItemRequest("Bun Bo Hue Dac Biet", "#e11d48", cat.Id, true)))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(updateFoodReq)).StatusCode);
        }
    }

    [Fact]
    public async Task QA26_Admin_UserLifecycle_CoupleAutoDisconnect_RBAC_Settings_AndAuditExport()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var admin = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p3_adm"), AuthRoles.Admin);
        var manager = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p3_mgr2"), AuthRoles.Manager);
        var target = await RegisterAndVerifyAsync(factory, client, "p3_tgt");
        var partner = await RegisterAndVerifyAsync(factory, client, "p3_prt");

        // RBAC isolation: MANAGER cannot call /api/admin/*
        using (var mgrToAdmin = Authed(HttpMethod.Get, "/api/admin/users", manager.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(mgrToAdmin)).StatusCode);
        }

        await PairUsersAsync(client, target, partner);

        // 1. Lock target -> immediate JWT rejection via SecurityStamp, Couple stays Active & Dashboard shows partner Locked
        using (var lockReq = Authed(HttpMethod.Post, $"/api/admin/users/{target.UserId}/lock", admin.AccessToken, new AdminUserReasonRequest("Abuse investigation")))
        {
            var resp = await client.SendAsync(lockReq);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        using (var lockedCall = Authed(HttpMethod.Get, "/api/me", target.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(lockedCall)).StatusCode);
        }

        using (var partnerDash = Authed(HttpMethod.Get, "/api/dashboard", partner.AccessToken))
        {
            var dash = (await (await client.SendAsync(partnerDash)).Content.ReadFromJsonAsync<ApiResponse<DashboardResponse>>())!.Data!;
            Assert.True(dash.HasActiveCouple);
            Assert.Equal("Locked", dash.Partner?.AccountStatus);
        }

        // 2. Unlock target -> can login again
        using (var unlockReq = Authed(HttpMethod.Post, $"/api/admin/users/{target.UserId}/unlock", admin.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(unlockReq)).StatusCode);
        }

        var relogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(target.Email, "StrongPassword@123!"));
        Assert.Equal(HttpStatusCode.OK, relogin.StatusCode);

        // 3. Soft-delete target -> auto-disconnects active Couple & partner sees HasActiveCouple == false
        using (var delReq = Authed(HttpMethod.Delete, $"/api/admin/users/{target.UserId}", admin.AccessToken, new AdminUserReasonRequest("Confirmed policy violation")))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(delReq)).StatusCode);
        }

        using (var partnerDashAfter = Authed(HttpMethod.Get, "/api/dashboard", partner.AccessToken))
        {
            var dash = (await (await client.SendAsync(partnerDashAfter)).Content.ReadFromJsonAsync<ApiResponse<DashboardResponse>>())!.Data!;
            Assert.False(dash.HasActiveCouple);
        }

        // 4. Custom Role lifecycle + System Role protection
        var customCode = $"AUDITOR_{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";
        using var createRoleReq = Authed(HttpMethod.Post, "/api/admin/roles", admin.AccessToken, new CreateCustomRoleRequest(customCode, "External Auditor", "Read-only logs", [AuthPolicies.CanViewAuditLogs]));
        var createRoleResp = await client.SendAsync(createRoleReq);
        Assert.Equal(HttpStatusCode.Created, createRoleResp.StatusCode);
        var customRole = (await createRoleResp.Content.ReadFromJsonAsync<ApiResponse<AdminRoleItemResponse>>())!.Data!;

        using (var delRoleReq = Authed(HttpMethod.Delete, $"/api/admin/roles/{customRole.Id}", admin.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(delRoleReq)).StatusCode);
        }

        // Verify system ADMIN role cannot be stripped of CanManageRoles
        using var matrixReq = Authed(HttpMethod.Get, "/api/admin/roles", admin.AccessToken);
        var matrix = (await (await client.SendAsync(matrixReq)).Content.ReadFromJsonAsync<ApiResponse<AdminRolesMatrixResponse>>())!.Data!;
        var adminRole = matrix.Roles.Single(r => r.Code == AuthRoles.Admin);
        using (var badPermReq = Authed(HttpMethod.Put, $"/api/admin/roles/{adminRole.Id}/permissions", admin.AccessToken, new UpdateRolePermissionsRequest([AuthPolicies.CanViewAuditLogs])))
        {
            Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(badPermReq)).StatusCode);
        }

        // 5. AppSetting runtime propagation: disable Auth.AuraIdAllowUserRegenerate -> partner cannot regenerate Aura ID
        using (var setOffReq = Authed(HttpMethod.Put, $"/api/admin/settings/{AppSettingKeys.AuthAuraIdAllowUserRegenerate}", admin.AccessToken, new UpdateAppSettingRequest("false")))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(setOffReq)).StatusCode);
        }

        using (var regenReq = Authed(HttpMethod.Post, "/api/me/aura-id/regenerate", partner.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(regenReq)).StatusCode);
        }

        // Restore setting to true
        using (var setOnReq = Authed(HttpMethod.Put, $"/api/admin/settings/{AppSettingKeys.AuthAuraIdAllowUserRegenerate}", admin.AccessToken, new UpdateAppSettingRequest("true")))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(setOnReq)).StatusCode);
        }

        // 6. Audit logs query & CSV export
        using var auditReq = Authed(HttpMethod.Get, "/api/admin/audit-logs?action=Admin.User&pageNumber=1&pageSize=20", admin.AccessToken);
        var auditResp = await client.SendAsync(auditReq);
        Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
        var auditPage = (await auditResp.Content.ReadFromJsonAsync<ApiResponse<PagedResult<AdminAuditLogItemResponse>>>())!.Data!;
        Assert.True(auditPage.TotalItems >= 3);

        using var exportReq = Authed(HttpMethod.Get, "/api/admin/audit-logs/export?format=csv", admin.AccessToken);
        var exportResp = await client.SendAsync(exportReq);
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var csv = await exportResp.Content.ReadAsStringAsync();
        Assert.Contains("Admin.User.Locked", csv);
    }

    [Fact]
    public async Task QA26_Admin_UpdateUserRoles_And_RolePermissions_WithOverlappingItems_Succeeds()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var admin = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p0_adm_roles"), AuthRoles.Admin);
        var target = await RegisterAndVerifyAsync(factory, client, "p0_tgt_roles");

        // 1. PUT /api/admin/users/{id}/roles with overlapping roles: ["USER"] -> ["USER", "MANAGER"] -> ["USER"]
        using (var expandReq = Authed(
            HttpMethod.Put,
            $"/api/admin/users/{target.UserId}/roles",
            admin.AccessToken,
            new AdminUpdateUserRolesRequest([AuthRoles.User, AuthRoles.Manager])))
        {
            var expandResp = await client.SendAsync(expandReq);
            Assert.Equal(HttpStatusCode.OK, expandResp.StatusCode);
            var detail = (await expandResp.Content.ReadFromJsonAsync<ApiResponse<AdminUserDetailResponse>>())!.Data!;
            Assert.Equal(2, detail.Roles.Count);
            Assert.Contains(AuthRoles.User, detail.Roles);
            Assert.Contains(AuthRoles.Manager, detail.Roles);
        }

        using (var shrinkReq = Authed(
            HttpMethod.Put,
            $"/api/admin/users/{target.UserId}/roles",
            admin.AccessToken,
            new AdminUpdateUserRolesRequest([AuthRoles.User])))
        {
            var shrinkResp = await client.SendAsync(shrinkReq);
            Assert.Equal(HttpStatusCode.OK, shrinkResp.StatusCode);
            var detail = (await shrinkResp.Content.ReadFromJsonAsync<ApiResponse<AdminUserDetailResponse>>())!.Data!;
            Assert.Single(detail.Roles);
            Assert.Contains(AuthRoles.User, detail.Roles);
        }

        // 2. PUT /api/admin/roles/{id}/permissions on MANAGER & ADMIN keeping existing permissions + adding/removing
        using var matrixReq = Authed(HttpMethod.Get, "/api/admin/roles", admin.AccessToken);
        var matrixResp = await client.SendAsync(matrixReq);
        Assert.Equal(HttpStatusCode.OK, matrixResp.StatusCode);
        var matrix = (await matrixResp.Content.ReadFromJsonAsync<ApiResponse<AdminRolesMatrixResponse>>())!.Data!;

        var managerRole = matrix.Roles.Single(r => r.Code == AuthRoles.Manager);
        var originalManagerPerms = managerRole.PermissionCodes.ToArray();
        var permToAddToManager = matrix.Permissions
            .Select(p => p.Code)
            .First(code => !originalManagerPerms.Contains(code, StringComparer.OrdinalIgnoreCase));

        using (var addMgrPermReq = Authed(
            HttpMethod.Put,
            $"/api/admin/roles/{managerRole.Id}/permissions",
            admin.AccessToken,
            new UpdateRolePermissionsRequest([.. originalManagerPerms, permToAddToManager])))
        {
            var addMgrPermResp = await client.SendAsync(addMgrPermReq);
            Assert.Equal(HttpStatusCode.OK, addMgrPermResp.StatusCode);
            var updatedMgr = (await addMgrPermResp.Content.ReadFromJsonAsync<ApiResponse<AdminRoleItemResponse>>())!.Data!;
            Assert.Contains(permToAddToManager, updatedMgr.PermissionCodes);
            foreach (var existing in originalManagerPerms)
            {
                Assert.Contains(existing, updatedMgr.PermissionCodes);
            }
        }

        using (var restoreMgrPermReq = Authed(
            HttpMethod.Put,
            $"/api/admin/roles/{managerRole.Id}/permissions",
            admin.AccessToken,
            new UpdateRolePermissionsRequest(originalManagerPerms)))
        {
            var restoreMgrPermResp = await client.SendAsync(restoreMgrPermReq);
            Assert.Equal(HttpStatusCode.OK, restoreMgrPermResp.StatusCode);
            var restoredMgr = (await restoreMgrPermResp.Content.ReadFromJsonAsync<ApiResponse<AdminRoleItemResponse>>())!.Data!;
            Assert.DoesNotContain(permToAddToManager, restoredMgr.PermissionCodes);
            Assert.Equal(originalManagerPerms.OrderBy(x => x), restoredMgr.PermissionCodes.OrderBy(x => x));
        }

        var adminRole = matrix.Roles.Single(r => r.Code == AuthRoles.Admin);
        var originalAdminPerms = adminRole.PermissionCodes.ToArray();
        var nonRequiredAdminPerm = originalAdminPerms.First(code =>
            string.Equals(code, AuthPolicies.CanViewAuditLogs, StringComparison.OrdinalIgnoreCase));
        var reducedAdminPerms = originalAdminPerms
            .Where(code => !string.Equals(code, nonRequiredAdminPerm, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        using (var removeAdmPermReq = Authed(
            HttpMethod.Put,
            $"/api/admin/roles/{adminRole.Id}/permissions",
            admin.AccessToken,
            new UpdateRolePermissionsRequest(reducedAdminPerms)))
        {
            var removeAdmPermResp = await client.SendAsync(removeAdmPermReq);
            Assert.Equal(HttpStatusCode.OK, removeAdmPermResp.StatusCode);
            var updatedAdm = (await removeAdmPermResp.Content.ReadFromJsonAsync<ApiResponse<AdminRoleItemResponse>>())!.Data!;
            Assert.DoesNotContain(nonRequiredAdminPerm, updatedAdm.PermissionCodes);
            Assert.Contains(AuthPolicies.CanManageUsers, updatedAdm.PermissionCodes);
            Assert.Contains(AuthPolicies.CanManageRoles, updatedAdm.PermissionCodes);
        }

        // Actor's own permissions were reduced, so the pre-reduction JWT is immediately rejected (401).
        using (var staleTokenReq = Authed(HttpMethod.Get, "/api/admin/roles", admin.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(staleTokenReq)).StatusCode);
        }

        var reloginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(admin.Email, "StrongPassword@123!"));
        Assert.Equal(HttpStatusCode.OK, reloginResp.StatusCode);
        var refreshedAdminAuth = (await reloginResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        using (var restoreAdmPermReq = Authed(
            HttpMethod.Put,
            $"/api/admin/roles/{adminRole.Id}/permissions",
            refreshedAdminAuth.AccessToken,
            new UpdateRolePermissionsRequest(originalAdminPerms)))
        {
            var restoreAdmPermResp = await client.SendAsync(restoreAdmPermReq);
            Assert.Equal(HttpStatusCode.OK, restoreAdmPermResp.StatusCode);
            var restoredAdm = (await restoreAdmPermResp.Content.ReadFromJsonAsync<ApiResponse<AdminRoleItemResponse>>())!.Data!;
            Assert.Contains(nonRequiredAdminPerm, restoredAdm.PermissionCodes);
            Assert.Equal(originalAdminPerms.OrderBy(x => x), restoredAdm.PermissionCodes.OrderBy(x => x));
        }
    }

    [Fact]
    public async Task QA26_Admin_UpdateSettings_InvalidInt32Values_Returns400ValidationError()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var admin = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p0_adm_cfg"), AuthRoles.Admin);

        string[] keys = [AppSettingKeys.InvitationExpiryDays, AppSettingKeys.FileMaxUploadSizeMb];
        string[] invalidValues = ["abc", "-5", "999999"];

        foreach (var key in keys)
        {
            foreach (var invalidValue in invalidValues)
            {
                using var req = Authed(
                    HttpMethod.Put,
                    $"/api/admin/settings/{key}",
                    admin.AccessToken,
                    new UpdateAppSettingRequest(invalidValue));

                var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

                var payload = await resp.Content.ReadFromJsonAsync<ApiResponse<AdminAppSettingResponse>>();
                Assert.NotNull(payload);
                Assert.False(payload!.IsSuccess);
                Assert.Contains(payload.Errors, e => e.Code == ErrorCodes.AdminSettingInvalidValue);
            }
        }
    }

    [Fact]
    public async Task QA25_UserReport_TargetTypeUser_BolaBlocksUnrelatedUser_AndAllowsPartnerAndInvitation()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var reporter = await RegisterAndVerifyAsync(factory, client, "p1_rep");
        var partner = await RegisterAndVerifyAsync(factory, client, "p1_prt");
        var inviter = await RegisterAndVerifyAsync(factory, client, "p1_inv");
        var outsider = await RegisterAndVerifyAsync(factory, client, "p1_out");

        // Send & reject invitation between inviter and reporter
        using (var sendInv = Authed(
            HttpMethod.Post,
            "/api/couple-invitations",
            inviter.AccessToken,
            new SendCoupleInvitationRequest(reporter.AuraId, "Hi")))
        {
            var invResp = await client.SendAsync(sendInv);
            Assert.Equal(HttpStatusCode.Created, invResp.StatusCode);
            var inv = (await invResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

            using var rejectInv = Authed(HttpMethod.Post, $"/api/couple-invitations/{inv.Id}/reject", reporter.AccessToken);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(rejectInv)).StatusCode);
        }

        await PairUsersAsync(client, reporter, partner);

        // Unrelated outsider cannot be reported (blocks user GUID enumeration)
        using (var outsiderReq = Authed(HttpMethod.Post, "/api/reports", reporter.AccessToken, new CreateReportRequest("User", outsider.UserId, "HARASSMENT", "Unrelated")))
        {
            var resp = await client.SendAsync(outsiderReq);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        // Invitation counterparty can be reported -> 201, duplicate open -> 409
        using (var invReportReq = Authed(HttpMethod.Post, "/api/reports", reporter.AccessToken, new CreateReportRequest("User", inviter.UserId, "SPAM", "Unwanted invitation")))
        {
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(invReportReq)).StatusCode);
        }

        using (var invDupReq = Authed(HttpMethod.Post, "/api/reports", reporter.AccessToken, new CreateReportRequest("User", inviter.UserId, "SPAM", "Duplicate")))
        {
            Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(invDupReq)).StatusCode);
        }

        // Couple partner can be reported -> 201
        using (var partnerReportReq = Authed(HttpMethod.Post, "/api/reports", reporter.AccessToken, new CreateReportRequest("User", partner.UserId, "HARASSMENT", "Partner report")))
        {
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(partnerReportReq)).StatusCode);
        }
    }

    [Fact]
    public async Task QA25_ManagerContent_And_AdminRoles_ConcurrentDuplicateCreate_Returns409Not500()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var admin = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p1_adm_dup"), AuthRoles.Admin);
        var manager = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p1_mgr_dup"), AuthRoles.Manager);

        var roleCode = $"CONC_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var roleTasks = Enumerable.Range(0, 4).Select(async _ =>
        {
            using var req = Authed(HttpMethod.Post, "/api/admin/roles", admin.AccessToken, new CreateCustomRoleRequest(roleCode, "Concurrent Role", null, []));
            return (await client.SendAsync(req)).StatusCode;
        });
        var roleStatuses = await Task.WhenAll(roleTasks);
        Assert.Equal(1, roleStatuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(3, roleStatuses.Count(s => s == HttpStatusCode.Conflict));

        var catCode = $"CAT_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var catTasks = Enumerable.Range(0, 4).Select(async _ =>
        {
            using var req = Authed(HttpMethod.Post, "/api/manager/templates/food-categories", manager.AccessToken, new CreateFoodCategoryRequest(catCode, "Concurrent Cat", 1, true));
            return (await client.SendAsync(req)).StatusCode;
        });
        var catStatuses = await Task.WhenAll(catTasks);
        Assert.Equal(1, catStatuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(3, catStatuses.Count(s => s == HttpStatusCode.Conflict));

        var msCode = $"MS_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var msTasks = Enumerable.Range(0, 4).Select(async _ =>
        {
            using var req = Authed(HttpMethod.Post, "/api/manager/templates/milestones", manager.AccessToken, new CreateMilestoneTemplateRequest(msCode, "Concurrent MS", 123, null, true));
            return (await client.SendAsync(req)).StatusCode;
        });
        var msStatuses = await Task.WhenAll(msTasks);
        Assert.Equal(1, msStatuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(3, msStatuses.Count(s => s == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task QA26_Admin_ConcurrentLastAdminLockAndRoleUpdate_SerializedByAppLock()
    {
        var isolatedFixture = new SqlServerDatabaseFixture();
        await isolatedFixture.InitializeAsync();
        try
        {
            isolatedFixture.AssertAvailable();
            using var factory = new CustomWebApplicationFactory(isolatedFixture);
            using var client = factory.CreateClient();

            var adminA = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p1_adm_a"), AuthRoles.Admin);
            var adminB = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p1_adm_b"), AuthRoles.Admin);

            // adminA tries to lock adminB while adminB concurrently tries to remove ADMIN role from adminA.
            // sp_getapplock ('AdminGovernance') must serialize them so exactly one succeeds and the last active admin is protected (409).
            var lockTask = Task.Run(async () =>
            {
                using var req = Authed(HttpMethod.Post, $"/api/admin/users/{adminB.UserId}/lock", adminA.AccessToken, new AdminUserReasonRequest("Concurrent lock test"));
                return (await client.SendAsync(req)).StatusCode;
            });

            var demoteTask = Task.Run(async () =>
            {
                using var req = Authed(HttpMethod.Put, $"/api/admin/users/{adminA.UserId}/roles", adminB.AccessToken, new AdminUpdateUserRolesRequest([AuthRoles.User]));
                return (await client.SendAsync(req)).StatusCode;
            });

            var results = await Task.WhenAll(lockTask, demoteTask);
            Assert.Equal(1, results.Count(s => s == HttpStatusCode.OK));
            Assert.Equal(1, results.Count(s => s == HttpStatusCode.Conflict));
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task QA26_Admin_UpdateRolePermissions_ConcurrentUpdates_SerializedWithout500()
    {
        _fixture.AssertAvailable();
        using var factory = new CustomWebApplicationFactory(_fixture);
        using var client = factory.CreateClient();

        var admin = await PromoteAndReloginAsync(factory, client, await RegisterAndVerifyAsync(factory, client, "p1_adm_perm_race"), AuthRoles.Admin);
        var roleCode = $"RACE_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        using var createReq = Authed(
            HttpMethod.Post,
            "/api/admin/roles",
            admin.AccessToken,
            new CreateCustomRoleRequest(roleCode, "Race Test Role", null, [AuthPolicies.CanViewAuditLogs]));
        var createResp = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var role = (await createResp.Content.ReadFromJsonAsync<ApiResponse<AdminRoleItemResponse>>())!.Data!;

        var permissionSets = new[]
        {
            new[] { AuthPolicies.CanViewAuditLogs, AuthPolicies.CanManageSystemSettings },
            new[] { AuthPolicies.CanViewAuditLogs, AuthPolicies.CanManageSupportTickets },
            new[] { AuthPolicies.CanManageSystemSettings, AuthPolicies.CanManageSupportTickets },
            new[] { AuthPolicies.CanViewAuditLogs }
        };

        var tasks = permissionSets.Select(async perms =>
        {
            using var req = Authed(
                HttpMethod.Put,
                $"/api/admin/roles/{role.Id}/permissions",
                admin.AccessToken,
                new UpdateRolePermissionsRequest(perms));
            return (await client.SendAsync(req)).StatusCode;
        });

        var statuses = await Task.WhenAll(tasks);
        Assert.All(statuses, status => Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Conflict, $"Unexpected status: {status}"));
        Assert.Contains(HttpStatusCode.OK, statuses);
    }
}
