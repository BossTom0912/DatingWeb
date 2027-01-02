using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DatingWeb.Infrastructure.Admin;

public sealed class AdminService : IAdminService
{
    private const byte GovernanceNotificationType = 12;
    private const string MaskedSensitiveValue = "********";
    private const int MaxExportRows = 5000;

    private static readonly Dictionary<string, (int Min, int Max)> IntSettingRanges = new(StringComparer.OrdinalIgnoreCase)
    {
        [AppSettingKeys.InvitationExpiryDays] = (1, 30),
        [AppSettingKeys.MemoryMaxImagesPerMemory] = (1, 50),
        [AppSettingKeys.FileMaxUploadSizeMb] = (1, 50),
        [AppSettingKeys.AuthRefreshTokenDays] = (1, 365),
        [AppSettingKeys.CoupleDisconnectionPartnerResponseHours] = (1, 720),
        [AppSettingKeys.CoupleDisconnectionRequestExpiryDays] = (1, 90),
        [AppSettingKeys.CoupleDisconnectionAdminRejectCooldownDays] = (1, 30),
        [AppSettingKeys.DashboardUpcomingMilestoneWindowDays] = (1, 365),
        [AppSettingKeys.DashboardMaxUpcomingMilestones] = (1, 50)
    };

    private static readonly string[] RequiredAdminPermissions =
    [
        AuthPolicies.CanManageUsers,
        AuthPolicies.CanManageRoles
    ];

    private readonly DatingWebDbContext _dbContext;
    private readonly PagingOptions _pagingOptions;
    private readonly TimeProvider _timeProvider;
    private readonly IAuditWriter _auditWriter;
    private readonly INotificationWriter _notificationWriter;
    private readonly IUserSessionSecurityValidator _sessionSecurityValidator;
    private readonly IAuraIdGenerator _auraIdGenerator;
    private readonly IAppSettingReader _appSettingReader;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly IDbExceptionMapper _dbExceptionMapper;

    public AdminService(
        DatingWebDbContext dbContext,
        PagingOptions pagingOptions,
        TimeProvider timeProvider,
        IAuditWriter auditWriter,
        INotificationWriter notificationWriter,
        IUserSessionSecurityValidator sessionSecurityValidator,
        IAuraIdGenerator auraIdGenerator,
        IAppSettingReader appSettingReader,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        ITransactionLockHelper? transactionLockHelper = null,
        IDbExceptionMapper? dbExceptionMapper = null)
    {
        _dbContext = dbContext;
        _pagingOptions = pagingOptions;
        _timeProvider = timeProvider;
        _auditWriter = auditWriter;
        _notificationWriter = notificationWriter;
        _sessionSecurityValidator = sessionSecurityValidator;
        _auraIdGenerator = auraIdGenerator;
        _appSettingReader = appSettingReader;
        _realtimeNotifier = realtimeNotifier;
        _transactionLockHelper = transactionLockHelper ?? new TransactionLockHelper(dbContext);
        _dbExceptionMapper = dbExceptionMapper ?? new DbExceptionMapper();
    }

    public async Task<ApplicationResult<AdminOverviewResponse>> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var last24h = now.AddHours(-24);

