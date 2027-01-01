using System.Data;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.Dashboard;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleService : ICoupleService
{
    private const int MaxPendingAdminDisconnectionRequestsLimit = 200;

    private readonly DatingWebDbContext _dbContext;
    private readonly CoupleDisconnectionOptions _disconnectionOptions;
    private readonly TimeProvider _timeProvider;
    private readonly INotificationWriter _notificationWriter;
    private readonly IAuditWriter _auditWriter;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly IFileStorageService? _fileStorageService;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly ILogger<CoupleService> _logger;

    public CoupleService(
        DatingWebDbContext dbContext,
        IOptions<CoupleDisconnectionOptions> disconnectionOptions,
        TimeProvider timeProvider,
        INotificationWriter notificationWriter,
        IAuditWriter auditWriter,
        ITransactionLockHelper transactionLockHelper,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        IFileStorageService? fileStorageService = null,
        IDbExceptionMapper? dbExceptionMapper = null,
        IAppSettingReader? appSettingReader = null,
        ILogger<CoupleService>? logger = null)
    {
        _dbContext = dbContext;
        _disconnectionOptions = disconnectionOptions.Value;
        _timeProvider = timeProvider;
        _notificationWriter = notificationWriter;
        _auditWriter = auditWriter;
        _transactionLockHelper = transactionLockHelper;
        _realtimeNotifier = realtimeNotifier;
        _fileStorageService = fileStorageService;
        _dbExceptionMapper = dbExceptionMapper ?? new DbExceptionMapper();
        _appSettingReader = appSettingReader;
        _logger = logger ?? NullLogger<CoupleService>.Instance;
    }

    public async Task<ApplicationResult<CurrentCoupleResponse>> GetCurrentAsync(Guid userId, CancellationToken cancellationToken)
    {
        var currentCouple = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
            where member.UserId == userId && member.Status == CoupleMemberStatus.Active && couple.Status == CoupleStatus.Active && !couple.IsDeleted
            select new { couple.Id, couple.DisplayName, couple.RelationshipStartDate, couple.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (currentCouple is null)
        {
            return ApplicationResult<CurrentCoupleResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleNotFound, CoupleDisconnectionMessages.ActiveCoupleNotFound);
        }

        var members = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join profile in _dbContext.UserProfiles.AsNoTracking() on member.UserId equals profile.UserId
            join avatarFile in _dbContext.Files.AsNoTracking() on profile.AvatarFileId equals avatarFile.Id into avatarJoin
            from avatar in avatarJoin.DefaultIfEmpty()
            where member.CoupleId == currentCouple.Id && member.Status == CoupleMemberStatus.Active
            orderby member.MemberRole descending
            select new CurrentCoupleMemberResponse(
                member.UserId,
                member.Nickname ?? profile.DisplayName,
                avatar == null || avatar.IsDeleted || avatar.Purpose != (byte)FilePurpose.Avatar || avatar.OwnerUserId != member.UserId
                    ? null
                    : $"/api/files/{avatar.Id}/content",
                member.MemberRole.ToString()))
            .ToArrayAsync(cancellationToken);

        var daysTogether = DaysTogetherCalculator.Calculate(currentCouple.RelationshipStartDate, _timeProvider);
        return ApplicationResult<CurrentCoupleResponse>.Success(new CurrentCoupleResponse(currentCouple.Id, currentCouple.DisplayName, currentCouple.RelationshipStartDate, daysTogether, currentCouple.Status.ToString(), members));
    }

    public async Task<ApplicationResult<PagedResult<CoupleHistorySummaryResponse>>> GetHistoryAsync(
        Guid userId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 100);

        var query = from member in _dbContext.CoupleMembers.AsNoTracking()
                    join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
                    where member.UserId == userId
                        && (couple.Status == CoupleStatus.Disconnected || couple.Status == CoupleStatus.Archived)
                        && !couple.IsDeleted
                    orderby couple.DisconnectedAt ?? couple.UpdatedAt ?? couple.CreatedAt descending
                    select couple;

        var totalItems = await query.CountAsync(cancellationToken);
        var couples = await query.ToPagedListAsync(page, size, totalItems, cancellationToken);

        var coupleIds = couples.Select(c => c.Id).ToList();
        var membersByCouple = new Dictionary<Guid, CurrentCoupleMemberResponse[]>();
        if (coupleIds.Count > 0)
        {
            var allMembers = await (
                from member in _dbContext.CoupleMembers.AsNoTracking()
                join profile in _dbContext.UserProfiles.AsNoTracking() on member.UserId equals profile.UserId
                join avatarFile in _dbContext.Files.AsNoTracking() on profile.AvatarFileId equals avatarFile.Id into avatarJoin
                from avatar in avatarJoin.DefaultIfEmpty()
                where coupleIds.Contains(member.CoupleId)
                orderby member.MemberRole descending
                select new
                {
                    member.CoupleId,
                    MemberResponse = new CurrentCoupleMemberResponse(
                        member.UserId,
                        member.Nickname ?? profile.DisplayName,
                        avatar != null && !avatar.IsDeleted && avatar.Purpose == (byte)FilePurpose.Avatar && avatar.OwnerUserId == member.UserId
                            ? $"/api/files/{avatar.Id}/content"
                            : null,
                        member.MemberRole.ToString())
                })
                .ToListAsync(cancellationToken);

            membersByCouple = allMembers
                .GroupBy(m => m.CoupleId)
                .ToDictionary(g => g.Key, g => g.Select(m => m.MemberResponse).ToArray());
        }

        var items = new List<CoupleHistorySummaryResponse>(couples.Count);
        foreach (var couple in couples)
        {
            var disconnectedAt = UtcDateTimeHelper.NormalizeUtc(couple.DisconnectedAt);
            var endDate = disconnectedAt.HasValue
                ? DateOnly.FromDateTime(disconnectedAt.Value)
                : DateOnly.FromDateTime(UtcDateTimeHelper.NormalizeUtc(couple.UpdatedAt ?? couple.CreatedAt));
            var daysTogether = DaysTogetherCalculator.Calculate(couple.RelationshipStartDate, endDate);

            membersByCouple.TryGetValue(couple.Id, out var coupleMembers);
            items.Add(new CoupleHistorySummaryResponse(
                couple.Id,
                couple.DisplayName,
                couple.RelationshipStartDate,
                disconnectedAt,
                daysTogether,
                couple.Status.ToString(),
                coupleMembers ?? []));
        }

        return ApplicationResult<PagedResult<CoupleHistorySummaryResponse>>.Success(
            PagedResult<CoupleHistorySummaryResponse>.Create(items, page, size, totalItems));
    }

    public async Task<ApplicationResult<CoupleDetailResponse>> GetByIdAsync(
        Guid userId,
        Guid coupleId,
        CancellationToken cancellationToken)
    {
        var isMember = await _dbContext.CoupleMembers.AsNoTracking()
            .AnyAsync(m => m.CoupleId == coupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return ApplicationResult<CoupleDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                CoupleDisconnectionMessages.CoupleNotFound);
        }

        var couple = await _dbContext.Couples.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == coupleId && !c.IsDeleted, cancellationToken);

        if (couple is null)
        {
            return ApplicationResult<CoupleDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                CoupleDisconnectionMessages.CoupleNotFound);
        }

        var members = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join profile in _dbContext.UserProfiles.AsNoTracking() on member.UserId equals profile.UserId
            join avatarFile in _dbContext.Files.AsNoTracking() on profile.AvatarFileId equals avatarFile.Id into avatarJoin
            from avatar in avatarJoin.DefaultIfEmpty()
            where member.CoupleId == coupleId
            orderby member.MemberRole descending
            select new CurrentCoupleMemberResponse(
                member.UserId,
                member.Nickname ?? profile.DisplayName,
                avatar != null && !avatar.IsDeleted && avatar.Purpose == (byte)FilePurpose.Avatar && avatar.OwnerUserId == member.UserId
                    ? $"/api/files/{avatar.Id}/content"
                    : null,
                member.MemberRole.ToString()))
            .ToArrayAsync(cancellationToken);

        var disconnectedAt = UtcDateTimeHelper.NormalizeUtc(couple.DisconnectedAt);
        var createdAt = UtcDateTimeHelper.NormalizeUtc(couple.CreatedAt);
        var endDate = disconnectedAt.HasValue
            ? DateOnly.FromDateTime(disconnectedAt.Value)
            : couple.Status == CoupleStatus.Archived
                ? DateOnly.FromDateTime(UtcDateTimeHelper.NormalizeUtc(couple.UpdatedAt ?? couple.CreatedAt))
                : DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

        var daysTogether = DaysTogetherCalculator.Calculate(couple.RelationshipStartDate, endDate);

        return ApplicationResult<CoupleDetailResponse>.Success(new CoupleDetailResponse(
            couple.Id,
            couple.DisplayName,
            couple.RelationshipStartDate,
            disconnectedAt,
            daysTogether,
            couple.Status.ToString(),
            createdAt,
            members));
    }

    public async Task<ApplicationResult<PagedResult<CoupleDisconnectionRequestResponse>>> GetDisconnectionRequestsAsync(
        Guid userId,
        Guid coupleId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var isMember = await _dbContext.CoupleMembers.AsNoTracking()
            .AnyAsync(m => m.CoupleId == coupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return ApplicationResult<PagedResult<CoupleDisconnectionRequestResponse>>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                CoupleDisconnectionMessages.CoupleNotFound);
        }

        var page = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 100);

        var query = _dbContext.CoupleDisconnectionRequests.AsNoTracking()
            .Where(r => r.CoupleId == coupleId)
            .OrderByDescending(r => r.CreatedAt);

        var totalItems = await query.CountAsync(cancellationToken);
        var requests = await query.ToPagedListAsync(page, size, totalItems, cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var responses = await ToResponsesAsync(requests, userId, now, cancellationToken);

        return ApplicationResult<PagedResult<CoupleDisconnectionRequestResponse>>.Success(
            PagedResult<CoupleDisconnectionRequestResponse>.Create(responses, page, size, totalItems));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> GetCurrentDisconnectionRequestAsync(Guid userId, CancellationToken cancellationToken)
    {
        var context = await GetActiveCoupleContextAsync(userId, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleNotFound, CoupleDisconnectionMessages.ActiveCoupleNotFound);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // G02-L2-F04: Initial read must be AsNoTracking so ChangeTracker does not retain stale entity/RowVersion before lock
        var request = await _dbContext.CoupleDisconnectionRequests
            .AsNoTracking()
            .Where(candidate => candidate.CoupleId == context.Value.CoupleId && candidate.IsOpen)
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        // Inline check expiry: if expired, transition request atomically
        if (request.ExpiresAt.HasValue && now >= request.ExpiresAt.Value
            && (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                || request.Status == CoupleDisconnectionRequestStatus.PartnerRejected))
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await _transactionLockHelper.AcquireCoupleLockAsync(context.Value.CoupleId, cancellationToken);

            _dbContext.ChangeTracker.Clear();
            var freshRequest = await _dbContext.CoupleDisconnectionRequests
                .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken);

            if (freshRequest is not null && freshRequest.IsOpen
                && freshRequest.ExpiresAt.HasValue && now >= freshRequest.ExpiresAt.Value
                && (freshRequest.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                    || freshRequest.Status == CoupleDisconnectionRequestStatus.PartnerRejected))
            {
                await ExpireRequestInlineAsync(freshRequest, now, cancellationToken);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, userId, now, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> CreateDisconnectionRequestAsync(Guid userId, CreateCoupleDisconnectionRequest command, CancellationToken cancellationToken)
    {
        var reasonFailure = ValidateReason(command.Reason);
        if (reasonFailure is not null) return reasonFailure;

        // G02-L2-F01: Lookup active CoupleId minimally outside transaction before acquiring couple lock
        var activeCoupleLookup = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == CoupleMemberStatus.Active)
            .Select(m => new { m.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (activeCoupleLookup is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                CoupleDisconnectionMessages.ActiveCoupleNotFound);
        }

        IDbContextTransaction? transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        CoupleDisconnectionRequest? createdRequest = null;
        Guid createdCoupleId = Guid.Empty;
        Guid createdPartnerUserId = Guid.Empty;
        DateTime createdAt = default;

        try
        {
            await _transactionLockHelper.AcquireCoupleLockAsync(activeCoupleLookup.CoupleId, cancellationToken);

            // Re-verify active couple context under couple lock
            var context = await GetActiveCoupleContextAsync(userId, cancellationToken);
            if (context is null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.CoupleNotFound,
                    CoupleDisconnectionMessages.ActiveCoupleNotFound);
            }

            // G02-L3-F01: Ensure active couple context matches the locked couple ID
            if (context.Value.CoupleId != activeCoupleLookup.CoupleId)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.CommonConflict,
                    "Active couple changed during lock acquisition.");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;

            // G02-05: Process eligible expired requests under couple lock BEFORE checking IsOpen.
            // Commit inline expiry in its own committed step so subsequent early failures (e.g. cooldown)
            // or exceptions cannot roll back the expired state.
            var openExpiredRequest = await _dbContext.CoupleDisconnectionRequests
                .Where(r => r.CoupleId == context.Value.CoupleId
                    && r.IsOpen
                    && r.ExpiresAt.HasValue
                    && now >= r.ExpiresAt.Value
                    && (r.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                        || r.Status == CoupleDisconnectionRequestStatus.PartnerRejected))
                .FirstOrDefaultAsync(cancellationToken);

            if (openExpiredRequest is not null)
            {
                await ExpireRequestInlineAsync(openExpiredRequest, now, cancellationToken);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                await transaction.DisposeAsync();
                transaction = null;

                transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                await _transactionLockHelper.AcquireCoupleLockAsync(activeCoupleLookup.CoupleId, cancellationToken);

                context = await GetActiveCoupleContextAsync(userId, cancellationToken);
                if (context is null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.CoupleNotFound,
                        CoupleDisconnectionMessages.ActiveCoupleNotFound);
                }

                if (context.Value.CoupleId != activeCoupleLookup.CoupleId)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.CommonConflict,
                        "Active couple changed during lock acquisition.");
                }

                now = _timeProvider.GetUtcNow().UtcDateTime;
            }

            // Check Cooldown after AdminRejected for this requester in this couple
            var adminRejectCooldownDays = await GetAdminRejectCooldownDaysAsync(cancellationToken);
            var cooldownCutoff = now.AddDays(-adminRejectCooldownDays);
            var recentAdminReject = await _dbContext.CoupleDisconnectionRequests
                .Where(r => r.CoupleId == context.Value.CoupleId
                    && r.RequestedByUserId == userId
                    && r.Status == CoupleDisconnectionRequestStatus.AdminRejected
                    && r.AdminReviewedAt.HasValue
                    && r.AdminReviewedAt.Value > cooldownCutoff)
                .OrderByDescending(r => r.AdminReviewedAt)
                .FirstOrDefaultAsync(cancellationToken);

            if (recentAdminReject != null && recentAdminReject.AdminReviewedAt.HasValue)
            {
                var nextAllowedAt = UtcDateTimeHelper.NormalizeUtc(recentAdminReject.AdminReviewedAt.Value)
                    .AddDays(adminRejectCooldownDays);
                await transaction.RollbackAsync(CancellationToken.None);
                return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.CoupleDisconnectionCooldownActive,
                    CoupleDisconnectionMessages.CooldownActive,
                    details: new Dictionary<string, object> { ["nextAllowedAt"] = nextAllowedAt.ToString("o") });
            }

            var hasOpenRequest = await _dbContext.CoupleDisconnectionRequests.AnyAsync(
                candidate => candidate.CoupleId == context.Value.CoupleId && candidate.IsOpen,
                cancellationToken);

            if (hasOpenRequest)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.CoupleDisconnectionRequestAlreadyPending,
                    CoupleDisconnectionMessages.RequestAlreadyPending);
            }

            var partnerResponseHours = await GetPartnerResponseHoursAsync(cancellationToken);
            var requestExpiryDays = await GetRequestExpiryDaysAsync(cancellationToken);
            var partnerDeadlineAt = now.AddHours(partnerResponseHours);
            var expiresAt = now.AddDays(requestExpiryDays);

            var request = CoupleDisconnectionRequest.Create(
                context.Value.CoupleId,
                userId,
                command.Reason.Trim(),
                now,
                partnerDeadlineAt,
                expiresAt);

            _dbContext.CoupleDisconnectionRequests.Add(request);

            var eventId = Guid.NewGuid();
            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Disconnect.Requested",
                new[]
                {
                    new NotificationDispatchItem(
                        context.Value.PartnerUserId,
                        1,
                        "Couple cancellation requested",
                        "Your partner has requested to cancel the couple relationship.",
                        $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{context.Value.CoupleId}\"}}")
                },
                cancellationToken);

            _auditWriter.Stage(
                userId,
                "Couple.DisconnectionRequest.Created",
                "CoupleDisconnectionRequest",
                request.Id,
                null,
                System.Text.Json.JsonSerializer.Serialize(new { CoupleId = context.Value.CoupleId, Reason = command.Reason.Trim() }),
                eventId);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await transaction.DisposeAsync();
            transaction = null;

            createdRequest = request;
            createdCoupleId = context.Value.CoupleId;
            createdPartnerUserId = context.Value.PartnerUserId;
            createdAt = now;
        }
        catch (OperationCanceledException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            return MapExceptionFailure<CoupleDisconnectionRequestResponse>(ex);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        await _realtimeNotifier.NotifyEventsAsync(
            [createdPartnerUserId],
            [RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged],
            new { requestId = createdRequest.Id, coupleId = createdCoupleId },
            CancellationToken.None);

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(
            await ToResponseAsync(createdRequest, userId, createdAt, cancellationToken),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> RespondToDisconnectionRequestAsync(
        Guid userId,
        Guid requestId,
        RespondToCoupleDisconnectionRequest command,
        CancellationToken cancellationToken)
    {
        var reasonFailure = ValidateReason(command.Reason);
        if (reasonFailure is not null) return reasonFailure;

        var lookup = await _dbContext.CoupleDisconnectionRequests
            .AsNoTracking()
            .Where(candidate => candidate.Id == requestId)
            .Select(candidate => new { candidate.Id, candidate.CoupleId })
            .SingleOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await _transactionLockHelper.AcquireCoupleLockAsync(lookup.CoupleId, cancellationToken);

        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        // G02-L2-F05: Check visibility/membership to distinguish outsider vs member/former member
        var isMemberOrFormerMember = await _dbContext.CoupleMembers
            .AnyAsync(candidate => candidate.CoupleId == request.CoupleId && candidate.UserId == userId, cancellationToken);
        if (!isMemberOrFormerMember)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleDisconnectionRequestNotFound,
                CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.RequestedByUserId == userId)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.CoupleDisconnectionRequestResponderOnly,
                CoupleDisconnectionMessages.RequestResponderOnly);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // G02-L3-F02: Check Expiry at command execution for eligible open requests (PendingPartnerApproval OR PartnerRejected)
        // MUST execute BEFORE checking request.Status != PendingPartnerApproval so expired PartnerRejected requests expire inline
        if (request.IsOpen && request.ExpiresAt.HasValue && now >= request.ExpiresAt.Value
            && (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                || request.Status == CoupleDisconnectionRequestStatus.PartnerRejected))
        {
            await ExpireRequestInlineAsync(request, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestNotPending,
                CoupleDisconnectionMessages.RequestExpired);
        }

        // If request is not pending partner approval (e.g. PartnerRejected not expired, or already approved/terminal), return 409 Conflict
        if (request.Status != CoupleDisconnectionRequestStatus.PendingPartnerApproval)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestNotPending,
                CoupleDisconnectionMessages.RequestNotPending);
        }

        var isMember = await IsActiveMemberAsync(request.CoupleId, userId, cancellationToken);
        if (!isMember)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestNotPending,
                CoupleDisconnectionMessages.RequestNotPending);
        }

        request.Respond(userId, command.Reason.Trim(), command.Approve, now);

        var eventId = Guid.NewGuid();

        if (command.Approve)
        {
            var disconnectFailure = await DisconnectCoupleAsync(request.CoupleId, now, cancellationToken);
            if (disconnectFailure is not null) return disconnectFailure;

            // Cancel any pending invitations involving either partner
            await CancelPendingInvitationsForCoupleMembersAsync(request.CoupleId, now, cancellationToken);

            _auditWriter.Stage(
                userId,
                "Couple.DisconnectionRequest.PartnerApproved",
                "CoupleDisconnectionRequest",
                request.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PendingPartnerApproval", IsOpen = true }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PartnerApproved", IsOpen = false, Reason = command.Reason.Trim() }),
                eventId);
        }
        else
        {
            _auditWriter.Stage(
                userId,
                "Couple.DisconnectionRequest.PartnerRejected",
                "CoupleDisconnectionRequest",
                request.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PendingPartnerApproval", IsOpen = true }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PartnerRejected", IsOpen = true, Reason = command.Reason.Trim() }),
                eventId);
        }

        await _notificationWriter.StageEventNotificationsAsync(
            eventId,
            "Disconnect.PartnerResponded",
            new[]
            {
                new NotificationDispatchItem(
                    request.RequestedByUserId,
                    1,
                    command.Approve ? "Partner approved cancellation" : "Partner declined cancellation",
                    command.Approve
                        ? "Your partner has approved the couple cancellation request. The couple is now disconnected."
                        : "Your partner has declined the couple cancellation request.",
                    $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{request.CoupleId}\",\"approved\":{command.Approve.ToString().ToLowerInvariant()}}}")
            },
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        IReadOnlyCollection<string> realtimeEvents = command.Approve
            ? [RealtimeCoupleEvents.CoupleStateChanged, RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged]
            : [RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged];
        await _realtimeNotifier.NotifyEventsAsync(
            [request.RequestedByUserId, userId],
            realtimeEvents,
            new { requestId = request.Id, coupleId = request.CoupleId, approved = command.Approve },
            CancellationToken.None);

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, userId, now, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> EscalateDisconnectionRequestAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        var lookup = await _dbContext.CoupleDisconnectionRequests
            .AsNoTracking()
            .Where(candidate => candidate.Id == requestId)
            .Select(candidate => new { candidate.Id, candidate.CoupleId })
            .SingleOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await _transactionLockHelper.AcquireCoupleLockAsync(lookup.CoupleId, cancellationToken);

        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        // G02-L2-F05: Check visibility/membership to distinguish outsider vs member/former member
        var isMemberOrFormerMember = await _dbContext.CoupleMembers
            .AnyAsync(candidate => candidate.CoupleId == request.CoupleId && candidate.UserId == userId, cancellationToken);
        if (!isMemberOrFormerMember)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleDisconnectionRequestNotFound,
                CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.RequestedByUserId != userId)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.CoupleDisconnectionRequestRequesterOnly,
                CoupleDisconnectionMessages.RequestRequesterOnly);
        }

        // If request is not escalatable (e.g. already approved/terminal), return 409 Conflict
        if (request.Status != CoupleDisconnectionRequestStatus.PendingPartnerApproval
            && request.Status != CoupleDisconnectionRequestStatus.PartnerRejected)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestNotEscalatable,
                CoupleDisconnectionMessages.RequestNotEscalatable);
        }

        var isMember = await IsActiveMemberAsync(request.CoupleId, userId, cancellationToken);
        if (!isMember)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestNotEscalatable,
                CoupleDisconnectionMessages.RequestNotEscalatable);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Check Expiry at command execution
        if (request.IsOpen && request.ExpiresAt.HasValue && now >= request.ExpiresAt.Value
            && (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                || request.Status == CoupleDisconnectionRequestStatus.PartnerRejected))
        {
            await ExpireRequestInlineAsync(request, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestNotEscalatable,
                CoupleDisconnectionMessages.RequestExpired);
        }

        var isRejectedByPartner = request.Status == CoupleDisconnectionRequestStatus.PartnerRejected;
        var responseDeadlinePassed = false;
        if (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval)
        {
            if (request.PartnerDeadlineAt.HasValue)
            {
                responseDeadlinePassed = now >= request.PartnerDeadlineAt.Value;
            }
            else
            {
                var partnerResponseHours = await GetPartnerResponseHoursAsync(cancellationToken);
                responseDeadlinePassed = request.CreatedAt <= now.AddHours(-partnerResponseHours);
            }
        }

        if (!isRejectedByPartner && !responseDeadlinePassed)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectionRequestNotEscalatable, CoupleDisconnectionMessages.RequestNotEscalatable);
        }

        request.EscalateToAdmin();

        var partnerUserId = await GetPartnerUserIdAsync(request.CoupleId, userId, cancellationToken);
        var eventId = Guid.NewGuid();

        if (partnerUserId.HasValue)
        {
            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Disconnect.Escalated",
                new[]
                {
                    new NotificationDispatchItem(
                        partnerUserId.Value,
                        1,
                        "Couple cancellation escalated",
                        "The couple cancellation request has been escalated for administrator review.",
                        $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{request.CoupleId}\"}}")
                },
                cancellationToken);
        }

        _auditWriter.Stage(
            userId,
            "Couple.DisconnectionRequest.Escalated",
            "CoupleDisconnectionRequest",
            request.Id,
            System.Text.Json.JsonSerializer.Serialize(new { Status = isRejectedByPartner ? "PartnerRejected" : "PendingPartnerApproval" }),
            System.Text.Json.JsonSerializer.Serialize(new { Status = "PendingAdminReview", IsOpen = true }),
            eventId);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (partnerUserId.HasValue)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [partnerUserId.Value],
                [RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged],
                new { requestId = request.Id, coupleId = request.CoupleId },
                CancellationToken.None);
        }

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, userId, now, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> WithdrawDisconnectionRequestAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        var lookup = await _dbContext.CoupleDisconnectionRequests
            .AsNoTracking()
            .Where(candidate => candidate.Id == requestId)
            .Select(candidate => new { candidate.Id, candidate.CoupleId })
            .SingleOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await _transactionLockHelper.AcquireCoupleLockAsync(lookup.CoupleId, cancellationToken);

        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        // G02-L2-F05: Check visibility/membership according to D02: distinguish outsider vs member/former member
        var isMemberOrFormerMember = await _dbContext.CoupleMembers
            .AnyAsync(candidate => candidate.CoupleId == request.CoupleId && candidate.UserId == userId, cancellationToken);
        if (!isMemberOrFormerMember)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleDisconnectionRequestNotFound,
                CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.RequestedByUserId != userId)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.CoupleDisconnectionRequestRequesterOnly,
                CoupleDisconnectionMessages.RequestWithdrawRequesterOnly);
        }

        // Delivery contract §4.6 & D01: If racing with PartnerApprove / AdminApprove (approved/disconnected), return 409 COMMON_CONFLICT
        if (request.Status == CoupleDisconnectionRequestStatus.PartnerApproved
            || request.Status == CoupleDisconnectionRequestStatus.AdminApproved)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                CoupleDisconnectionMessages.RequestWithdrawNotAllowed);
        }

        if (!request.IsUnresolved)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionWithdrawNotAllowed,
                CoupleDisconnectionMessages.RequestWithdrawNotAllowed);
        }

        var isMember = await IsActiveMemberAsync(request.CoupleId, userId, cancellationToken);
        if (!isMember)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                CoupleDisconnectionMessages.RequestWithdrawNotAllowed);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Check Expiry at command execution
        if (request.IsOpen && request.ExpiresAt.HasValue && now >= request.ExpiresAt.Value
            && (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                || request.Status == CoupleDisconnectionRequestStatus.PartnerRejected))
        {
            await ExpireRequestInlineAsync(request, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionWithdrawNotAllowed,
                CoupleDisconnectionMessages.RequestWithdrawNotAllowed);
        }

        if (!request.IsUnresolved)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionWithdrawNotAllowed,
                CoupleDisconnectionMessages.RequestWithdrawNotAllowed);
        }

        var previousStatus = request.Status.ToString();
        request.Withdraw(now);

        var partnerUserId = await GetPartnerUserIdAsync(request.CoupleId, userId, cancellationToken);
        var eventId = Guid.NewGuid();

        if (partnerUserId.HasValue)
        {
            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Disconnect.Withdrawn",
                new[]
                {
                    new NotificationDispatchItem(
                        partnerUserId.Value,
                        1,
                        "Couple cancellation withdrawn",
                        "The couple cancellation request was withdrawn by the requester.",
                        $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{request.CoupleId}\"}}")
                },
                cancellationToken);
        }

        _auditWriter.Stage(
            userId,
            "Couple.DisconnectionRequest.Withdrawn",
            "CoupleDisconnectionRequest",
            request.Id,
            System.Text.Json.JsonSerializer.Serialize(new { Status = previousStatus, IsOpen = true }),
            System.Text.Json.JsonSerializer.Serialize(new { Status = "Withdrawn", IsOpen = false }),
            eventId);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (partnerUserId.HasValue)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [partnerUserId.Value],
                [RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged],
                new { requestId = request.Id, coupleId = request.CoupleId },
                CancellationToken.None);
        }

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, userId, now, cancellationToken));
    }

    public async Task<ApplicationResult<IReadOnlyList<CoupleDisconnectionRequestResponse>>> GetPendingAdminDisconnectionRequestsAsync(CancellationToken cancellationToken)
    {
        var requests = await _dbContext.CoupleDisconnectionRequests.AsNoTracking()
            .Where(request => request.Status == CoupleDisconnectionRequestStatus.PendingAdminReview && request.IsOpen)
            .OrderBy(request => request.CreatedAt)
            .ThenBy(request => request.Id)
            .Take(MaxPendingAdminDisconnectionRequestsLimit)
            .ToArrayAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var responses = await ToResponsesAsync(requests, Guid.Empty, now, cancellationToken);
        return ApplicationResult<IReadOnlyList<CoupleDisconnectionRequestResponse>>.Success(responses);
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> ReviewDisconnectionRequestByAdminAsync(
        Guid adminUserId,
        Guid requestId,
        ReviewCoupleDisconnectionRequestByAdmin command,
        CancellationToken cancellationToken)
    {
        var reasonFailure = ValidateReason(command.Reason);
        if (reasonFailure is not null) return reasonFailure;

        var lookup = await _dbContext.CoupleDisconnectionRequests
            .AsNoTracking()
            .Where(candidate => candidate.Id == requestId)
            .Select(candidate => new { candidate.Id, candidate.CoupleId })
            .SingleOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await _transactionLockHelper.AcquireCoupleLockAsync(lookup.CoupleId, cancellationToken);

        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.Status != CoupleDisconnectionRequestStatus.PendingAdminReview)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectionRequestNotUnderAdminReview, CoupleDisconnectionMessages.RequestNotUnderAdminReview);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        request.ReviewByAdmin(adminUserId, command.Reason.Trim(), command.Approve, now);

        var eventId = Guid.NewGuid();

        if (command.Approve)
        {
            var disconnectFailure = await DisconnectCoupleAsync(request.CoupleId, now, cancellationToken);
            if (disconnectFailure is not null) return disconnectFailure;

            await CancelPendingInvitationsForCoupleMembersAsync(request.CoupleId, now, cancellationToken);

            _auditWriter.Stage(
                adminUserId,
                "Couple.DisconnectionRequest.AdminApproved",
                "CoupleDisconnectionRequest",
                request.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PendingAdminReview", IsOpen = true }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "AdminApproved", IsOpen = false, Reason = command.Reason.Trim() }),
                eventId);
        }
        else
        {
            var adminRejectCooldownDays = await GetAdminRejectCooldownDaysAsync(cancellationToken);
            _auditWriter.Stage(
                adminUserId,
                "Couple.DisconnectionRequest.AdminRejected",
                "CoupleDisconnectionRequest",
                request.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PendingAdminReview", IsOpen = true }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "AdminRejected", IsOpen = false, Reason = command.Reason.Trim(), CooldownUntil = now.AddDays(adminRejectCooldownDays) }),
                eventId);
        }

        var memberUserIds = await _dbContext.CoupleMembers
            .Where(m => m.CoupleId == request.CoupleId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var notificationItems = memberUserIds.Select(mUserId => new NotificationDispatchItem(
            mUserId,
            1,
            command.Approve ? "Admin approved couple cancellation" : "Admin rejected couple cancellation",
            command.Approve
                ? "An administrator reviewed and approved the couple cancellation request. The couple is now disconnected."
                : "An administrator reviewed and declined the couple cancellation request.",
            $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{request.CoupleId}\",\"approved\":{command.Approve.ToString().ToLowerInvariant()}}}"
        )).ToList();

        await _notificationWriter.StageEventNotificationsAsync(
            eventId,
            "Disconnect.AdminDecided",
            notificationItems,
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        IReadOnlyCollection<string> realtimeEvents = command.Approve
            ? [RealtimeCoupleEvents.CoupleStateChanged, RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged]
            : [RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged];
        await _realtimeNotifier.NotifyEventsAsync(
            memberUserIds,
            realtimeEvents,
            new { requestId = request.Id, coupleId = request.CoupleId, approved = command.Approve },
            CancellationToken.None);

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, adminUserId, now, cancellationToken));
    }

    private ApplicationResult<CoupleDisconnectionRequestResponse>? ValidateReason(string? reason)
    {
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < _disconnectionOptions.MinReasonLength)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.ValidationError, ErrorCodes.ValidationMinLength, CoupleDisconnectionMessages.ReasonTooShort);
        }

        if (trimmedReason.Length > _disconnectionOptions.MaxReasonLength)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.ValidationError, ErrorCodes.ValidationMaxLength, CoupleDisconnectionMessages.ReasonTooLong);
        }

        return null;
    }

    private async Task<(Guid CoupleId, Guid PartnerUserId)?> GetActiveCoupleContextAsync(Guid userId, CancellationToken cancellationToken)
    {
        var member = await _dbContext.CoupleMembers.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.UserId == userId && candidate.Status == CoupleMemberStatus.Active, cancellationToken);
        if (member is null) return null;
        var isActiveCouple = await _dbContext.Couples.AsNoTracking().AnyAsync(candidate => candidate.Id == member.CoupleId && candidate.Status == CoupleStatus.Active && !candidate.IsDeleted, cancellationToken);
        if (!isActiveCouple) return null;
        var partnerUserId = await _dbContext.CoupleMembers.AsNoTracking().Where(candidate => candidate.CoupleId == member.CoupleId && candidate.Status == CoupleMemberStatus.Active && candidate.UserId != userId).Select(candidate => candidate.UserId).SingleOrDefaultAsync(cancellationToken);
        return partnerUserId == Guid.Empty ? null : (member.CoupleId, partnerUserId);
    }

    private async Task<Guid?> GetPartnerUserIdAsync(Guid coupleId, Guid userId, CancellationToken cancellationToken)
    {
        var partnerId = await _dbContext.CoupleMembers.AsNoTracking()
            .Where(candidate => candidate.CoupleId == coupleId && candidate.UserId != userId)
            .Select(candidate => candidate.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        return partnerId == Guid.Empty ? null : partnerId;
    }

    private Task<bool> IsActiveMemberAsync(Guid coupleId, Guid userId, CancellationToken cancellationToken) =>
        _dbContext.CoupleMembers.AnyAsync(candidate => candidate.CoupleId == coupleId && candidate.UserId == userId && candidate.Status == CoupleMemberStatus.Active, cancellationToken);

    private async Task<ApplicationResult<CoupleDisconnectionRequestResponse>?> DisconnectCoupleAsync(Guid coupleId, DateTime now, CancellationToken cancellationToken)
    {
        var couple = await _dbContext.Couples.SingleOrDefaultAsync(candidate => candidate.Id == coupleId && !candidate.IsDeleted, cancellationToken);
        if (couple is null || couple.Status != CoupleStatus.Active)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleNotActive, CoupleDisconnectionMessages.CoupleNotActive);
        }

        var members = await _dbContext.CoupleMembers.Where(candidate => candidate.CoupleId == couple.Id && candidate.Status == CoupleMemberStatus.Active).ToArrayAsync(cancellationToken);
        couple.Disconnect(now);
        foreach (var member in members) member.Leave(now);

        var openHeroSyncRequests = await _dbContext.CoupleHeroSyncRequests
            .Where(sr => sr.CoupleId == couple.Id && sr.Status == CoupleHeroSyncRequestStatus.Pending)
            .ToListAsync(cancellationToken);
        foreach (var openHeroSync in openHeroSyncRequests)
        {
            openHeroSync.Supersede(now);
        }

        return null;
    }

    private async Task CancelPendingInvitationsForCoupleMembersAsync(Guid coupleId, DateTime now, CancellationToken cancellationToken)
    {
        var memberUserIds = await _dbContext.CoupleMembers
            .Where(m => m.CoupleId == coupleId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var pendingInvitations = await _dbContext.CoupleInvitations
            .Where(i => i.Status == CoupleInvitationStatus.Pending
                && (memberUserIds.Contains(i.SenderUserId) || (i.ReceiverUserId.HasValue && memberUserIds.Contains(i.ReceiverUserId.Value))))
            .ToListAsync(cancellationToken);

        foreach (var invitation in pendingInvitations)
        {
            invitation.Cancel(now);

            var eventId = Guid.NewGuid();
            var dispatchItems = new List<NotificationDispatchItem>();
            var dataJson = $"{{\"invitationId\":\"{invitation.Id}\"}}";

            if (invitation.ReceiverUserId.HasValue && !memberUserIds.Contains(invitation.ReceiverUserId.Value))
            {
                dispatchItems.Add(new NotificationDispatchItem(
                    invitation.ReceiverUserId.Value,
                    1,
                    "Couple invitation cancelled",
                    "The couple invitation sent to you was cancelled.",
                    dataJson));
            }

            if (!memberUserIds.Contains(invitation.SenderUserId))
            {
                dispatchItems.Add(new NotificationDispatchItem(
                    invitation.SenderUserId,
                    1,
                    "Couple invitation cancelled",
                    "Your couple invitation was cancelled because one of the users is no longer available.",
                    dataJson));
            }

            if (dispatchItems.Count > 0)
            {
                await _notificationWriter.StageEventNotificationsAsync(
                    eventId,
                    "Invitation.Cancelled",
                    dispatchItems,
                    cancellationToken);
            }

            _auditWriter.Stage(
                null,
                "Couple.Invitation.Cancelled",
                "CoupleInvitation",
                invitation.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending" }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Cancelled" }),
                eventId);
        }
    }

    private Task<int> GetPartnerResponseHoursAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetIntAsync(
                AppSettingKeys.CoupleDisconnectionPartnerResponseHours,
                _disconnectionOptions.PartnerResponseHours,
                min: 1,
                max: 720,
                cancellationToken: cancellationToken)
            : Task.FromResult(_disconnectionOptions.PartnerResponseHours);
    }

    private Task<int> GetRequestExpiryDaysAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetIntAsync(
                AppSettingKeys.CoupleDisconnectionRequestExpiryDays,
                _disconnectionOptions.RequestExpiryDays,
                min: 1,
                max: 90,
                cancellationToken: cancellationToken)
            : Task.FromResult(_disconnectionOptions.RequestExpiryDays);
    }

    private Task<int> GetAdminRejectCooldownDaysAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetIntAsync(
                AppSettingKeys.CoupleDisconnectionAdminRejectCooldownDays,
                _disconnectionOptions.AdminRejectCooldownDays,
                min: 1,
                max: 30,
                cancellationToken: cancellationToken)
            : Task.FromResult(_disconnectionOptions.AdminRejectCooldownDays);
    }

    private async Task ExpireRequestInlineAsync(CoupleDisconnectionRequest request, DateTime now, CancellationToken cancellationToken)
    {
        request.Expire(now);

        var memberUserIds = await _dbContext.CoupleMembers
            .Where(m => m.CoupleId == request.CoupleId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var requestExpiryDays = await GetRequestExpiryDaysAsync(cancellationToken);
        var dayUnit = requestExpiryDays == 1 ? "day" : "days";
        var eventId = Guid.NewGuid();
        var notificationItems = memberUserIds.Select(mUserId => new NotificationDispatchItem(
            mUserId,
            1,
            "Couple cancellation request expired",
            $"The couple cancellation request has expired after {requestExpiryDays} {dayUnit} without response or escalation.",
            $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{request.CoupleId}\"}}"
        )).ToList();

        await _notificationWriter.StageEventNotificationsAsync(
            eventId,
            "Disconnect.Expired",
            notificationItems,
            cancellationToken);

        _auditWriter.Stage(
            null,
            "Couple.DisconnectionRequest.Expired",
            "CoupleDisconnectionRequest",
            request.Id,
            System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending", IsOpen = true }),
            System.Text.Json.JsonSerializer.Serialize(new { Status = "Expired", IsOpen = false }),
            eventId);
    }

    private async Task<List<CoupleDisconnectionRequestResponse>> ToResponsesAsync(
        IReadOnlyList<CoupleDisconnectionRequest> requests,
        Guid currentUserId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            return new List<CoupleDisconnectionRequestResponse>(0);
        }

        var requesterIds = requests.Select(r => r.RequestedByUserId).Distinct().ToArray();
        var displayNamesByUserId = await _dbContext.UserProfiles
            .AsNoTracking()
            .Where(profile => requesterIds.Contains(profile.UserId))
            .ToDictionaryAsync(profile => profile.UserId, profile => profile.DisplayName, cancellationToken);

        var partnerResponseHours = requests.Any(req =>
            req.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval && !req.PartnerDeadlineAt.HasValue)
            ? await GetPartnerResponseHoursAsync(cancellationToken)
            : _disconnectionOptions.PartnerResponseHours;

        return requests
            .Select(req => MapDisconnectionRequestResponse(
                req,
                displayNamesByUserId.TryGetValue(req.RequestedByUserId, out var name) ? name : string.Empty,
                currentUserId,
                now,
                partnerResponseHours))
            .ToList();
    }

    private async Task<CoupleDisconnectionRequestResponse> ToResponseAsync(
        CoupleDisconnectionRequest request,
        Guid currentUserId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var requesterDisplayName = await _dbContext.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserId == request.RequestedByUserId)
            .Select(profile => profile.DisplayName)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

        var partnerResponseHours = request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval && !request.PartnerDeadlineAt.HasValue
            ? await GetPartnerResponseHoursAsync(cancellationToken)
            : _disconnectionOptions.PartnerResponseHours;

        return MapDisconnectionRequestResponse(request, requesterDisplayName, currentUserId, now, partnerResponseHours);
    }

    private static CoupleDisconnectionRequestResponse MapDisconnectionRequestResponse(
        CoupleDisconnectionRequest request,
        string requesterDisplayName,
        Guid currentUserId,
        DateTime now,
        int partnerResponseHours)
    {
        var isNotExpired = !request.ExpiresAt.HasValue || now < request.ExpiresAt.Value;
        var canWithdraw = request.RequestedByUserId == currentUserId
            && request.IsUnresolved
            && isNotExpired;
        var canEscalate = request.RequestedByUserId == currentUserId
            && isNotExpired
            && (request.Status == CoupleDisconnectionRequestStatus.PartnerRejected
                || (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                    && (request.PartnerDeadlineAt.HasValue
                        ? now >= request.PartnerDeadlineAt.Value
                        : request.CreatedAt <= now.AddHours(-partnerResponseHours))));

        var expiresAt = request.Status == CoupleDisconnectionRequestStatus.PendingAdminReview
            ? null
            : UtcDateTimeHelper.NormalizeUtc(request.ExpiresAt);
        var rowVersion = request.RowVersion != null && request.RowVersion.Length > 0 ? Convert.ToBase64String(request.RowVersion) : null;

        return new CoupleDisconnectionRequestResponse(
            request.Id,
            request.CoupleId,
            request.RequestedByUserId,
            requesterDisplayName,
            request.RequestReason,
            request.RespondedByUserId,
            request.PartnerReason,
            request.AdminReviewedByUserId,
            request.AdminDecisionReason,
            request.Status.ToString(),
            UtcDateTimeHelper.NormalizeUtc(request.CreatedAt),
            UtcDateTimeHelper.NormalizeUtc(request.RespondedAt),
            UtcDateTimeHelper.NormalizeUtc(request.AdminReviewedAt),
            UtcDateTimeHelper.NormalizeUtc(request.PartnerDeadlineAt),
            expiresAt,
            canWithdraw,
            canEscalate,
            rowVersion);
    }

    private sealed record HeroMutationOutcome(
        CoupleHeroBackgroundStateResponse State,
        Guid[] RealtimeTargets,
        string[] EventTypes,
        object? Payload);

    public async Task<ApplicationResult<CoupleHeroBackgroundStateResponse>> SetHeroBackgroundAsync(
        Guid userId,
        SetCoupleHeroBackgroundRequest request,
        CancellationToken cancellationToken)
    {
        if (request.FileId == Guid.Empty)
        {
            return ApplicationResult<CoupleHeroBackgroundStateResponse>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.FileAttachInvalidProvenance,
                "fileId cannot be an empty GUID.",
                "fileId");
        }

        return await ExecuteActiveCoupleHeroMutationAsync(
            userId,
            async (coupleContext, userMember, ct) =>
            {
                var (coupleId, partnerUserId) = coupleContext;

                if (_fileStorageService is not null)
                {
                    try
                    {
                        await _fileStorageService.ValidateFileOwnershipAndPurposeAsync(
                            request.FileId,
                            FilePurpose.CoupleHeroBackground,
                            userId,
                            ct);
                    }
                    catch (FileOperationException ex)
                    {
                        return ex.ToFailure<HeroMutationOutcome>();
                    }
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;

                var openSyncRequests = await _dbContext.CoupleHeroSyncRequests
                    .Where(r => r.CoupleId == coupleId && r.Status == CoupleHeroSyncRequestStatus.Pending)
                    .ToListAsync(ct);

                foreach (var open in openSyncRequests)
                {
                    open.Supersede(now);
                }

                var syncRequest = CoupleHeroSyncRequest.Create(coupleId, userId, partnerUserId, request.FileId, now);
                _dbContext.CoupleHeroSyncRequests.Add(syncRequest);

                var uploadedFile = await _dbContext.Files
                    .FirstOrDefaultAsync(f => f.Id == request.FileId && !f.IsDeleted, ct);
                uploadedFile?.MarkBound(coupleId, syncRequest.Id);

                // Update only the uploader's side immediately; partner keeps their own/default backdrop until they accept.
                userMember.SetHeroBackgroundFile(request.FileId);

                var proposerName = await _dbContext.UserProfiles.AsNoTracking()
                    .Where(p => p.UserId == userId)
                    .Select(p => p.DisplayName)
                    .FirstOrDefaultAsync(ct) ?? "Your partner";

                var eventId = Guid.NewGuid();
                await _notificationWriter.StageEventNotificationsAsync(
                    eventId,
                    "HeroBackground.SyncRequested",
                    new[]
                    {
                        new NotificationDispatchItem(
                            partnerUserId,
                            1,
                            "New Home background photo",
                            $"{proposerName} uploaded a new Home background photo. Accept to sync or keep your current backdrop.",
                            $"{{\"heroSyncRequestId\":\"{syncRequest.Id}\",\"coupleId\":\"{coupleId}\"}}")
                    },
                    ct);

                _auditWriter.Stage(
                    userId,
                    "Couple.HeroBackground.Updated",
                    "CoupleHeroSyncRequest",
                    syncRequest.Id,
                    null,
                    System.Text.Json.JsonSerializer.Serialize(new { CoupleId = coupleId, FileId = request.FileId, TargetUserId = partnerUserId }),
                    eventId);

                await _dbContext.SaveChangesAsync(ct);

                var state = await BuildHeroBackgroundStateAsync(coupleId, userId, ct);
                return ApplicationResult<HeroMutationOutcome>.Success(new HeroMutationOutcome(
                    state,
                    [partnerUserId, userId],
                    [RealtimeCoupleEvents.HeroBackgroundChanged, RealtimeCoupleEvents.NotificationChanged],
                    new { coupleId, heroSyncRequestId = syncRequest.Id }));
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<CoupleHeroBackgroundStateResponse>> RespondToHeroBackgroundSyncAsync(
        Guid userId,
        Guid requestId,
        RespondCoupleHeroBackgroundSyncRequest request,
        CancellationToken cancellationToken)
    {
        var lookup = await _dbContext.CoupleHeroSyncRequests
            .AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new { r.Id, r.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleHeroBackgroundStateResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleHeroSyncRequestNotFound,
                "Hero background sync request was not found.");
        }

        var isCoupleMember = await _dbContext.CoupleMembers.AsNoTracking()
            .AnyAsync(m => m.CoupleId == lookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isCoupleMember)
        {
            return ApplicationResult<CoupleHeroBackgroundStateResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleHeroSyncRequestNotFound,
                "Hero background sync request was not found.");
        }

        try
        {
            var txResult = await _transactionLockHelper.ExecuteWithCoupleLockAsync<HeroMutationOutcome>(
                lookup.CoupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveCouple = await _dbContext.Couples.AsNoTracking()
                        .AnyAsync(c => c.Id == lookup.CoupleId && c.Status == CoupleStatus.Active && !c.IsDeleted, ct);

                    var responderMember = await _dbContext.CoupleMembers
                        .SingleOrDefaultAsync(
                            m => m.CoupleId == lookup.CoupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active,
                            ct);

                    if (!isActiveCouple || responderMember is null)
                    {
                        return ApplicationResult<HeroMutationOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot update hero background.");
                    }

                    var syncRequest = await _dbContext.CoupleHeroSyncRequests
                        .SingleOrDefaultAsync(r => r.Id == requestId && r.CoupleId == lookup.CoupleId, ct);

                    if (syncRequest is null)
                    {
                        return ApplicationResult<HeroMutationOutcome>.Failure(
                            ApplicationResultStatus.NotFound,
                            ErrorCodes.CoupleHeroSyncRequestNotFound,
                            "Hero background sync request was not found.");
                    }

                    if (syncRequest.TargetUserId != userId)
                    {
                        return ApplicationResult<HeroMutationOutcome>.Failure(
                            ApplicationResultStatus.Forbidden,
                            ErrorCodes.CoupleHeroSyncTargetOnly,
                            "Only the invited partner can respond to this hero background sync request.");
                    }

                    if (syncRequest.Status != CoupleHeroSyncRequestStatus.Pending)
                    {
                        return ApplicationResult<HeroMutationOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleHeroSyncNotPending,
                            "Hero background sync request is no longer pending.");
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    if (request.Approve)
                    {
                        syncRequest.Accept(now);
                        responderMember.SetHeroBackgroundFile(syncRequest.FileId);
                    }
                    else
                    {
                        // Preserve responder's existing custom or default backdrop when declining a new proposal.
                        syncRequest.Decline(now);
                    }

                    var responderName = await _dbContext.UserProfiles.AsNoTracking()
                        .Where(p => p.UserId == userId)
                        .Select(p => p.DisplayName)
                        .FirstOrDefaultAsync(ct) ?? "Your partner";

                    var eventId = Guid.NewGuid();
                    await _notificationWriter.StageEventNotificationsAsync(
                        eventId,
                        "HeroBackground.SyncResponded",
                        new[]
                        {
                            new NotificationDispatchItem(
                                syncRequest.ProposedByUserId,
                                1,
                                request.Approve ? "Home background synced" : "Partner kept their Home background",
                                request.Approve
                                    ? $"{responderName} accepted your Home background photo."
                                    : $"{responderName} declined syncing the new Home background photo.",
                                $"{{\"heroSyncRequestId\":\"{syncRequest.Id}\",\"coupleId\":\"{syncRequest.CoupleId}\",\"approved\":{request.Approve.ToString().ToLowerInvariant()}}}")
                        },
                        ct);

                    _auditWriter.Stage(
                        userId,
                        request.Approve ? "Couple.HeroBackground.SyncAccepted" : "Couple.HeroBackground.SyncDeclined",
                        "CoupleHeroSyncRequest",
                        syncRequest.Id,
                        System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending" }),
                        System.Text.Json.JsonSerializer.Serialize(new { Status = syncRequest.Status.ToString(), Approved = request.Approve }),
                        eventId);

                    await _dbContext.SaveChangesAsync(ct);

                    var state = await BuildHeroBackgroundStateAsync(syncRequest.CoupleId, userId, ct);
                    return ApplicationResult<HeroMutationOutcome>.Success(new HeroMutationOutcome(
                        state,
                        [syncRequest.ProposedByUserId, userId],
                        [RealtimeCoupleEvents.HeroBackgroundChanged, RealtimeCoupleEvents.NotificationChanged],
                        new { coupleId = syncRequest.CoupleId, heroSyncRequestId = syncRequest.Id, approved = request.Approve }));
                },
                cancellationToken);

            if (!txResult.IsSuccess || txResult.Value is null)
            {
                return ApplicationResult<CoupleHeroBackgroundStateResponse>.Failure(
                    txResult.Status,
                    txResult.Error!.Code,
                    txResult.Error.Message,
                    txResult.Error.Field);
            }

            await _realtimeNotifier.NotifyEventsAsync(
                txResult.Value.RealtimeTargets,
                txResult.Value.EventTypes,
                txResult.Value.Payload,
                CancellationToken.None);

            return ApplicationResult<CoupleHeroBackgroundStateResponse>.Success(txResult.Value.State);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<CoupleHeroBackgroundStateResponse>(ex);
        }
    }

    public async Task<ApplicationResult<CoupleHeroBackgroundStateResponse>> ClearHeroBackgroundAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        return await ExecuteActiveCoupleHeroMutationAsync(
            userId,
            async (coupleContext, userMember, ct) =>
            {
                var (coupleId, partnerUserId) = coupleContext;
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                userMember.SetHeroBackgroundFile(null);

                var openProposalsByUser = await _dbContext.CoupleHeroSyncRequests
                    .Where(r => r.CoupleId == coupleId
                        && r.ProposedByUserId == userId
                        && r.Status == CoupleHeroSyncRequestStatus.Pending)
                    .ToListAsync(ct);

                foreach (var pending in openProposalsByUser)
                {
                    pending.Supersede(now);
                }

                _auditWriter.Stage(
                    userId,
                    "Couple.HeroBackground.Cleared",
                    "CoupleMember",
                    userMember.Id,
                    null,
                    System.Text.Json.JsonSerializer.Serialize(new { CoupleId = coupleId }),
                    Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                var state = await BuildHeroBackgroundStateAsync(coupleId, userId, ct);
                return ApplicationResult<HeroMutationOutcome>.Success(new HeroMutationOutcome(
                    state,
                    [userId, partnerUserId],
                    [RealtimeCoupleEvents.HeroBackgroundChanged],
                    new { coupleId }));
            },
            cancellationToken);
    }

    private async Task<ApplicationResult<CoupleHeroBackgroundStateResponse>> ExecuteActiveCoupleHeroMutationAsync(
        Guid userId,
        Func<(Guid CoupleId, Guid PartnerUserId), CoupleMember, CancellationToken, Task<ApplicationResult<HeroMutationOutcome>>> mutation,
        CancellationToken cancellationToken)
    {
        var initialContext = await GetActiveCoupleContextAsync(userId, cancellationToken);
        if (initialContext is null)
        {
            return await ActiveCoupleRequiredFailureAsync<CoupleHeroBackgroundStateResponse>(userId, cancellationToken);
        }

        var lockedCoupleId = initialContext.Value.CoupleId;

        try
        {
            var txResult = await _transactionLockHelper.ExecuteWithCoupleLockAsync<HeroMutationOutcome>(
                lockedCoupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var activeContext = await GetActiveCoupleContextAsync(userId, ct);
                    if (activeContext is null || activeContext.Value.CoupleId != lockedCoupleId)
                    {
                        return await ActiveCoupleRequiredFailureAsync<HeroMutationOutcome>(userId, ct);
                    }

                    var userMember = await _dbContext.CoupleMembers
                        .SingleOrDefaultAsync(
                            m => m.CoupleId == lockedCoupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active,
                            ct);

                    if (userMember is null)
                    {
                        return ApplicationResult<HeroMutationOutcome>.Failure(
                            ApplicationResultStatus.NotFound,
                            ErrorCodes.CoupleMemberNotFound,
                            "Active couple member was not found.");
                    }

                    return await mutation((activeContext.Value.CoupleId, activeContext.Value.PartnerUserId), userMember, ct);
                },
                cancellationToken);

            if (!txResult.IsSuccess || txResult.Value is null)
            {
                return ApplicationResult<CoupleHeroBackgroundStateResponse>.Failure(
                    txResult.Status,
                    txResult.Error!.Code,
                    txResult.Error.Message,
                    txResult.Error.Field);
            }

            await _realtimeNotifier.NotifyEventsAsync(
                txResult.Value.RealtimeTargets,
                txResult.Value.EventTypes,
                txResult.Value.Payload,
                CancellationToken.None);

            return ApplicationResult<CoupleHeroBackgroundStateResponse>.Success(txResult.Value.State);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<CoupleHeroBackgroundStateResponse>(ex);
        }
    }

    private ApplicationResult<T> MapExceptionFailure<T>(Exception ex)
    {
        var status = _dbExceptionMapper.GetStatusCode(ex);
        var error = _dbExceptionMapper.Map(ex, ErrorCodes.CoupleConcurrencyConflict);

        if (status == ApplicationResultStatus.InternalServerError)
        {
            _logger.LogError(ex, "Unexpected error in {ServiceName}.", nameof(CoupleService));
        }

        return ApplicationResult<T>.Failure(status, error.Code, error.Message);
    }

    private async Task<ApplicationResult<T>> ActiveCoupleRequiredFailureAsync<T>(Guid userId, CancellationToken cancellationToken)
    {
        var hasAnyCouple = await _dbContext.CoupleMembers.AsNoTracking()
            .AnyAsync(m => m.UserId == userId, cancellationToken);

        return hasAnyCouple
            ? ApplicationResult<T>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectedReadonly, "Couple is disconnected, cannot update hero background.")
            : ApplicationResult<T>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleNotFound, CoupleDisconnectionMessages.ActiveCoupleNotFound);
    }

    private async Task<CoupleHeroBackgroundStateResponse> BuildHeroBackgroundStateAsync(
        Guid coupleId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var heroFileId = await _dbContext.CoupleMembers.AsNoTracking()
            .Where(m => m.CoupleId == coupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active)
            .Select(m => m.HeroBackgroundFileId)
            .FirstOrDefaultAsync(cancellationToken);

        string? heroUrl = null;
        if (heroFileId.HasValue)
        {
            var valid = await _dbContext.Files.AsNoTracking()
                .AnyAsync(f => f.Id == heroFileId.Value && !f.IsDeleted && f.Purpose == (byte)FilePurpose.CoupleHeroBackground, cancellationToken);
            if (valid)
            {
                heroUrl = $"/api/files/{heroFileId.Value}/content";
            }
        }

        var pendingSyncRow = await (
            from req in _dbContext.CoupleHeroSyncRequests.AsNoTracking()
            join file in _dbContext.Files.AsNoTracking() on req.FileId equals file.Id
            join proposerUser in _dbContext.Users.AsNoTracking() on req.ProposedByUserId equals proposerUser.Id
            join proposerProfile in _dbContext.UserProfiles.AsNoTracking() on proposerUser.Id equals proposerProfile.UserId into profileJoin
            from proposer in profileJoin.DefaultIfEmpty()
            where req.CoupleId == coupleId
                && req.Status == CoupleHeroSyncRequestStatus.Pending
                && !file.IsDeleted
                && file.Purpose == (byte)FilePurpose.CoupleHeroBackground
            orderby req.CreatedAt descending
            select new
            {
                req.Id,
                req.ProposedByUserId,
                ProposedByDisplayName = proposer != null ? proposer.DisplayName : proposerUser.UserName,
                req.TargetUserId,
                req.FileId,
                req.Status,
                req.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        var pendingSync = pendingSyncRow is null
            ? null
            : new DashboardHeroSyncRequestResponse(
                pendingSyncRow.Id,
                pendingSyncRow.ProposedByUserId,
                pendingSyncRow.ProposedByDisplayName,
                pendingSyncRow.TargetUserId,
                pendingSyncRow.FileId,
                $"/api/files/{pendingSyncRow.FileId}/content",
                pendingSyncRow.Status.ToString(),
                UtcDateTimeHelper.NormalizeUtc(pendingSyncRow.CreatedAt));

        return new CoupleHeroBackgroundStateResponse(heroUrl, pendingSync);
    }
}
