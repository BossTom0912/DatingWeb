using System.Data;
using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.CoupleInvitations;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DatingWeb.Infrastructure.CoupleInvitations;

public sealed class CoupleInvitationService : ICoupleInvitationService
{
    private const int DefaultInvitationExpiryDays = 7;

    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;
    private readonly INotificationWriter? _notificationWriter;
    private readonly IAuditWriter? _auditWriter;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly ILogger<CoupleInvitationService> _logger;

    public CoupleInvitationService(
        DatingWebDbContext dbContext,
        TimeProvider? timeProvider = null,
        INotificationWriter? notificationWriter = null,
        IAuditWriter? auditWriter = null,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        IAppSettingReader? appSettingReader = null,
        ILogger<CoupleInvitationService>? logger = null)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _notificationWriter = notificationWriter;
        _auditWriter = auditWriter;
        _realtimeNotifier = realtimeNotifier;
        _appSettingReader = appSettingReader;
        _logger = logger ?? NullLogger<CoupleInvitationService>.Instance;
    }

    public async Task<ApplicationResult<CoupleInvitationSummaryResponse>> SendAsync(
        Guid senderUserId,
        SendCoupleInvitationRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ReceiverAuraId))
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Receiver Aura ID is required.",
                nameof(SendCoupleInvitationRequest.ReceiverAuraId));
        }

        var normalizedMessage = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();
        if (normalizedMessage is not null && normalizedMessage.Length > CoupleInvitation.MaxMessageLength)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Invitation message cannot exceed {CoupleInvitation.MaxMessageLength} characters.",
                nameof(SendCoupleInvitationRequest.Message));
        }

        var senderUser = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == senderUserId && !u.IsDeleted)
            .Select(u => new { u.Id, u.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (senderUser is null)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserDeleted,
                "Sender account was not found.");
        }

        if (senderUser.Status != UserStatus.Active)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserLocked,
                "Sender account is locked.");
        }

        var senderProfile = await _dbContext.UserProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(profile => profile.UserId == senderUserId, cancellationToken);

        if (senderProfile is null)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ProfileNotFound,
                "Sender profile was not found.");
        }

        var receiverAuraId = NormalizeAuraId(request.ReceiverAuraId);
        var receiverProfile = await (
            from profile in _dbContext.UserProfiles.AsNoTracking()
            join user in _dbContext.Users.AsNoTracking() on profile.UserId equals user.Id
            where profile.AuraId == receiverAuraId
                && !user.IsDeleted
                && user.Status == UserStatus.Active
            select profile)
            .SingleOrDefaultAsync(cancellationToken);

        if (receiverProfile is null)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ProfileAuraIdNotFound,
                "Receiver Aura ID was not found.",
                nameof(SendCoupleInvitationRequest.ReceiverAuraId));
        }

        if (receiverProfile.UserId == senderUserId)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleCannotInviteSelf,
                "User cannot invite themselves.",
                nameof(SendCoupleInvitationRequest.ReceiverAuraId));
        }

        if (await HasActiveCoupleAsync(senderUserId, cancellationToken)
            || await HasActiveCoupleAsync(receiverProfile.UserId, cancellationToken))
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleAlreadyActive,
                "Sender or receiver already has an active couple.");
        }

        var expiryDays = await GetInvitationExpiryDaysAsync(cancellationToken);

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        // G02-L2-F02: Lock user pair in stable canonical order to serialize concurrent sends
        await AcquireUserPairLocksAsync(senderUserId, receiverProfile.UserId, cancellationToken);

        // Re-verify both users remain active and unpaired under the pair lock to eliminate TOCTOU races
        var lockedSenderActive = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == senderUserId && !u.IsDeleted && u.Status == UserStatus.Active, cancellationToken);
        if (!lockedSenderActive)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserLocked,
                "Sender account is inactive.");
        }

        var lockedReceiverActive = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == receiverProfile.UserId && !u.IsDeleted && u.Status == UserStatus.Active, cancellationToken);
        if (!lockedReceiverActive)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ProfileAuraIdNotFound,
                "Receiver Aura ID was not found.",
                nameof(SendCoupleInvitationRequest.ReceiverAuraId));
        }

        if (await HasActiveCoupleAsync(senderUserId, cancellationToken)
            || await HasActiveCoupleAsync(receiverProfile.UserId, cancellationToken))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleAlreadyActive,
                "Sender or receiver already has an active couple.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // G02-03: Normalize related expired Pending invitations before checking duplicate / inserting
        var expiredPendingInvitations = await _dbContext.CoupleInvitations
            .Where(i => i.Status == CoupleInvitationStatus.Pending
                && i.ExpiresAt <= now
                && ((i.SenderUserId == senderUserId && i.ReceiverAuraId == receiverAuraId)
                    || (i.SenderUserId == receiverProfile.UserId && (i.ReceiverUserId == senderUserId || i.ReceiverAuraId == senderProfile.AuraId))))
            .ToListAsync(cancellationToken);

        foreach (var expiredInv in expiredPendingInvitations)
        {
            await ExpireInvitationInternalAsync(expiredInv, now, cancellationToken);
        }

        if (expiredPendingInvitations.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        // Check duplicate: Only non-expired Pending invitations block resending
        var duplicateExists = await _dbContext.CoupleInvitations.AnyAsync(
            invitation => invitation.SenderUserId == senderUserId
                && invitation.ReceiverAuraId == receiverAuraId
                && invitation.Status == CoupleInvitationStatus.Pending,
            cancellationToken);

        if (duplicateExists)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationAlreadyPending,
                "A pending invitation already exists for this receiver.");
        }

        // Check reverse: Only non-expired Pending invitations block reverse
        var reverseExists = await _dbContext.CoupleInvitations.AnyAsync(
            invitation => invitation.SenderUserId == receiverProfile.UserId
                && invitation.Status == CoupleInvitationStatus.Pending
                && (invitation.ReceiverUserId == senderUserId || invitation.ReceiverAuraId == senderProfile.AuraId),
            cancellationToken);

        if (reverseExists)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationReversePendingExists,
                "A reverse pending invitation already exists.");
        }

        var invitation = CoupleInvitation.Create(
            senderUserId,
            receiverProfile.UserId,
            receiverAuraId,
            now.AddDays(expiryDays),
            now,
            normalizedMessage);

        _dbContext.CoupleInvitations.Add(invitation);

        var eventId = Guid.NewGuid();
        if (_notificationWriter != null)
        {
            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Invitation.Sent",
                new[]
                {
                    new NotificationDispatchItem(
                        receiverProfile.UserId,
                        1,
                        "New couple invitation",
                        $"{senderProfile.DisplayName} sent you a couple invitation.",
                        JsonSerializer.Serialize(new { invitationId = invitation.Id, message = normalizedMessage }))
                },
                cancellationToken);
        }

        if (_auditWriter != null)
        {
            _auditWriter.Stage(
                senderUserId,
                "Couple.Invitation.Sent",
                "CoupleInvitation",
                invitation.Id,
                null,
                JsonSerializer.Serialize(new { ReceiverUserId = receiverProfile.UserId, ReceiverAuraId = receiverAuraId, Message = normalizedMessage }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            var sqlEx = FindSqlException(ex);
            if (sqlEx != null)
            {
                if ((sqlEx.Number == 2601 || sqlEx.Number == 2627) &&
                    sqlEx.Message.Contains("UX_CoupleInvitations_Sender_ReceiverAura_Pending", StringComparison.OrdinalIgnoreCase))
                {
                    return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.InvitationAlreadyPending,
                        "A pending invitation already exists for this receiver.");
                }

                if (sqlEx.Number == 1205)
                {
                    return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.InvitationAlreadyPending,
                        "A pending invitation already exists for this receiver.");
                }
            }

            _logger.LogError(ex, "Unexpected error in {ServiceName}.{Operation}.", nameof(CoupleInvitationService), nameof(SendAsync));
            throw;
        }

        var response = await BuildSummaryAsync(invitation.Id, cancellationToken);
        await _realtimeNotifier.NotifyEventsAsync(
            [receiverProfile.UserId],
            [RealtimeCoupleEvents.InvitationChanged, RealtimeCoupleEvents.NotificationChanged],
            new { invitationId = invitation.Id },
            CancellationToken.None);
        return ApplicationResult<CoupleInvitationSummaryResponse>.Success(response, ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<PagedResult<CoupleInvitationSummaryResponse>>> ListAsync(
        Guid userId,
        CoupleInvitationQuery query,
        CancellationToken cancellationToken)
    {
        var box = string.IsNullOrWhiteSpace(query.Box)
            ? CoupleInvitationBox.Inbox
            : query.Box.Trim().ToLowerInvariant();

        if (box is not CoupleInvitationBox.Inbox and not CoupleInvitationBox.Sent)
        {
            return ApplicationResult<PagedResult<CoupleInvitationSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Invitation box must be inbox or sent.",
                nameof(CoupleInvitationQuery.Box));
        }

        CoupleInvitationStatus? status = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!Enum.TryParse<CoupleInvitationStatus>(query.Status.Trim(), ignoreCase: true, out var parsedStatus))
            {
                return ApplicationResult<PagedResult<CoupleInvitationSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Invitation status is invalid.",
                    nameof(CoupleInvitationQuery.Status));
            }

            status = parsedStatus;
        }

        var pageNumber = Math.Max(query.PageNumber, 1);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        IQueryable<CoupleInvitation> invitations = _dbContext.CoupleInvitations.AsNoTracking();
        invitations = box == CoupleInvitationBox.Inbox
            ? invitations.Where(invitation => invitation.ReceiverUserId == userId)
            : invitations.Where(invitation => invitation.SenderUserId == userId);

        if (status.HasValue)
        {
            if (status.Value == CoupleInvitationStatus.Pending)
            {
                invitations = invitations.Where(invitation => invitation.Status == CoupleInvitationStatus.Pending && invitation.ExpiresAt > now);
            }
            else if (status.Value == CoupleInvitationStatus.Expired)
            {
                invitations = invitations.Where(invitation => invitation.Status == CoupleInvitationStatus.Expired || (invitation.Status == CoupleInvitationStatus.Pending && invitation.ExpiresAt <= now));
            }
            else
            {
                invitations = invitations.Where(invitation => invitation.Status == status.Value);
            }
        }

        var totalItems = await invitations.CountAsync(cancellationToken);
        var pagedInvitations = await invitations
            .OrderByDescending(invitation => invitation.CreatedAt)
            .ThenByDescending(invitation => invitation.Id)
            .ToPagedListAsync(pageNumber, pageSize, totalItems, cancellationToken);

        var participantUserIds = pagedInvitations
            .SelectMany(i => i.ReceiverUserId.HasValue
                ? new[] { i.SenderUserId, i.ReceiverUserId.Value }
                : new[] { i.SenderUserId })
            .Distinct()
            .ToArray();

        var displayNamesByUserId = participantUserIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dbContext.UserProfiles
                .AsNoTracking()
                .Where(profile => participantUserIds.Contains(profile.UserId))
                .ToDictionaryAsync(profile => profile.UserId, profile => profile.DisplayName, cancellationToken);

        var summaries = pagedInvitations
            .Select(invitation => MapSummary(invitation, displayNamesByUserId, now))
            .ToList();

        return ApplicationResult<PagedResult<CoupleInvitationSummaryResponse>>.Success(
            PagedResult<CoupleInvitationSummaryResponse>.Create(summaries, pageNumber, pageSize, totalItems));
    }

    public async Task<ApplicationResult<CoupleSummaryResponse>> AcceptAsync(
        Guid receiverUserId,
        Guid invitationId,
        AcceptCoupleInvitationRequest request,
        CancellationToken cancellationToken)
    {
        var lookup = await _dbContext.CoupleInvitations
            .AsNoTracking()
            .Where(candidate => candidate.Id == invitationId)
            .Select(candidate => new { candidate.Id, candidate.SenderUserId, candidate.ReceiverUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.InvitationNotFound,
                "Invitation was not found.");
        }

        if (lookup.ReceiverUserId != receiverUserId)
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.InvitationReceiverOnly,
                "Only the receiver can respond to this invitation.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        if (lookup.ReceiverUserId.HasValue)
        {
            await AcquireUserPairLocksAsync(lookup.SenderUserId, lookup.ReceiverUserId.Value, cancellationToken);
        }
        await AcquireInvitationLockAsync(invitationId, cancellationToken);

        var invitation = await _dbContext.CoupleInvitations
            .SingleOrDefaultAsync(candidate => candidate.Id == invitationId, cancellationToken);

        var validation = ValidateInvitationForReceiver<CoupleSummaryResponse>(invitation, receiverUserId);
        if (validation is not null)
        {
            return validation;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (invitation!.ExpiresAt <= now)
        {
            await ExpireInvitationInternalAsync(invitation, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationExpired,
                "Invitation has expired.");
        }

        if (invitation.ReceiverUserId is null)
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationReceiverOnly,
                "Invitation receiver is missing.");
        }

        var senderUser = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == invitation.SenderUserId)
            .Select(u => new { u.IsDeleted, u.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (senderUser is not null && (senderUser.IsDeleted || senderUser.Status != UserStatus.Active))
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.UserInvalidStatus,
                "The invitation sender account is no longer active.");
        }

        if (await HasActiveCoupleAsync(invitation.SenderUserId, cancellationToken)
            || await HasActiveCoupleAsync(invitation.ReceiverUserId.Value, cancellationToken))
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleAlreadyActive,
                "Sender or receiver already has an active couple.");
        }

        var today = DateOnly.FromDateTime(now);
        var relationshipStartDate = request.RelationshipStartDate ?? today;
        if (relationshipStartDate > today)
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "Relationship start date cannot be in the future.",
                nameof(AcceptCoupleInvitationRequest.RelationshipStartDate));
        }

        var couple = Couple.Create(relationshipStartDate, now);
        var senderMember = CoupleMember.Create(couple.Id, invitation.SenderUserId, CoupleMemberRole.Owner, now);
        var receiverMember = CoupleMember.Create(couple.Id, invitation.ReceiverUserId.Value, CoupleMemberRole.Partner, now);
        var coupleSetting = CoupleSetting.Create(couple.Id);

        invitation.Accept(now);
        _dbContext.Couples.Add(couple);
        _dbContext.CoupleMembers.AddRange(senderMember, receiverMember);
        _dbContext.CoupleSettings.Add(coupleSetting);

        // Cancel other pending invitations involving either partner
        var otherPendingInvitations = await _dbContext.CoupleInvitations
            .Where(i => i.Id != invitationId && i.Status == CoupleInvitationStatus.Pending
                && (i.SenderUserId == invitation.SenderUserId
                    || i.ReceiverUserId == invitation.SenderUserId
                    || i.SenderUserId == invitation.ReceiverUserId.Value
                    || i.ReceiverUserId == invitation.ReceiverUserId.Value))
            .ToListAsync(cancellationToken);

        foreach (var other in otherPendingInvitations)
        {
            await CancelInvitationInternalAsync(other, receiverUserId, now, cancellationToken);
        }

        var eventId = Guid.NewGuid();
        if (_notificationWriter != null)
        {
            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Invitation.Accepted",
                new[]
                {
                    new NotificationDispatchItem(
                        invitation.SenderUserId,
                        1,
                        "Couple invitation accepted",
                        "Your couple invitation was accepted! You are now paired.",
                        $"{{\"coupleId\":\"{couple.Id}\"}}")
                },
                cancellationToken);
        }

        if (_auditWriter != null)
        {
            _auditWriter.Stage(
                receiverUserId,
                "Couple.Invitation.Accepted",
                "CoupleInvitation",
                invitation.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending" }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Accepted", CoupleId = couple.Id }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);

            var sqlEx = FindSqlException(ex);
            if (sqlEx != null)
            {
                if ((sqlEx.Number == 2601 || sqlEx.Number == 2627) &&
                    sqlEx.Message.Contains("UX_CoupleMembers_User_Active", StringComparison.OrdinalIgnoreCase))
                {
                    return ApplicationResult<CoupleSummaryResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.CoupleAlreadyActive,
                        "Sender or receiver already has an active couple.");
                }

                if (sqlEx.Number == 1205)
                {
                    return ApplicationResult<CoupleSummaryResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.CoupleAlreadyActive,
                        "Invitation accept conflict.");
                }
            }

            if (ex is DbUpdateConcurrencyException || ex is DbUpdateException)
            {
                return ApplicationResult<CoupleSummaryResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.InvitationAcceptConcurrencyConflict,
                    "Invitation accept conflict.");
            }

            _logger.LogError(ex, "Unexpected error in {ServiceName}.{Operation}.", nameof(CoupleInvitationService), nameof(AcceptAsync));
            throw;
        }

        await _realtimeNotifier.NotifyEventsAsync(
            [invitation.SenderUserId, receiverUserId],
            [RealtimeCoupleEvents.CoupleStateChanged, RealtimeCoupleEvents.InvitationChanged, RealtimeCoupleEvents.NotificationChanged],
            new { coupleId = couple.Id, invitationId = invitation.Id },
            CancellationToken.None);

        var thirdPartyUserIds = otherPendingInvitations
            .SelectMany(other => other.ReceiverUserId.HasValue
                ? new[] { other.SenderUserId, other.ReceiverUserId.Value }
                : new[] { other.SenderUserId })
            .Where(id => id != invitation.SenderUserId && id != receiverUserId)
            .Distinct()
            .ToArray();

        if (thirdPartyUserIds.Length > 0)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                thirdPartyUserIds,
                [RealtimeCoupleEvents.InvitationChanged, RealtimeCoupleEvents.NotificationChanged],
                new { coupleId = couple.Id, invitationId = invitation.Id },
                CancellationToken.None);
        }

        return ApplicationResult<CoupleSummaryResponse>.Success(
            new CoupleSummaryResponse(
                couple.Id,
                couple.DisplayName,
                couple.RelationshipStartDate,
                couple.Status.ToString()));
    }

    public async Task<ApplicationResult<CoupleInvitationSummaryResponse>> RejectAsync(
        Guid receiverUserId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        var lookup = await _dbContext.CoupleInvitations
            .AsNoTracking()
            .Where(candidate => candidate.Id == invitationId)
            .Select(candidate => new { candidate.Id, candidate.SenderUserId, candidate.ReceiverUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.InvitationNotFound,
                "Invitation was not found.");
        }

        if (lookup.ReceiverUserId != receiverUserId)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.InvitationReceiverOnly,
                "Only the receiver can respond to this invitation.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        if (lookup.ReceiverUserId.HasValue)
        {
            await AcquireUserPairLocksAsync(lookup.SenderUserId, lookup.ReceiverUserId.Value, cancellationToken);
        }
        await AcquireInvitationLockAsync(invitationId, cancellationToken);

        var invitation = await _dbContext.CoupleInvitations
            .SingleOrDefaultAsync(candidate => candidate.Id == invitationId, cancellationToken);

        var validation = ValidateInvitationForReceiver<CoupleInvitationSummaryResponse>(invitation, receiverUserId);
        if (validation is not null)
        {
            return validation;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (invitation!.ExpiresAt <= now)
        {
            await ExpireInvitationInternalAsync(invitation, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationExpired,
                "Invitation has expired.");
        }

        invitation.Reject(now);

        var eventId = Guid.NewGuid();
        if (_notificationWriter != null)
        {
            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Invitation.Rejected",
                new[]
                {
                    new NotificationDispatchItem(
                        invitation.SenderUserId,
                        1,
                        "Couple invitation declined",
                        "Your couple invitation was declined.",
                        $"{{\"invitationId\":\"{invitation.Id}\"}}")
                },
                cancellationToken);
        }

        if (_auditWriter != null)
        {
            _auditWriter.Stage(
                receiverUserId,
                "Couple.Invitation.Rejected",
                "CoupleInvitation",
                invitation.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending" }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Rejected" }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            var sqlEx = FindSqlException(ex);
            if (sqlEx != null && sqlEx.Number == 1205)
            {
                return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.InvitationNotPending,
                    "Invitation is not pending.");
            }

            _logger.LogError(ex, "Unexpected error in {ServiceName}.{Operation}.", nameof(CoupleInvitationService), nameof(RejectAsync));
            throw;
        }

        await _realtimeNotifier.NotifyEventsAsync(
            [invitation.SenderUserId],
            [RealtimeCoupleEvents.InvitationChanged, RealtimeCoupleEvents.NotificationChanged],
            new { invitationId = invitation.Id, status = "Rejected" },
            CancellationToken.None);

        return ApplicationResult<CoupleInvitationSummaryResponse>.Success(
            await BuildSummaryAsync(invitation.Id, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleInvitationSummaryResponse>> CancelAsync(
        Guid senderUserId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        var lookup = await _dbContext.CoupleInvitations
            .AsNoTracking()
            .Where(candidate => candidate.Id == invitationId)
            .Select(candidate => new { candidate.Id, candidate.SenderUserId, candidate.ReceiverUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (lookup is null)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.InvitationNotFound,
                "Invitation was not found.");
        }

        if (lookup.SenderUserId != senderUserId)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.InvitationSenderOnly,
                "Only the sender can cancel this invitation.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        if (lookup.ReceiverUserId.HasValue)
        {
            await AcquireUserPairLocksAsync(lookup.SenderUserId, lookup.ReceiverUserId.Value, cancellationToken);
        }
        await AcquireInvitationLockAsync(invitationId, cancellationToken);

        var invitation = await _dbContext.CoupleInvitations
            .SingleOrDefaultAsync(candidate => candidate.Id == invitationId, cancellationToken);

        if (invitation is null)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.InvitationNotFound,
                "Invitation was not found.");
        }

        if (invitation.SenderUserId != senderUserId)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.InvitationSenderOnly,
                "Only the sender can cancel this invitation.");
        }

        if (invitation.Status != CoupleInvitationStatus.Pending)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationNotPending,
                "Invitation is not pending.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (invitation.ExpiresAt <= now)
        {
            await ExpireInvitationInternalAsync(invitation, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationExpired,
                "Invitation has expired.");
        }

        await CancelInvitationInternalAsync(invitation, senderUserId, now, cancellationToken);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            var sqlEx = FindSqlException(ex);
            if (sqlEx != null && sqlEx.Number == 1205)
            {
                return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.InvitationNotPending,
                    "Invitation is not pending.");
            }

            _logger.LogError(ex, "Unexpected error in {ServiceName}.{Operation}.", nameof(CoupleInvitationService), nameof(CancelAsync));
            throw;
        }

        if (invitation.ReceiverUserId.HasValue)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [invitation.ReceiverUserId.Value],
                [RealtimeCoupleEvents.InvitationChanged, RealtimeCoupleEvents.NotificationChanged],
                new { invitationId = invitation.Id, status = "Cancelled" },
                CancellationToken.None);
        }

        return ApplicationResult<CoupleInvitationSummaryResponse>.Success(
            await BuildSummaryAsync(invitation.Id, cancellationToken));
    }

    private static ApplicationResult<T>? ValidateInvitationForReceiver<T>(
        CoupleInvitation? invitation,
        Guid receiverUserId)
    {
        if (invitation is null)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.InvitationNotFound,
                "Invitation was not found.");
        }

        if (invitation.ReceiverUserId != receiverUserId)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.InvitationReceiverOnly,
                "Only the receiver can respond to this invitation.");
        }

        if (invitation.Status != CoupleInvitationStatus.Pending)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationNotPending,
                "Invitation is not pending.");
        }

        return null;
    }

    private async Task<bool> HasActiveCoupleAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
            where member.UserId == userId
                && member.Status == CoupleMemberStatus.Active
                && couple.Status == CoupleStatus.Active
                && !couple.IsDeleted
            select member.Id)
            .AnyAsync(cancellationToken);
    }

    private Task<int> GetInvitationExpiryDaysAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetIntAsync(
                AppSettingKeys.InvitationExpiryDays,
                DefaultInvitationExpiryDays,
                min: 1,
                max: 30,
                cancellationToken: cancellationToken)
            : Task.FromResult(DefaultInvitationExpiryDays);
    }

    private async Task<CoupleInvitationSummaryResponse> BuildSummaryAsync(
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var invitation = await _dbContext.CoupleInvitations
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == invitationId, cancellationToken);

        var userIds = invitation.ReceiverUserId.HasValue
            ? new[] { invitation.SenderUserId, invitation.ReceiverUserId.Value }
            : new[] { invitation.SenderUserId };

        var displayNamesByUserId = await _dbContext.UserProfiles
            .AsNoTracking()
            .Where(profile => userIds.Contains(profile.UserId))
            .ToDictionaryAsync(profile => profile.UserId, profile => profile.DisplayName, cancellationToken);

        return MapSummary(invitation, displayNamesByUserId, now);
    }

    private static CoupleInvitationSummaryResponse MapSummary(
        CoupleInvitation invitation,
        IReadOnlyDictionary<Guid, string> displayNamesByUserId,
        DateTime now)
    {
        displayNamesByUserId.TryGetValue(invitation.SenderUserId, out var senderDisplayName);
        string? receiverDisplayName = null;
        if (invitation.ReceiverUserId.HasValue)
        {
            displayNamesByUserId.TryGetValue(invitation.ReceiverUserId.Value, out receiverDisplayName);
        }

        var status = (invitation.Status == CoupleInvitationStatus.Pending && invitation.ExpiresAt <= now)
            ? CoupleInvitationStatus.Expired.ToString()
            : invitation.Status.ToString();

        return new CoupleInvitationSummaryResponse(
            invitation.Id,
            invitation.SenderUserId,
            senderDisplayName,
            invitation.ReceiverUserId,
            invitation.ReceiverAuraId,
            receiverDisplayName,
            status,
            UtcDateTimeHelper.NormalizeUtc(invitation.ExpiresAt),
            UtcDateTimeHelper.NormalizeUtc(invitation.RespondedAt),
            UtcDateTimeHelper.NormalizeUtc(invitation.CreatedAt),
            invitation.Message);
    }

    private static string NormalizeAuraId(string auraId)
    {
        return auraId.Trim().ToUpperInvariant();
    }

    private async Task ExpireInvitationInternalAsync(
        CoupleInvitation invitation,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (invitation.Status != CoupleInvitationStatus.Pending)
        {
            return;
        }

        invitation.Expire(now);
        var eventId = Guid.NewGuid();

        if (_notificationWriter != null)
        {
            var dispatchItems = new List<NotificationDispatchItem>
            {
                new(
                    invitation.SenderUserId,
                    1,
                    "Couple invitation expired",
                    "Your couple invitation has expired.",
                    $"{{\"invitationId\":\"{invitation.Id}\"}}")
            };

            if (invitation.ReceiverUserId.HasValue)
            {
                dispatchItems.Add(new(
                    invitation.ReceiverUserId.Value,
                    1,
                    "Couple invitation expired",
                    "The couple invitation sent to you has expired.",
                    $"{{\"invitationId\":\"{invitation.Id}\"}}"));
            }

            await _notificationWriter.StageEventNotificationsAsync(
                eventId,
                "Invitation.Expired",
                dispatchItems,
                cancellationToken);
        }

        if (_auditWriter != null)
        {
            _auditWriter.Stage(
                null,
                "Couple.Invitation.Expired",
                "CoupleInvitation",
                invitation.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending" }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Expired" }),
                eventId);
        }
    }

    private async Task CancelInvitationInternalAsync(
        CoupleInvitation invitation,
        Guid? actorUserId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (invitation.Status != CoupleInvitationStatus.Pending)
        {
            return;
        }

        invitation.Cancel(now);
        var eventId = Guid.NewGuid();

        if (_notificationWriter != null)
        {
            var dataJson = JsonSerializer.Serialize(new { invitationId = invitation.Id });
            var dispatchItems = new List<NotificationDispatchItem>();

            if (invitation.ReceiverUserId.HasValue && invitation.ReceiverUserId.Value != actorUserId)
            {
                dispatchItems.Add(new NotificationDispatchItem(
                    invitation.ReceiverUserId.Value,
                    1,
                    "Couple invitation cancelled",
                    "The couple invitation sent to you was cancelled.",
                    dataJson));
            }

            if (invitation.SenderUserId != actorUserId)
            {
                dispatchItems.Add(new NotificationDispatchItem(
                    invitation.SenderUserId,
                    1,
                    "Couple invitation cancelled",
                    "Your couple invitation was cancelled because one of the users is now paired.",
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
        }

        if (_auditWriter != null)
        {
            _auditWriter.Stage(
                actorUserId,
                "Couple.Invitation.Cancelled",
                "CoupleInvitation",
                invitation.Id,
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending" }),
                System.Text.Json.JsonSerializer.Serialize(new { Status = "Cancelled" }),
                eventId);
        }
    }

    private async Task AcquireUserPairLocksAsync(Guid userId1, Guid userId2, CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer()) return;

        var first = userId1.CompareTo(userId2) <= 0 ? userId1 : userId2;
        var second = userId1.CompareTo(userId2) <= 0 ? userId2 : userId1;

        var lockSql = "SELECT Id FROM app.Users WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0";
        await _dbContext.Database.SqlQueryRaw<Guid>(lockSql, first).ToListAsync(cancellationToken);
        if (first != second)
        {
            await _dbContext.Database.SqlQueryRaw<Guid>(lockSql, second).ToListAsync(cancellationToken);
        }
    }

    private async Task AcquireInvitationLockAsync(Guid invitationId, CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer()) return;

        var lockSql = "SELECT Id FROM app.CoupleInvitations WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0";
        await _dbContext.Database.SqlQueryRaw<Guid>(lockSql, invitationId).ToListAsync(cancellationToken);
    }

    private static SqlException? FindSqlException(Exception? exception)
    {
        while (exception != null)
        {
            if (exception is SqlException sqlEx)
            {
                return sqlEx;
            }
            exception = exception.InnerException;
        }
        return null;
    }
}