        var totalUsers = await _dbContext.Users.AsNoTracking().CountAsync(cancellationToken);
        var activeUsers = await _dbContext.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.Status == UserStatus.Active, cancellationToken);
        var lockedUsers = await _dbContext.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.Status == UserStatus.Locked, cancellationToken);
        var deletedUsers = await _dbContext.Users.AsNoTracking().CountAsync(u => u.IsDeleted || u.Status == UserStatus.Deleted, cancellationToken);
        var activeCouples = await _dbContext.Couples.AsNoTracking().CountAsync(c => !c.IsDeleted && c.Status == CoupleStatus.Active, cancellationToken);
        var pendingAdminDisc = await _dbContext.CoupleDisconnectionRequests.AsNoTracking().CountAsync(r => r.Status == CoupleDisconnectionRequestStatus.PendingAdminReview, cancellationToken);
        var openReports = await _dbContext.Reports.AsNoTracking().CountAsync(r => r.Status == ReportStatus.Pending || r.Status == ReportStatus.Reviewing, cancellationToken);
        var openTickets = await _dbContext.SupportTickets.AsNoTracking().CountAsync(t => t.Status == SupportTicketStatus.Open || t.Status == SupportTicketStatus.InProgress, cancellationToken);
        var rolesCount = await _dbContext.Roles.AsNoTracking().CountAsync(cancellationToken);
        var auditLast24h = await _dbContext.AuditLogs.AsNoTracking().CountAsync(a => a.CreatedAt >= last24h, cancellationToken);

        return ApplicationResult<AdminOverviewResponse>.Success(
            new AdminOverviewResponse(
                totalUsers,
                activeUsers,
                lockedUsers,
                deletedUsers,
                activeCouples,
                pendingAdminDisc,
                openReports,
                openTickets,
                rolesCount,
                auditLast24h));
    }

    public async Task<ApplicationResult<PagedResult<AdminUserSummaryResponse>>> ListUsersAsync(
        AdminUserQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<AdminUserSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        UserStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!Enum.TryParse<UserStatus>(query.Status.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return ApplicationResult<PagedResult<AdminUserSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Status must be Active, Locked, or Deleted.",
                    "status");
            }
            statusFilter = parsed;
        }

        var baseQuery = _dbContext.Users.AsNoTracking().AsQueryable();

        if (statusFilter.HasValue)
        {
            if (statusFilter.Value == UserStatus.Deleted)
            {
                baseQuery = baseQuery.Where(u => u.IsDeleted || u.Status == UserStatus.Deleted);
            }
            else
            {
                baseQuery = baseQuery.Where(u => !u.IsDeleted && u.Status == statusFilter.Value);
            }
        }

        if (!string.IsNullOrWhiteSpace(query.RoleCode))
        {
            var roleCode = query.RoleCode.Trim().ToUpperInvariant();
            var userIdsInRole =
                from ur in _dbContext.UserRoles.AsNoTracking()
                join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where r.Code.ToUpper() == roleCode
                select ur.UserId;
            baseQuery = baseQuery.Where(u => userIdsInRole.Contains(u.Id));
        }

        if (query.HasActiveCouple.HasValue)
        {
            var usersWithActiveCouple =
                from cm in _dbContext.CoupleMembers.AsNoTracking()
                join c in _dbContext.Couples.AsNoTracking() on cm.CoupleId equals c.Id
                where cm.Status == CoupleMemberStatus.Active && c.Status == CoupleStatus.Active && !c.IsDeleted
                select cm.UserId;

            baseQuery = query.HasActiveCouple.Value
                ? baseQuery.Where(u => usersWithActiveCouple.Contains(u.Id))
                : baseQuery.Where(u => !usersWithActiveCouple.Contains(u.Id));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var profileMatches = _dbContext.UserProfiles
                .AsNoTracking()
                .Where(p => p.DisplayName.Contains(term) || p.AuraId.Contains(term))
                .Select(p => p.UserId);

            baseQuery = baseQuery.Where(u =>
                u.Email.Contains(term)
                || u.UserName.Contains(term)
                || profileMatches.Contains(u.Id));
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var users = await baseQuery
            .OrderByDescending(u => u.CreatedAt)
            .ThenByDescending(u => u.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        if (users.Count == 0)
        {
            return ApplicationResult<PagedResult<AdminUserSummaryResponse>>.Success(
                PagedResult<AdminUserSummaryResponse>.Create(Array.Empty<AdminUserSummaryResponse>(), query.PageNumber, query.PageSize, totalItems));
        }

        var userIds = users.Select(u => u.Id).ToArray();

        var profiles = await _dbContext.UserProfiles
            .AsNoTracking()
            .Where(p => userIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, cancellationToken);

        var rolesByUser = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where userIds.Contains(ur.UserId)
            orderby r.Code
            select new { ur.UserId, r.Code })
            .ToListAsync(cancellationToken);

        var roleLookup = rolesByUser
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, IReadOnlyList<string> (g) => g.Select(x => x.Code).ToArray());

        var activeCouplesByUser = await (
            from cm in _dbContext.CoupleMembers.AsNoTracking()
            join c in _dbContext.Couples.AsNoTracking() on cm.CoupleId equals c.Id
            where userIds.Contains(cm.UserId)
                && cm.Status == CoupleMemberStatus.Active
                && c.Status == CoupleStatus.Active
                && !c.IsDeleted
            select new { cm.UserId, CoupleId = c.Id })
            .ToListAsync(cancellationToken);

        var coupleLookup = activeCouplesByUser
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.First().CoupleId);

        var items = users.Select(u =>
        {
            profiles.TryGetValue(u.Id, out var profile);
            roleLookup.TryGetValue(u.Id, out var roles);
            var hasCouple = coupleLookup.TryGetValue(u.Id, out var activeCoupleId);
            var effectiveStatus = u.IsDeleted ? UserStatus.Deleted.ToString() : u.Status.ToString();

            return new AdminUserSummaryResponse(
                u.Id,
                u.Email,
                u.UserName,
                profile?.DisplayName ?? u.UserName,
                profile?.AuraId ?? string.Empty,
                effectiveStatus,
                u.EmailConfirmed,
                roles ?? Array.Empty<string>(),
                hasCouple,
                hasCouple ? activeCoupleId : null,
                UtcDateTimeHelper.NormalizeUtc(u.LastLoginAt),
                UtcDateTimeHelper.NormalizeUtc(u.CreatedAt));
        }).ToArray();

        return ApplicationResult<PagedResult<AdminUserSummaryResponse>>.Success(
            PagedResult<AdminUserSummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<AdminUserDetailResponse>> GetUserDetailAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        var detail = await BuildUserDetailAsync(user, cancellationToken);
        return ApplicationResult<AdminUserDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<AdminUserDetailResponse>> LockUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        AdminUserReasonRequest request,
        CancellationToken cancellationToken = default)
    {
        if (targetUserId == adminUserId)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AdminSelfActionBlocked,
                "Administrators cannot lock their own account.");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length < 5 || reason.Length > 500)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "Lock reason must be between 5 and 500 characters.",
                "reason");
        }

        User? user;
        await using var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        try
        {
            await AcquireAdminGovernanceLockAsync(cancellationToken);

            user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, cancellationToken);
            if (user is null)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.UserNotFound,
                    "User was not found.");
            }

            if (user.IsDeleted || user.Status == UserStatus.Deleted)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserInvalidStatus,
                    "Cannot lock a deleted user account.");
            }

            if (await IsLastActiveAdminAsync(targetUserId, cancellationToken))
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.AdminLastAdminProtected,
                    "Cannot lock the last active system administrator.");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var oldStatus = user.Status.ToString();
            user.Lock(reason, adminUserId, now);

            var revokedCount = await RevokeAllRefreshTokensAsync(targetUserId, now, cancellationToken);
            var cancelledInvites = await CancelPendingInvitationsAsync(targetUserId, now, cancellationToken);

            _auditWriter.Stage(
                adminUserId,
                "Admin.User.Locked",
                "User",
                user.Id,
                JsonSerializer.Serialize(new { Status = oldStatus }),
                JsonSerializer.Serialize(new
                {
                    Status = user.Status.ToString(),
                    Reason = reason,
                    RevokedRefreshTokens = revokedCount,
                    CancelledPendingInvitations = cancelledInvites
                }),
                eventId: Guid.NewGuid());

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            await RollbackTransactionAsync(transaction);
            throw;
        }

        _sessionSecurityValidator.InvalidateUser(targetUserId);
        await _realtimeNotifier.NotifyEventsAsync(
            [targetUserId],
            [RealtimeCoupleEvents.SessionRevoked],
            new { reason = "AccountLocked" },
            CancellationToken.None);

        var detail = await BuildUserDetailAsync(user, cancellationToken);
        return ApplicationResult<AdminUserDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<AdminUserDetailResponse>> UnlockUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, cancellationToken);
        if (user is null)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        if (user.IsDeleted || user.Status == UserStatus.Deleted)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.UserInvalidStatus,
                "Cannot unlock a deleted user account.");
        }

        var oldStatus = user.Status.ToString();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        user.Unlock(now);

        _auditWriter.Stage(
            adminUserId,
            "Admin.User.Unlocked",
            "User",
            user.Id,
            JsonSerializer.Serialize(new { Status = oldStatus }),
            JsonSerializer.Serialize(new { Status = user.Status.ToString() }),
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);
        _sessionSecurityValidator.InvalidateUser(targetUserId);

        var detail = await BuildUserDetailAsync(user, cancellationToken);
        return ApplicationResult<AdminUserDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<AdminForceLogoutResponse>> ForceLogoutUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == targetUserId && !u.IsDeleted, cancellationToken);
        if (user is null)
        {
            return ApplicationResult<AdminForceLogoutResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        user.RotateSecurityStamp(now);
        var revokedCount = await RevokeAllRefreshTokensAsync(targetUserId, now, cancellationToken);

        _auditWriter.Stage(
            adminUserId,
            "Admin.User.ForceLoggedOut",
            "User",
            user.Id,
            null,
            JsonSerializer.Serialize(new { RevokedRefreshTokens = revokedCount }),
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);

        _sessionSecurityValidator.InvalidateUser(targetUserId);
        await _realtimeNotifier.NotifyEventsAsync(
            [targetUserId],
            [RealtimeCoupleEvents.SessionRevoked],
            new { reason = "AdminForceLogout" },
            CancellationToken.None);

        return ApplicationResult<AdminForceLogoutResponse>.Success(
            new AdminForceLogoutResponse(targetUserId, revokedCount));
    }

    public async Task<ApplicationResult<AdminUserDetailResponse>> SoftDeleteUserAsync(
        Guid adminUserId,
        Guid targetUserId,
        AdminUserReasonRequest request,
        CancellationToken cancellationToken = default)
    {
        if (targetUserId == adminUserId)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AdminSelfActionBlocked,
                "Administrators cannot delete their own account.");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length < 5 || reason.Length > 500)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "Delete reason must be between 5 and 500 characters.",
                "reason");
        }

        Guid? disconnectedCoupleId = null;
        Guid? partnerUserId = null;
        User? user;

        await using var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        try
        {
            await AcquireAdminGovernanceLockAsync(cancellationToken);

            user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, cancellationToken);
            if (user is null)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.UserNotFound,
                    "User was not found.");
            }

            if (user.IsDeleted || user.Status == UserStatus.Deleted)
            {
                await RollbackTransactionAsync(transaction);
                var alreadyDeleted = await BuildUserDetailAsync(user, cancellationToken);
                return ApplicationResult<AdminUserDetailResponse>.Success(alreadyDeleted);
            }

            if (await IsLastActiveAdminAsync(targetUserId, cancellationToken))
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.AdminLastAdminProtected,
                    "Cannot delete the last active system administrator.");
            }

            // Look up active couple minimally (AsNoTracking) before locking app.Couples, then re-read under lock.
            var activeCoupleId = await (
                from cm in _dbContext.CoupleMembers.AsNoTracking()
                join c in _dbContext.Couples.AsNoTracking() on cm.CoupleId equals c.Id
                where cm.UserId == targetUserId
                    && cm.Status == CoupleMemberStatus.Active
                    && c.Status == CoupleStatus.Active
                    && !c.IsDeleted
                select (Guid?)c.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (activeCoupleId.HasValue)
            {
                await _transactionLockHelper.AcquireCoupleLockAsync(activeCoupleId.Value, cancellationToken);
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var oldStatus = user.Status.ToString();
            var eventId = Guid.NewGuid();

            user.SoftDeleteByAdmin(reason, adminUserId, now);
            var revokedCount = await RevokeAllRefreshTokensAsync(targetUserId, now, cancellationToken);
            var cancelledInvites = await CancelPendingInvitationsAsync(targetUserId, now, cancellationToken);

            // If target user belongs to an Active Couple, atomically disconnect the couple and notify the partner.
            if (activeCoupleId.HasValue)
            {
                var couple = await _dbContext.Couples
                    .FirstOrDefaultAsync(
                        c => c.Id == activeCoupleId.Value && c.Status == CoupleStatus.Active && !c.IsDeleted,
                        cancellationToken);

                if (couple is not null)
                {
                    disconnectedCoupleId = couple.Id;
                    couple.Disconnect(now);

                    var allMembers = await _dbContext.CoupleMembers
                        .Where(m => m.CoupleId == couple.Id && m.Status == CoupleMemberStatus.Active)
                        .ToListAsync(cancellationToken);

                    foreach (var m in allMembers)
                    {
                        m.Leave(now);
                        if (m.UserId != targetUserId)
                        {
                            partnerUserId = m.UserId;
                        }
                    }

                    var pendingHeroSyncs = await _dbContext.CoupleHeroSyncRequests
                        .Where(sr => sr.CoupleId == couple.Id && sr.Status == CoupleHeroSyncRequestStatus.Pending)
                        .ToListAsync(cancellationToken);
                    foreach (var sr in pendingHeroSyncs)
                    {
                        sr.Supersede(now);
                    }

                    var pendingDisconnections = await _dbContext.CoupleDisconnectionRequests
                        .Where(dr => dr.CoupleId == couple.Id
                            && (dr.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                                || dr.Status == CoupleDisconnectionRequestStatus.PendingAdminReview))
                        .ToListAsync(cancellationToken);
                    foreach (var dr in pendingDisconnections)
                    {
                        dr.Expire(now);
                    }

                    if (partnerUserId.HasValue)
                    {
                        _notificationWriter.StageSingle(
                            partnerUserId.Value,
                            GovernanceNotificationType,
                            "Kết nối cặp đôi đã kết thúc",
                            "Tài khoản đối tác của bạn đã bị quản trị viên vô hiệu hóa. Không gian cặp đôi đã chuyển sang chế độ lưu trữ chỉ đọc.",
                            JsonSerializer.Serialize(new { coupleId = couple.Id, reason = "PartnerAccountDeleted" }),
                            eventId);
                    }
                }
            }

            _auditWriter.Stage(
                adminUserId,
                "Admin.User.SoftDeleted",
                "User",
                user.Id,
                JsonSerializer.Serialize(new { Status = oldStatus, IsDeleted = false }),
                JsonSerializer.Serialize(new
                {
                    Status = user.Status.ToString(),
                    IsDeleted = true,
                    Reason = reason,
                    RevokedRefreshTokens = revokedCount,
                    CancelledPendingInvitations = cancelledInvites,
                    DisconnectedCoupleId = disconnectedCoupleId
                }),
                eventId: eventId);

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            await RollbackTransactionAsync(transaction);
            throw;
        }

        _sessionSecurityValidator.InvalidateUser(targetUserId);
        await _realtimeNotifier.NotifyEventsAsync(
            [targetUserId],
            [RealtimeCoupleEvents.SessionRevoked],
            new { reason = "AccountDeleted" },
            CancellationToken.None);

        if (partnerUserId.HasValue)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [partnerUserId.Value],
                [RealtimeCoupleEvents.CoupleStateChanged, RealtimeCoupleEvents.NotificationChanged],
                new { coupleId = disconnectedCoupleId, status = CoupleStatus.Disconnected.ToString() },
                CancellationToken.None);
        }

        var detail = await BuildUserDetailAsync(user, cancellationToken);
        return ApplicationResult<AdminUserDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<AdminForceRegenerateAuraIdResponse>> ForceRegenerateAuraIdAsync(
        Guid adminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        var userExists = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == targetUserId && !u.IsDeleted, cancellationToken);

        if (!userExists)
        {
            return ApplicationResult<AdminForceRegenerateAuraIdResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        var profile = await _dbContext.UserProfiles.FirstOrDefaultAsync(p => p.UserId == targetUserId, cancellationToken);
        if (profile is null)
        {
            return ApplicationResult<AdminForceRegenerateAuraIdResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ProfileNotFound,
                "User profile was not found.");
        }

        var newAuraId = await _auraIdGenerator.GenerateUniqueAuraIdAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(newAuraId))
        {
            return ApplicationResult<AdminForceRegenerateAuraIdResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ProfileAuraIdAlreadyExists,
                "Unable to generate a unique Aura ID right now.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var oldAuraId = profile.AuraId;
        profile.RegenerateAuraId(newAuraId, now);

        await CancelPendingInvitationsAsync(targetUserId, now, cancellationToken);

        _auditWriter.Stage(
            adminUserId,
            "Admin.User.AuraIdForceRegenerated",
            "UserProfile",
            profile.Id,
            JsonSerializer.Serialize(new { AuraId = oldAuraId }),
            JsonSerializer.Serialize(new { AuraId = newAuraId }),
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<AdminForceRegenerateAuraIdResponse>.Success(
            new AdminForceRegenerateAuraIdResponse(targetUserId, oldAuraId, newAuraId));
    }

    public async Task<ApplicationResult<AdminUserDetailResponse>> UpdateUserRolesAsync(
        Guid adminUserId,
        Guid targetUserId,
        AdminUpdateUserRolesRequest request,
        CancellationToken cancellationToken = default)
    {
        var requestedCodes = (request.RoleCodes ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (requestedCodes.Length == 0)
        {
            return ApplicationResult<AdminUserDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "At least one role code must be assigned.",
                "roleCodes");
        }

        User? user;
        await using var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        try
        {
            await AcquireAdminGovernanceLockAsync(cancellationToken);

            user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == targetUserId && !u.IsDeleted, cancellationToken);
            if (user is null)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.UserNotFound,
                    "User was not found.");
            }

            var targetRoles = await _dbContext.Roles
                .AsNoTracking()
                .Where(r => requestedCodes.Contains(r.Code.ToUpper()))
                .ToListAsync(cancellationToken);

            if (targetRoles.Count != requestedCodes.Length)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminUserDetailResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AdminRoleNotFound,
                    "One or more requested role codes do not exist.",
                    "roleCodes");
            }

            var currentRoles = await (
                from ur in _dbContext.UserRoles
                join r in _dbContext.Roles on ur.RoleId equals r.Id
                where ur.UserId == targetUserId
                select new { UserRole = ur, RoleCode = r.Code })
                .ToListAsync(cancellationToken);

            var currentlyHasAdmin = currentRoles.Any(x => string.Equals(x.RoleCode, AuthRoles.Admin, StringComparison.OrdinalIgnoreCase));
            var willHaveAdmin = targetRoles.Any(r => string.Equals(r.Code, AuthRoles.Admin, StringComparison.OrdinalIgnoreCase));

            if (currentlyHasAdmin && !willHaveAdmin)
            {
                if (targetUserId == adminUserId)
                {
                    await RollbackTransactionAsync(transaction);
                    return ApplicationResult<AdminUserDetailResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.AdminSelfActionBlocked,
                        "Administrators cannot remove the ADMIN role from their own account.");
                }

                if (await IsLastActiveAdminAsync(targetUserId, cancellationToken))
                {
                    await RollbackTransactionAsync(transaction);
                    return ApplicationResult<AdminUserDetailResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.AdminLastAdminProtected,
                        "Cannot remove ADMIN role from the last active system administrator.");
                }
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var oldRoleCodes = currentRoles.Select(x => x.RoleCode).OrderBy(x => x).ToArray();
            var newRoleCodes = targetRoles.Select(r => r.Code).OrderBy(x => x).ToArray();

            var targetRoleIds = targetRoles.Select(r => r.Id).ToHashSet();
            var currentRoleIds = currentRoles.Select(x => x.UserRole.RoleId).ToHashSet();

            var rolesToRemove = currentRoles
                .Where(x => !targetRoleIds.Contains(x.UserRole.RoleId))
                .Select(x => x.UserRole)
                .ToArray();
            if (rolesToRemove.Length > 0)
            {
                _dbContext.UserRoles.RemoveRange(rolesToRemove);
            }

            foreach (var role in targetRoles)
            {
                if (!currentRoleIds.Contains(role.Id))
                {
                    _dbContext.UserRoles.Add(UserRole.Create(targetUserId, role.Id, adminUserId, now));
                }
            }

            // Rotate security stamp so updated permissions/roles take effect immediately on next token issuance.
            user.RotateSecurityStamp(now);
            await RevokeAllRefreshTokensAsync(targetUserId, now, cancellationToken);

            _auditWriter.Stage(
                adminUserId,
                "Admin.User.RolesUpdated",
                "User",
                user.Id,
                JsonSerializer.Serialize(new { Roles = oldRoleCodes }),
                JsonSerializer.Serialize(new { Roles = newRoleCodes }),
                eventId: Guid.NewGuid());

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            await RollbackTransactionAsync(transaction);
            throw;
        }

        _sessionSecurityValidator.InvalidateUser(targetUserId);
        await _realtimeNotifier.NotifyEventsAsync(
            [targetUserId],
            [RealtimeCoupleEvents.SessionRevoked],
            new { reason = "RolesUpdated" },
            CancellationToken.None);

        var detail = await BuildUserDetailAsync(user, cancellationToken);
        return ApplicationResult<AdminUserDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<PagedResult<AdminDisconnectionRequestItemResponse>>> ListDisconnectionRequestsAsync(
        AdminDisconnectionQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<AdminDisconnectionRequestItemResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        CoupleDisconnectionRequestStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!Enum.TryParse<CoupleDisconnectionRequestStatus>(query.Status.Trim(), ignoreCase: true, out var parsed)
                || !Enum.IsDefined(parsed))
            {
                return ApplicationResult<PagedResult<AdminDisconnectionRequestItemResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Disconnection request status is invalid.",
                    "status");
            }
            statusFilter = parsed;
        }

        var baseQuery = _dbContext.CoupleDisconnectionRequests.AsNoTracking().AsQueryable();

        if (statusFilter.HasValue)
        {
            baseQuery = baseQuery.Where(r => r.Status == statusFilter.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var matchingUserIds = await (
                from u in _dbContext.Users.AsNoTracking()
                join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
                from profile in pj.DefaultIfEmpty()
                where u.Email.Contains(term)
                    || u.UserName.Contains(term)
                    || (profile != null && profile.DisplayName.Contains(term))
                select u.Id)
                .Take(200)
                .ToListAsync(cancellationToken);

            baseQuery = baseQuery.Where(r =>
                r.RequestReason.Contains(term)
                || (r.PartnerReason != null && r.PartnerReason.Contains(term))
                || matchingUserIds.Contains(r.RequestedByUserId));
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var rows = await baseQuery
            .OrderBy(r => r.Status == CoupleDisconnectionRequestStatus.PendingAdminReview ? 0 : 1)
            .ThenByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        if (rows.Count == 0)
        {
            return ApplicationResult<PagedResult<AdminDisconnectionRequestItemResponse>>.Success(
                PagedResult<AdminDisconnectionRequestItemResponse>.Create(
                    Array.Empty<AdminDisconnectionRequestItemResponse>(),
                    query.PageNumber,
                    query.PageSize,
                    totalItems));
        }

        var coupleIds = rows.Select(r => r.CoupleId).Distinct().ToArray();
        var couples = await _dbContext.Couples
            .AsNoTracking()
            .Where(c => coupleIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.DisplayName, cancellationToken);

        var coupleMembers = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(cm => coupleIds.Contains(cm.CoupleId))
            .Select(cm => new { cm.CoupleId, cm.UserId })
            .ToListAsync(cancellationToken);

        var userIds = new HashSet<Guid>();
        foreach (var r in rows)
        {
            userIds.Add(r.RequestedByUserId);
            if (r.RespondedByUserId.HasValue) userIds.Add(r.RespondedByUserId.Value);
            if (r.AdminReviewedByUserId.HasValue) userIds.Add(r.AdminReviewedByUserId.Value);
        }
        foreach (var cm in coupleMembers) userIds.Add(cm.UserId);

        var users = await LoadUserSummariesAsync(userIds.ToArray(), cancellationToken);

        var items = rows.Select(r =>
        {
            couples.TryGetValue(r.CoupleId, out var coupleName);
            users.TryGetValue(r.RequestedByUserId, out var requester);
            var partnerMember = coupleMembers.FirstOrDefault(cm => cm.CoupleId == r.CoupleId && cm.UserId != r.RequestedByUserId);
            UserSummary? partner = null;
            if (partnerMember is not null) users.TryGetValue(partnerMember.UserId, out partner);
            UserSummary? adminReviewer = null;
            if (r.AdminReviewedByUserId.HasValue) users.TryGetValue(r.AdminReviewedByUserId.Value, out adminReviewer);

            return new AdminDisconnectionRequestItemResponse(
                r.Id,
                r.CoupleId,
                coupleName,
                r.RequestedByUserId,
                requester?.DisplayName ?? "Unknown",
                requester?.Email ?? string.Empty,
                r.RequestReason,
                partnerMember?.UserId,
                partner?.DisplayName,
                partner?.Email,
                r.RespondedByUserId,
                r.PartnerReason,
                r.AdminReviewedByUserId,
                adminReviewer?.DisplayName,
                r.AdminDecisionReason,
                r.Status.ToString(),
                UtcDateTimeHelper.NormalizeUtc(r.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(r.RespondedAt),
                UtcDateTimeHelper.NormalizeUtc(r.AdminReviewedAt),
                UtcDateTimeHelper.NormalizeUtc(r.PartnerDeadlineAt),
                UtcDateTimeHelper.NormalizeUtc(r.ExpiresAt));
        }).ToArray();

        return ApplicationResult<PagedResult<AdminDisconnectionRequestItemResponse>>.Success(
            PagedResult<AdminDisconnectionRequestItemResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<AdminRolesMatrixResponse>> GetRolesMatrixAsync(
        CancellationToken cancellationToken = default)
    {
        var roles = await _dbContext.Roles
            .AsNoTracking()
            .OrderByDescending(r => r.IsSystemRole)
            .ThenBy(r => r.Code)
            .ToListAsync(cancellationToken);

        var permissions = await _dbContext.Permissions
            .AsNoTracking()
            .OrderBy(p => p.GroupName)
            .ThenBy(p => p.Code)
            .ToListAsync(cancellationToken);

        var rolePermissions = await (
            from rp in _dbContext.RolePermissions.AsNoTracking()
            join p in _dbContext.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
            select new { rp.RoleId, p.Code })
            .ToListAsync(cancellationToken);

        var permsByRole = rolePermissions
            .GroupBy(x => x.RoleId)
            .ToDictionary(g => g.Key, IReadOnlyList<string> (g) => g.Select(x => x.Code).OrderBy(c => c).ToArray());

        var userCounts = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join u in _dbContext.Users.AsNoTracking() on ur.UserId equals u.Id
            where !u.IsDeleted
            group ur by ur.RoleId into g
            select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var roleItems = roles.Select(r =>
        {
            permsByRole.TryGetValue(r.Id, out var codes);
            userCounts.TryGetValue(r.Id, out var count);
            return new AdminRoleItemResponse(
                r.Id,
                r.Code,
                r.Name,
                r.Description,
                r.IsSystemRole,
                count,
                codes ?? Array.Empty<string>(),
                UtcDateTimeHelper.NormalizeUtc(r.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(r.UpdatedAt));
        }).ToArray();

        var permCatalog = permissions.Select(p => new PermissionCatalogItemResponse(
            p.Id,
            p.Code,
            p.Name,
            p.GroupName,
            p.Description)).ToArray();

        return ApplicationResult<AdminRolesMatrixResponse>.Success(
            new AdminRolesMatrixResponse(roleItems, permCatalog));
    }

    public async Task<ApplicationResult<AdminRoleItemResponse>> CreateCustomRoleAsync(
        Guid adminUserId,
        CreateCustomRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = request.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;

        if (code.Length < 2 || code.Length > 50 || !code.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-'))
        {
            return ApplicationResult<AdminRoleItemResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Role code must be 2-50 characters (letters, digits, underscore, hyphen).",
                "code");
        }

        if (name.Length == 0 || name.Length > 100)
        {
            return ApplicationResult<AdminRoleItemResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Role name must be between 1 and 100 characters.",
                "name");
        }

        var duplicate = await _dbContext.Roles
            .AsNoTracking()
            .AnyAsync(r => r.Code.ToUpper() == code, cancellationToken);

        if (duplicate)
        {
            return ApplicationResult<AdminRoleItemResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AdminRoleCodeDuplicate,
                $"Role code '{code}' already exists.",
                "code");
        }

        var permCodes = (request.PermissionCodes ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var resolvedPerms = permCodes.Length > 0
            ? await _dbContext.Permissions
                .AsNoTracking()
                .Where(p => permCodes.Contains(p.Code))
                .ToListAsync(cancellationToken)
            : [];

        if (resolvedPerms.Count != permCodes.Length)
        {
            return ApplicationResult<AdminRoleItemResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.AdminPermissionInvalid,
                "One or more permission codes are invalid.",
                "permissionCodes");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var role = Role.CreateCustom(code, name, request.Description, now);
        _dbContext.Roles.Add(role);

        foreach (var perm in resolvedPerms)
        {
            _dbContext.RolePermissions.Add(RolePermission.Create(role.Id, perm.Id));
        }

        var orderedPermCodes = resolvedPerms.Select(p => p.Code).OrderBy(c => c).ToArray();
        _auditWriter.Stage(
            adminUserId,
            "Admin.Role.Created",
            "Role",
            role.Id,
            null,
            JsonSerializer.Serialize(new { role.Code, role.Name, Permissions = orderedPermCodes }),
            eventId: Guid.NewGuid());

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException && _dbExceptionMapper.GetStatusCode(ex) == ApplicationResultStatus.Conflict)
        {
            return ApplicationResult<AdminRoleItemResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AdminRoleCodeDuplicate,
                $"Role code '{code}' already exists.",
                "code");
        }

        return ApplicationResult<AdminRoleItemResponse>.Success(
            new AdminRoleItemResponse(
                role.Id,
                role.Code,
                role.Name,
                role.Description,
                role.IsSystemRole,
                0,
                orderedPermCodes,
                UtcDateTimeHelper.NormalizeUtc(role.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(role.UpdatedAt)),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<AdminRoleItemResponse>> UpdateRolePermissionsAsync(
        Guid adminUserId,
        Guid roleId,
        UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken = default)
    {
        var permCodes = (request.PermissionCodes ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var resolvedPerms = permCodes.Length > 0
            ? await _dbContext.Permissions
                .AsNoTracking()
                .Where(p => permCodes.Contains(p.Code))
                .ToListAsync(cancellationToken)
            : [];

        if (resolvedPerms.Count != permCodes.Length)
        {
            return ApplicationResult<AdminRoleItemResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.AdminPermissionInvalid,
                "One or more permission codes are invalid.",
                "permissionCodes");
        }

        Role? role;
        string[] newPermCodes;
        Guid[] usersToRotate;
        int assignedCount;

        await using var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        try
        {
            await AcquireAdminGovernanceLockAsync(cancellationToken);

            role = await _dbContext.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken);
            if (role is null)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminRoleItemResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.AdminRoleNotFound,
                    "Role was not found.");
            }

            if (string.Equals(role.Code, AuthRoles.Admin, StringComparison.OrdinalIgnoreCase))
            {
                var resolvedSet = resolvedPerms.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var required in RequiredAdminPermissions)
                {
                    if (!resolvedSet.Contains(required))
                    {
                        await RollbackTransactionAsync(transaction);
                        return ApplicationResult<AdminRoleItemResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.AdminSystemRoleProtected,
                            $"Cannot remove required permission '{required}' from the system ADMIN role.");
                    }
                }
            }

            var currentRps = await (
                from rp in _dbContext.RolePermissions
                join p in _dbContext.Permissions on rp.PermissionId equals p.Id
                where rp.RoleId == role.Id
                select new { Entity = rp, p.Code })
                .ToListAsync(cancellationToken);

            var oldPermCodes = currentRps.Select(x => x.Code).OrderBy(c => c).ToArray();
            newPermCodes = resolvedPerms.Select(p => p.Code).OrderBy(c => c).ToArray();
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            if (!role.IsSystemRole && !string.IsNullOrWhiteSpace(request.Name))
            {
                role.UpdateMetadata(request.Name, request.Description, now);
            }
            else
            {
                role.Touch(now);
            }

            var targetPermissionIds = resolvedPerms.Select(p => p.Id).ToHashSet();
            var currentPermissionIds = currentRps.Select(x => x.Entity.PermissionId).ToHashSet();

            var permissionsToRemove = currentRps
                .Where(x => !targetPermissionIds.Contains(x.Entity.PermissionId))
                .Select(x => x.Entity)
                .ToArray();
            if (permissionsToRemove.Length > 0)
            {
                _dbContext.RolePermissions.RemoveRange(permissionsToRemove);
            }

            foreach (var perm in resolvedPerms)
            {
                if (!currentPermissionIds.Contains(perm.Id))
                {
                    _dbContext.RolePermissions.Add(RolePermission.Create(role.Id, perm.Id));
                }
            }

            // Rotate security stamp for affected users holding this role, including the actor when their effective permissions were reduced.
            var affectedUserIds = await _dbContext.UserRoles
                .AsNoTracking()
                .Where(ur => ur.RoleId == role.Id)
                .Select(ur => ur.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);

            var removedPermIds = permissionsToRemove.Select(rp => rp.PermissionId).ToHashSet();
            var actorPermissionsReduced = false;
            if (removedPermIds.Count > 0 && affectedUserIds.Contains(adminUserId))
            {
                var actorOtherRolePermIds = await (
                    from ur in _dbContext.UserRoles.AsNoTracking()
                    join rp in _dbContext.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
                    where ur.UserId == adminUserId && ur.RoleId != role.Id
                    select rp.PermissionId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                var otherPermSet = actorOtherRolePermIds.ToHashSet();
                actorPermissionsReduced = removedPermIds.Any(pid => !otherPermSet.Contains(pid));
            }

            usersToRotate = affectedUserIds
                .Where(id => id != adminUserId || actorPermissionsReduced)
                .ToArray();
            if (usersToRotate.Length > 0)
            {
                var users = await _dbContext.Users
                    .Where(u => usersToRotate.Contains(u.Id) && !u.IsDeleted)
                    .ToListAsync(cancellationToken);
                foreach (var u in users)
                {
                    u.RotateSecurityStamp(now);
                }
            }

            _auditWriter.Stage(
                adminUserId,
                "Admin.Role.PermissionsUpdated",
                "Role",
                role.Id,
                JsonSerializer.Serialize(new { role.Code, Permissions = oldPermCodes }),
                JsonSerializer.Serialize(new { role.Code, Permissions = newPermCodes }),
                eventId: Guid.NewGuid());

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (_dbExceptionMapper.GetStatusCode(ex) == ApplicationResultStatus.Conflict)
            {
                await RollbackTransactionAsync(transaction);
                return ApplicationResult<AdminRoleItemResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.CommonConflict,
                    "Role permissions were updated by another concurrent request. Please refresh and try again.");
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            assignedCount = affectedUserIds.Count;
        }
        catch
        {
            await RollbackTransactionAsync(transaction);
            throw;
        }

        foreach (var uid in usersToRotate)
        {
            _sessionSecurityValidator.InvalidateUser(uid);
        }

        if (usersToRotate.Length > 0)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                usersToRotate,
                [RealtimeCoupleEvents.SessionRevoked],
                new { reason = "RolePermissionsUpdated" },
                CancellationToken.None);
        }

        return ApplicationResult<AdminRoleItemResponse>.Success(
            new AdminRoleItemResponse(
                role.Id,
                role.Code,
                role.Name,
                role.Description,
                role.IsSystemRole,
                assignedCount,
                newPermCodes,
                UtcDateTimeHelper.NormalizeUtc(role.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(role.UpdatedAt)));
    }

    public async Task<ApplicationResult<bool>> DeleteCustomRoleAsync(
        Guid adminUserId,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        var role = await _dbContext.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken);
        if (role is null)
        {
            return ApplicationResult<bool>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.AdminRoleNotFound,
                "Role was not found.");
        }

        if (role.IsSystemRole)
        {
            return ApplicationResult<bool>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AdminSystemRoleProtected,
                "System roles cannot be deleted.");
        }

        var inUse = await _dbContext.UserRoles.AsNoTracking().AnyAsync(ur => ur.RoleId == role.Id, cancellationToken);
        if (inUse)
        {
            return ApplicationResult<bool>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AdminRoleInUse,
                "Cannot delete a role while it is still assigned to users.");
        }

        var rps = await _dbContext.RolePermissions.Where(rp => rp.RoleId == role.Id).ToListAsync(cancellationToken);
        _dbContext.RolePermissions.RemoveRange(rps);
        _dbContext.Roles.Remove(role);

        _auditWriter.Stage(
            adminUserId,
            "Admin.Role.Deleted",
            "Role",
            role.Id,
            JsonSerializer.Serialize(new { role.Code, role.Name }),
            null,
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);
        return ApplicationResult<bool>.Success(true);
    }

    public async Task<ApplicationResult<IReadOnlyList<AdminAppSettingResponse>>> ListSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var settings = await _dbContext.AppSettings
            .AsNoTracking()
            .OrderBy(s => s.GroupName)
            .ThenBy(s => s.Key)
            .ToListAsync(cancellationToken);

        var updatedByIds = settings
            .Where(s => s.UpdatedByUserId.HasValue)
            .Select(s => s.UpdatedByUserId!.Value)
            .Distinct()
            .ToArray();

        var users = await LoadUserSummariesAsync(updatedByIds, cancellationToken);

        var result = settings.Select(s =>
        {
            UserSummary? updater = null;
            if (s.UpdatedByUserId.HasValue) users.TryGetValue(s.UpdatedByUserId.Value, out updater);
            return new AdminAppSettingResponse(
                s.Id,
                s.Key,
                s.IsSensitive ? MaskedSensitiveValue : s.Value,
                s.ValueType,
                s.GroupName,
                s.Description,
                s.IsSensitive,
                UtcDateTimeHelper.NormalizeUtc(s.UpdatedAt),
                s.UpdatedByUserId,
                updater?.DisplayName);
        }).ToArray();

        return ApplicationResult<IReadOnlyList<AdminAppSettingResponse>>.Success(result);
    }

    public async Task<ApplicationResult<AdminAppSettingResponse>> UpdateSettingAsync(
        Guid adminUserId,
        string key,
        UpdateAppSettingRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = key?.Trim() ?? string.Empty;
        var setting = await _dbContext.AppSettings
            .FirstOrDefaultAsync(s => s.Key == normalizedKey, cancellationToken);

        if (setting is null)
        {
            return ApplicationResult<AdminAppSettingResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.AdminSettingNotFound,
                $"Application setting '{normalizedKey}' was not found.");
        }

        var rawValue = request.Value?.Trim() ?? string.Empty;
        if (!TryValidateSettingValue(setting.Key, setting.ValueType, rawValue, out var normalizedValue, out var validationError))
        {
            return ApplicationResult<AdminAppSettingResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.AdminSettingInvalidValue,
                validationError,
                "value");
        }

        var oldAuditedValue = setting.IsSensitive ? MaskedSensitiveValue : setting.Value;
        var newAuditedValue = setting.IsSensitive ? MaskedSensitiveValue : normalizedValue;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        setting.UpdateValue(normalizedValue, request.Description, adminUserId, now);

        _auditWriter.Stage(
            adminUserId,
            "Admin.AppSetting.Updated",
            "AppSetting",
            setting.Id,
            JsonSerializer.Serialize(new { setting.Key, SettingValue = oldAuditedValue }),
            JsonSerializer.Serialize(new { setting.Key, SettingValue = newAuditedValue }),
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);
        _appSettingReader.InvalidateKey(setting.Key);

        var users = await LoadUserSummariesAsync([adminUserId], cancellationToken);
        users.TryGetValue(adminUserId, out var updater);

        return ApplicationResult<AdminAppSettingResponse>.Success(
            new AdminAppSettingResponse(
                setting.Id,
                setting.Key,
                setting.IsSensitive ? MaskedSensitiveValue : setting.Value,
                setting.ValueType,
                setting.GroupName,
                setting.Description,
                setting.IsSensitive,
                UtcDateTimeHelper.NormalizeUtc(setting.UpdatedAt),
                setting.UpdatedByUserId,
                updater?.DisplayName));
    }

    public async Task<ApplicationResult<PagedResult<AdminAuditLogItemResponse>>> ListAuditLogsAsync(
        AdminAuditLogQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<AdminAuditLogItemResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        var baseQuery = BuildAuditLogQuery(query);
        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var logs = await baseQuery
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var items = await MapAuditLogItemsAsync(logs, cancellationToken);
        return ApplicationResult<PagedResult<AdminAuditLogItemResponse>>.Success(
            PagedResult<AdminAuditLogItemResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<AdminAuditLogExportResult>> ExportAuditLogsAsync(
        Guid adminUserId,
        AdminAuditLogQuery query,
        string format,
        CancellationToken cancellationToken = default)
    {
        var normalizedFormat = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
        if (normalizedFormat is not ("csv" or "json"))
        {
            return ApplicationResult<AdminAuditLogExportResult>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Export format must be csv or json.",
                "format");
        }

        var baseQuery = BuildAuditLogQuery(query);
        var logs = await baseQuery
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(MaxExportRows)
            .ToListAsync(cancellationToken);

        var items = await MapAuditLogItemsAsync(logs, cancellationToken);
        var timestamp = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

        _auditWriter.Stage(
            adminUserId,
            "Admin.AuditLogs.Exported",
            "AuditLog",
            null,
            null,
            JsonSerializer.Serialize(new { Format = normalizedFormat, RowCount = items.Count }),
            eventId: Guid.NewGuid());
        await _dbContext.SaveChangesAsync(cancellationToken);

        if (normalizedFormat == "json")
        {
            var json = JsonSerializer.Serialize(items, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
            return ApplicationResult<AdminAuditLogExportResult>.Success(
                new AdminAuditLogExportResult(
                    Encoding.UTF8.GetBytes(json),
                    "application/json; charset=utf-8",
                    $"audit-logs-{timestamp}.json"));
        }

        var sb = new StringBuilder();
        sb.AppendLine("Id,CreatedAtUtc,ActorUserId,ActorEmail,ActorDisplayName,Action,EntityName,EntityId,HttpMethod,RequestPath,IpAddress,CorrelationId,OldValueJson,NewValueJson");
        foreach (var item in items)
        {
            sb.Append(CsvEscape(item.Id.ToString())).Append(',')
              .Append(CsvEscape(item.CreatedAt.ToString("O", CultureInfo.InvariantCulture))).Append(',')
              .Append(CsvEscape(item.ActorUserId?.ToString() ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.ActorEmail ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.ActorDisplayName ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.Action)).Append(',')
              .Append(CsvEscape(item.EntityName)).Append(',')
              .Append(CsvEscape(item.EntityId?.ToString() ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.HttpMethod ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.RequestPath ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.IpAddress ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.CorrelationId?.ToString() ?? string.Empty)).Append(',')
              .Append(CsvEscape(item.OldValueJson ?? string.Empty)).Append(',')
              .AppendLine(CsvEscape(item.NewValueJson ?? string.Empty));
        }

        return ApplicationResult<AdminAuditLogExportResult>.Success(
            new AdminAuditLogExportResult(
                Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(),
                "text/csv; charset=utf-8",
                $"audit-logs-{timestamp}.csv"));
    }

    private IQueryable<AuditLog> BuildAuditLogQuery(AdminAuditLogQuery query)
    {
        var baseQuery = _dbContext.AuditLogs.AsNoTracking().AsQueryable();

        if (query.ActorUserId.HasValue)
        {
            baseQuery = baseQuery.Where(a => a.ActorUserId == query.ActorUserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var actionTerm = query.Action.Trim();
            baseQuery = baseQuery.Where(a => a.Action.Contains(actionTerm));
        }

        if (!string.IsNullOrWhiteSpace(query.EntityName))
        {
            var entityTerm = query.EntityName.Trim();
            baseQuery = baseQuery.Where(a => a.EntityName == entityTerm);
        }

        if (query.EntityId.HasValue)
        {
            baseQuery = baseQuery.Where(a => a.EntityId == query.EntityId.Value);
        }

        if (query.CorrelationId.HasValue)
        {
            baseQuery = baseQuery.Where(a => a.CorrelationId == query.CorrelationId.Value);
        }

        if (query.FromUtc.HasValue)
        {
            var from = UtcDateTimeHelper.NormalizeUtc(query.FromUtc.Value);
            baseQuery = baseQuery.Where(a => a.CreatedAt >= from);
        }

        if (query.ToUtc.HasValue)
        {
            var to = UtcDateTimeHelper.NormalizeUtc(query.ToUtc.Value);
            baseQuery = baseQuery.Where(a => a.CreatedAt <= to);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            baseQuery = baseQuery.Where(a =>
                a.Action.Contains(term)
                || a.EntityName.Contains(term)
                || (a.RequestPath != null && a.RequestPath.Contains(term))
                || (a.IpAddress != null && a.IpAddress.Contains(term)));
        }

        return baseQuery;
    }

    private async Task<IReadOnlyList<AdminAuditLogItemResponse>> MapAuditLogItemsAsync(
        IReadOnlyList<AuditLog> logs,
        CancellationToken cancellationToken)
    {
        if (logs.Count == 0) return Array.Empty<AdminAuditLogItemResponse>();

        var actorIds = logs
            .Where(l => l.ActorUserId.HasValue)
            .Select(l => l.ActorUserId!.Value)
            .Distinct()
            .ToArray();

        var actors = await LoadUserSummariesAsync(actorIds, cancellationToken);

        return logs.Select(l =>
        {
            UserSummary? actor = null;
            if (l.ActorUserId.HasValue) actors.TryGetValue(l.ActorUserId.Value, out actor);
            return new AdminAuditLogItemResponse(
                l.Id,
                l.ActorUserId,
                actor?.DisplayName,
                actor?.Email,
                l.Action,
                l.EntityName,
                l.EntityId,
                l.OldValueJson,
                l.NewValueJson,
                l.EventId,
                l.CorrelationId,
                l.RequestPath,
                l.HttpMethod,
                l.IpAddress,
                l.UserAgent,
                UtcDateTimeHelper.NormalizeUtc(l.CreatedAt));
        }).ToArray();
    }

    private async Task<AdminUserDetailResponse> BuildUserDetailAsync(User user, CancellationToken cancellationToken)
    {
        var profile = await _dbContext.UserProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == user.Id, cancellationToken);

        var roles = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == user.Id
            orderby r.Code
            select r.Code)
            .ToArrayAsync(cancellationToken);

        var permissions = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join rp in _dbContext.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
            join p in _dbContext.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
            where ur.UserId == user.Id
            orderby p.Code
            select p.Code)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var activeRefreshTokens = await _dbContext.RefreshTokens
            .AsNoTracking()
            .CountAsync(rt => rt.UserId == user.Id && rt.RevokedAt == null && rt.ExpiresAt > now, cancellationToken);

        var activeCouple = await (
            from cm in _dbContext.CoupleMembers.AsNoTracking()
            join c in _dbContext.Couples.AsNoTracking() on cm.CoupleId equals c.Id
            where cm.UserId == user.Id
                && cm.Status == CoupleMemberStatus.Active
                && c.Status == CoupleStatus.Active
                && !c.IsDeleted
            select new { c.Id, c.DisplayName })
            .FirstOrDefaultAsync(cancellationToken);

        Guid? partnerUserId = null;
        string? partnerName = null;
        string? partnerEmail = null;

        if (activeCouple is not null)
        {
            var partner = await (
                from cm in _dbContext.CoupleMembers.AsNoTracking()
                join u in _dbContext.Users.AsNoTracking() on cm.UserId equals u.Id
                join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
                from prof in pj.DefaultIfEmpty()
                where cm.CoupleId == activeCouple.Id && cm.UserId != user.Id && cm.Status == CoupleMemberStatus.Active
                select new { u.Id, DisplayName = prof != null ? prof.DisplayName : u.UserName, u.Email })
                .FirstOrDefaultAsync(cancellationToken);

            if (partner is not null)
            {
                partnerUserId = partner.Id;
                partnerName = partner.DisplayName;
                partnerEmail = partner.Email;
            }
        }

        string? lockedByName = null;
        if (user.LockedByUserId.HasValue)
        {
            var locker = await LoadUserSummariesAsync([user.LockedByUserId.Value], cancellationToken);
            if (locker.TryGetValue(user.LockedByUserId.Value, out var u)) lockedByName = u.DisplayName;
        }

        var reportsFiled = await _dbContext.Reports.AsNoTracking().CountAsync(r => r.ReporterUserId == user.Id, cancellationToken);
        var ticketsCount = await _dbContext.SupportTickets.AsNoTracking().CountAsync(t => t.UserId == user.Id, cancellationToken);
        var effectiveStatus = user.IsDeleted ? UserStatus.Deleted.ToString() : user.Status.ToString();

        return new AdminUserDetailResponse(
            user.Id,
            user.Email,
            user.UserName,
            profile?.DisplayName ?? user.UserName,
            profile?.Bio,
            user.PhoneNumber,
            profile?.AuraId ?? string.Empty,
            effectiveStatus,
            user.EmailConfirmed,
            user.LockReason,
            UtcDateTimeHelper.NormalizeUtc(user.LockedAt),
            user.LockedByUserId,
            lockedByName,
            roles,
            permissions,
            activeRefreshTokens,
            activeCouple is not null,
            activeCouple?.Id,
            activeCouple?.DisplayName,
            partnerUserId,
            partnerName,
            partnerEmail,
            reportsFiled,
            ticketsCount,
            UtcDateTimeHelper.NormalizeUtc(user.LastLoginAt),
            UtcDateTimeHelper.NormalizeUtc(user.CreatedAt),
            UtcDateTimeHelper.NormalizeUtc(user.UpdatedAt),
            UtcDateTimeHelper.NormalizeUtc(user.DeletedAt));
    }

    private async Task AcquireAdminGovernanceLockAsync(CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer())
        {
            return;
        }

        const string sql = @"
            DECLARE @rc INT;
            EXEC @rc = sp_getapplock @Resource = 'AdminGovernance', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @rc < 0 THROW 50001, 'Could not acquire admin governance lock.', 1;";

        await _dbContext.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }

    private static async Task RollbackTransactionAsync(IDbContextTransaction? transaction)
    {
        if (transaction is not null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    private async Task<bool> IsLastActiveAdminAsync(Guid candidateUserId, CancellationToken cancellationToken)
    {
        var activeAdminIds = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            join u in _dbContext.Users.AsNoTracking() on ur.UserId equals u.Id
            where r.Code == AuthRoles.Admin && !u.IsDeleted && u.Status == UserStatus.Active
            select u.Id)
            .Distinct()
            .ToListAsync(cancellationToken);

        return activeAdminIds.Count == 1 && activeAdminIds[0] == candidateUserId;
    }

    private async Task<int> RevokeAllRefreshTokensAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var activeTokens = await _dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke(now);
        }

        return activeTokens.Count;
    }

    private async Task<int> CancelPendingInvitationsAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var pending = await _dbContext.CoupleInvitations
            .Where(i => i.Status == CoupleInvitationStatus.Pending
                && (i.SenderUserId == userId || i.ReceiverUserId == userId))
            .ToListAsync(cancellationToken);

        foreach (var inv in pending)
        {
            inv.Cancel(now);
        }

        return pending.Count;
    }

    private async Task<Dictionary<Guid, UserSummary>> LoadUserSummariesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0) return new Dictionary<Guid, UserSummary>();

        return await (
            from u in _dbContext.Users.AsNoTracking()
            join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
            from profile in pj.DefaultIfEmpty()
            where userIds.Contains(u.Id)
            select new UserSummary(u.Id, profile != null ? profile.DisplayName : u.UserName, u.Email))
            .ToDictionaryAsync(x => x.UserId, cancellationToken);
    }

    private static bool TryValidateSettingValue(
        string key,
        string valueType,
        string rawValue,
        out string normalizedValue,
        out string errorMessage)
    {
        normalizedValue = rawValue;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            errorMessage = "Setting value is required.";
            return false;
        }

        if (rawValue.Length > 2000)
        {
            errorMessage = "Setting value cannot exceed 2000 characters.";
            return false;
        }

        var normalizedType = (valueType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedType is "int" or "int32" or "integer")
        {
            if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                errorMessage = "Setting value must be a valid integer.";
                return false;
            }

            if (IntSettingRanges.TryGetValue(key, out var range))
            {
                if (parsed < range.Min || parsed > range.Max)
                {
                    errorMessage = $"Setting '{key}' must be between {range.Min} and {range.Max}.";
                    return false;
                }
            }
            else if (parsed <= 0)
            {
                errorMessage = "Integer setting value must be positive.";
                return false;
            }

            normalizedValue = parsed.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        if (normalizedType is "bool" or "boolean")
        {
            if (!bool.TryParse(rawValue, out var parsed))
            {
                errorMessage = "Setting value must be 'true' or 'false'.";
                return false;
            }

            normalizedValue = parsed ? "true" : "false";
            return true;
        }

        if (normalizedType is "decimal" or "double" or "number")
        {
            const NumberStyles decimalStyles =
                NumberStyles.AllowLeadingWhite
                | NumberStyles.AllowTrailingWhite
                | NumberStyles.AllowLeadingSign
                | NumberStyles.AllowDecimalPoint;

            if (!decimal.TryParse(rawValue, decimalStyles, CultureInfo.InvariantCulture, out var parsedNumber))
            {
                errorMessage = "Setting value must be a valid number.";
                return false;
            }

            normalizedValue = parsedNumber.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        if (normalizedType is "string")
        {
            normalizedValue = rawValue.Trim();
            return true;
        }

        if (normalizedType is "json")
        {
            try
            {
                using var _ = JsonDocument.Parse(rawValue);
                normalizedValue = rawValue.Trim();
                return true;
            }
            catch (JsonException)
            {
                errorMessage = "Setting value must be valid JSON.";
                return false;
            }
        }

        errorMessage = $"Unsupported setting value type '{valueType}'.";
        return false;
    }

    internal static string CsvEscape(string value)
    {
        var safe = value;
        if (safe.Length > 0)
        {
            var trimmedStart = safe.TrimStart(' ', '\t', '\r', '\n');
            if (safe[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
                || (trimmedStart.Length > 0 && trimmedStart[0] is '=' or '+' or '-' or '@'))
            {
                safe = "'" + safe;
            }
        }

        return $"\"{safe.Replace("\"", "\"\"")}\"";
    }

    private sealed record UserSummary(Guid UserId, string DisplayName, string Email);
}
