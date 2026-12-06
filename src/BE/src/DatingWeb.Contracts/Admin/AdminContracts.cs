using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.Admin;

public sealed record AdminOverviewResponse(
    int TotalUsersCount,
    int ActiveUsersCount,
    int LockedUsersCount,
    int DeletedUsersCount,
    int ActiveCouplesCount,
    int PendingAdminDisconnectionsCount,
    int OpenReportsCount,
    int OpenSupportTicketsCount,
    int RolesCount,
    int AuditLogsLast24HoursCount);

public sealed class AdminUserQuery : PagedQuery
{
    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? RoleCode { get; set; }
    public bool? HasActiveCouple { get; set; }
}

public sealed record AdminUserSummaryResponse(
    Guid Id,
    string Email,
    string UserName,
    string DisplayName,
    string AuraId,
    string Status,
    bool EmailConfirmed,
    IReadOnlyList<string> Roles,
    bool HasActiveCouple,
    Guid? ActiveCoupleId,
    DateTime? LastLoginAt,
    DateTime CreatedAt);

public sealed record AdminUserDetailResponse(
    Guid Id,
    string Email,
    string UserName,
    string DisplayName,
    string? Bio,
    string? PhoneNumber,
    string AuraId,
    string Status,
    bool EmailConfirmed,
    string? LockReason,
    DateTime? LockedAt,
    Guid? LockedByUserId,
    string? LockedByName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    int ActiveRefreshTokenCount,
    bool HasActiveCouple,
    Guid? ActiveCoupleId,
    string? ActiveCoupleDisplayName,
    Guid? PartnerUserId,
    string? PartnerDisplayName,
    string? PartnerEmail,
    int ReportsFiledCount,
    int SupportTicketsCount,
    DateTime? LastLoginAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? DeletedAt);

public sealed record AdminUserReasonRequest(string Reason);

public sealed record AdminUpdateUserRolesRequest(IReadOnlyList<string> RoleCodes);

public sealed record AdminForceLogoutResponse(Guid UserId, int RevokedRefreshTokensCount);

public sealed record AdminForceRegenerateAuraIdResponse(Guid UserId, string OldAuraId, string NewAuraId);

public sealed class AdminDisconnectionQuery : PagedQuery
{
    public string? Status { get; set; }
    public string? Search { get; set; }
}

public sealed record AdminDisconnectionRequestItemResponse(
    Guid Id,
    Guid CoupleId,
    string? CoupleDisplayName,
    Guid RequestedByUserId,
    string RequestedByDisplayName,
    string RequestedByEmail,
    string RequestReason,
    Guid? PartnerUserId,
    string? PartnerDisplayName,
    string? PartnerEmail,
    Guid? RespondedByUserId,
    string? PartnerReason,
    Guid? AdminReviewedByUserId,
    string? AdminReviewedByName,
    string? AdminDecisionReason,
    string Status,
    DateTime CreatedAt,
    DateTime? RespondedAt,
    DateTime? AdminReviewedAt,
    DateTime? PartnerDeadlineAt,
    DateTime? ExpiresAt);

public sealed record PermissionCatalogItemResponse(
    Guid Id,
    string Code,
    string Name,
    string GroupName,
    string? Description);

public sealed record AdminRoleItemResponse(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    bool IsSystemRole,
    int AssignedUserCount,
    IReadOnlyList<string> PermissionCodes,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record AdminRolesMatrixResponse(
    IReadOnlyList<AdminRoleItemResponse> Roles,
    IReadOnlyList<PermissionCatalogItemResponse> Permissions);

public sealed record CreateCustomRoleRequest(
    string Code,
    string Name,
    string? Description,
    IReadOnlyList<string> PermissionCodes);

public sealed record UpdateRolePermissionsRequest(
    IReadOnlyList<string> PermissionCodes,
    string? Name = null,
    string? Description = null);

public sealed record AdminAppSettingResponse(
    Guid Id,
    string Key,
    string Value,
    string ValueType,
    string GroupName,
    string? Description,
    bool IsSensitive,
    DateTime? UpdatedAt,
    Guid? UpdatedByUserId,
    string? UpdatedByName);

public sealed record UpdateAppSettingRequest(
    string Value,
    string? Description = null);

public sealed class AdminAuditLogQuery : PagedQuery
{
    public Guid? ActorUserId { get; set; }
    public string? Action { get; set; }
    public string? EntityName { get; set; }
    public Guid? EntityId { get; set; }
    public Guid? CorrelationId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public string? Search { get; set; }
}

public sealed record AdminAuditLogItemResponse(
    Guid Id,
    Guid? ActorUserId,
    string? ActorDisplayName,
    string? ActorEmail,
    string Action,
    string EntityName,
    Guid? EntityId,
    string? OldValueJson,
    string? NewValueJson,
    Guid? EventId,
    Guid? CorrelationId,
    string? RequestPath,
    string? HttpMethod,
    string? IpAddress,
    string? UserAgent,
    DateTime CreatedAt);

public sealed record AdminAuditLogExportResult(
    byte[] Content,
    string ContentType,
    string FileName);
