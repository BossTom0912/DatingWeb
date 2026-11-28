using System.Data;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Couples;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleService : ICoupleService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly CoupleDisconnectionOptions _disconnectionOptions;
    private readonly TimeProvider _timeProvider;
    private readonly INotificationWriter _notificationWriter;
    private readonly IAuditWriter _auditWriter;
    private readonly ITransactionLockHelper _transactionLockHelper;

    public CoupleService(
        DatingWebDbContext dbContext,
        IOptions<CoupleDisconnectionOptions> disconnectionOptions,
        TimeProvider timeProvider,
        INotificationWriter notificationWriter,
        IAuditWriter auditWriter,
        ITransactionLockHelper transactionLockHelper)
    {
        _dbContext = dbContext;
        _disconnectionOptions = disconnectionOptions.Value;
        _timeProvider = timeProvider;
        _notificationWriter = notificationWriter;
        _auditWriter = auditWriter;
        _transactionLockHelper = transactionLockHelper;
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

        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var daysTogether = Math.Max(1, today.DayNumber - currentCouple.RelationshipStartDate.DayNumber + 1);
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
        var couples = await query.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        var coupleIds = couples.Select(c => c.Id).ToList();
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

        var membersByCouple = allMembers
            .GroupBy(m => m.CoupleId)
            .ToDictionary(g => g.Key, g => g.Select(m => m.MemberResponse).ToArray());

        var items = new List<CoupleHistorySummaryResponse>(couples.Count);
        foreach (var couple in couples)
        {
            var endDate = couple.DisconnectedAt.HasValue
                ? DateOnly.FromDateTime(couple.DisconnectedAt.Value)
                : DateOnly.FromDateTime(couple.UpdatedAt ?? couple.CreatedAt);
            var daysTogether = Math.Max(1, endDate.DayNumber - couple.RelationshipStartDate.DayNumber + 1);

            membersByCouple.TryGetValue(couple.Id, out var coupleMembers);
            items.Add(new CoupleHistorySummaryResponse(
                couple.Id,
                couple.DisplayName,
                couple.RelationshipStartDate,
                couple.DisconnectedAt,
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

        DateOnly endDate;
        if (couple.Status == CoupleStatus.Disconnected && couple.DisconnectedAt.HasValue)
        {
            endDate = DateOnly.FromDateTime(couple.DisconnectedAt.Value);
        }
        else
        {
            endDate = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        }

        var daysTogether = Math.Max(1, endDate.DayNumber - couple.RelationshipStartDate.DayNumber + 1);

        return ApplicationResult<CoupleDetailResponse>.Success(new CoupleDetailResponse(
            couple.Id,
            couple.DisplayName,
            couple.RelationshipStartDate,
            couple.DisconnectedAt,
            daysTogether,
            couple.Status.ToString(),
            couple.CreatedAt,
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
        var requests = await query.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var responses = new List<CoupleDisconnectionRequestResponse>(requests.Count);
        foreach (var req in requests)
        {
            responses.Add(await ToResponseAsync(req, userId, now, cancellationToken));
        }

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
                await transaction.RollbackAsync(cancellationToken);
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

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await _transactionLockHelper.AcquireCoupleLockAsync(activeCoupleLookup.CoupleId, cancellationToken);

        // Re-verify active couple context under couple lock
        var context = await GetActiveCoupleContextAsync(userId, cancellationToken);
        if (context is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                CoupleDisconnectionMessages.ActiveCoupleNotFound);
        }

        // G02-L3-F01: Ensure active couple context matches the locked couple ID
        if (context.Value.CoupleId != activeCoupleLookup.CoupleId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                "Active couple changed during lock acquisition.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // G02-05: Process eligible expired requests under couple lock BEFORE checking IsOpen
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
        }

        // Check Cooldown: 7 days after AdminRejected for this requester in this couple
        var cooldownCutoff = now.AddDays(-_disconnectionOptions.AdminRejectCooldownDays);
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
            var nextAllowedAt = recentAdminReject.AdminReviewedAt.Value.AddDays(_disconnectionOptions.AdminRejectCooldownDays);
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
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectionRequestAlreadyPending,
                CoupleDisconnectionMessages.RequestAlreadyPending);
        }

        var partnerDeadlineAt = now.AddHours(_disconnectionOptions.PartnerResponseHours);
        var expiresAt = now.AddDays(_disconnectionOptions.RequestExpiryDays);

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

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(
            await ToResponseAsync(request, userId, now, cancellationToken),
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
        var responseDeadlinePassed = request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
            && (request.PartnerDeadlineAt.HasValue ? now >= request.PartnerDeadlineAt.Value : request.CreatedAt <= now.AddHours(-_disconnectionOptions.PartnerResponseHours));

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
        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, userId, now, cancellationToken));
    }

    public async Task<ApplicationResult<IReadOnlyList<CoupleDisconnectionRequestResponse>>> GetPendingAdminDisconnectionRequestsAsync(CancellationToken cancellationToken)
    {
        var requests = await _dbContext.CoupleDisconnectionRequests.AsNoTracking()
            .Where(request => request.Status == CoupleDisconnectionRequestStatus.PendingAdminReview && request.IsOpen)
            .OrderBy(request => request.CreatedAt)
            .ToArrayAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var responses = new List<CoupleDisconnectionRequestResponse>(requests.Length);
        foreach (var request in requests)
        {
            responses.Add(await ToResponseAsync(request, Guid.Empty, now, cancellationToken));
        }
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
            _auditWriter.Stage(
                adminUserId,
                "Couple.DisconnectionRequest.AdminRejected",
                "CoupleDisconnectionRequest",
                request.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "PendingAdminReview", IsOpen = true }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "AdminRejected", IsOpen = false, Reason = command.Reason.Trim(), CooldownUntil = now.AddDays(_disconnectionOptions.AdminRejectCooldownDays) }),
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
            if (invitation.ReceiverUserId.HasValue)
            {
                await _notificationWriter.StageEventNotificationsAsync(
                    eventId,
                    "Invitation.Cancelled",
                    new[]
                    {
                        new NotificationDispatchItem(
                            invitation.ReceiverUserId.Value,
                            1,
                            "Couple invitation cancelled",
                            "The couple invitation sent to you was cancelled.",
                            $"{{\"invitationId\":\"{invitation.Id}\"}}")
                    },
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

    private async Task ExpireRequestInlineAsync(CoupleDisconnectionRequest request, DateTime now, CancellationToken cancellationToken)
    {
        request.Expire(now);

        var memberUserIds = await _dbContext.CoupleMembers
            .Where(m => m.CoupleId == request.CoupleId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var eventId = Guid.NewGuid();
        var notificationItems = memberUserIds.Select(mUserId => new NotificationDispatchItem(
            mUserId,
            1,
            "Couple cancellation request expired",
            "The couple cancellation request has expired after 7 days without response or escalation.",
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

        var canWithdraw = request.RequestedByUserId == currentUserId && request.IsUnresolved;
        var canEscalate = request.RequestedByUserId == currentUserId
            && (request.Status == CoupleDisconnectionRequestStatus.PartnerRejected
                || (request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                    && (request.PartnerDeadlineAt.HasValue
                        ? now >= request.PartnerDeadlineAt.Value
                        : request.CreatedAt <= now.AddHours(-_disconnectionOptions.PartnerResponseHours))));

        var expiresAt = request.Status == CoupleDisconnectionRequestStatus.PendingAdminReview ? null : request.ExpiresAt;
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
            request.CreatedAt,
            request.RespondedAt,
            request.AdminReviewedAt,
            request.PartnerDeadlineAt,
            expiresAt,
            canWithdraw,
            canEscalate,
            rowVersion);
    }
}
