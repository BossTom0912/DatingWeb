using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;

namespace DatingWeb.Application.Admin;

public interface IAdminService
{
    Task<ApplicationResult<AdminOverviewResponse>> GetOverviewAsync(CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<AdminUserSummaryResponse>>> ListUsersAsync(
        AdminUserQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminUserDetailResponse>> GetUserDetailAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminUserDetailResponse>> LockUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        AdminUserReasonRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminUserDetailResponse>> UnlockUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminForceLogoutResponse>> ForceLogoutUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminUserDetailResponse>> SoftDeleteUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        AdminUserReasonRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminForceRegenerateAuraIdResponse>> ForceRegenerateAuraIdAsync(
        Guid adminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminUserDetailResponse>> UpdateUserRolesAsync(
        Guid adminUserId,
        Guid targetUserId,
        AdminUpdateUserRolesRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<AdminDisconnectionRequestItemResponse>>> ListDisconnectionRequestsAsync(
        AdminDisconnectionQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminRolesMatrixResponse>> GetRolesMatrixAsync(
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminRoleItemResponse>> CreateCustomRoleAsync(
        Guid adminUserId,
        CreateCustomRoleRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminRoleItemResponse>> UpdateRolePermissionsAsync(
        Guid adminUserId,
        Guid roleId,
        UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<bool>> DeleteCustomRoleAsync(
        Guid adminUserId,
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<IReadOnlyList<AdminAppSettingResponse>>> ListSettingsAsync(
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminAppSettingResponse>> UpdateSettingAsync(
        Guid adminUserId,
        string key,
        UpdateAppSettingRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<AdminAuditLogItemResponse>>> ListAuditLogsAsync(
        AdminAuditLogQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AdminAuditLogExportResult>> ExportAuditLogsAsync(
        Guid adminUserId,
        AdminAuditLogQuery query,
        string format,
        CancellationToken cancellationToken = default);
}
