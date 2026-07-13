using System.Data;
using DatingWeb.Application.Common;
using DatingWeb.Application.CoupleInvitations;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.CoupleInvitations;

public sealed class CoupleInvitationService : ICoupleInvitationService
{
    private const string InvitationExpiryDaysSettingKey = "Invitation.ExpiryDays";

    private readonly DatingWebDbContext _dbContext;

    public CoupleInvitationService(DatingWebDbContext dbContext)
    {
        _dbContext = dbContext;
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
        var receiverProfile = await _dbContext.UserProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(profile => profile.AuraId == receiverAuraId, cancellationToken);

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

        var duplicateExists = await _dbContext.CoupleInvitations.AnyAsync(
            invitation => invitation.SenderUserId == senderUserId
                && invitation.ReceiverAuraId == receiverAuraId
                && invitation.Status == CoupleInvitationStatus.Pending,
            cancellationToken);

        if (duplicateExists)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationAlreadyPending,
                "A pending invitation already exists for this receiver.");
        }

        var reverseExists = await _dbContext.CoupleInvitations.AnyAsync(
            invitation => invitation.SenderUserId == receiverProfile.UserId
                && invitation.Status == CoupleInvitationStatus.Pending
                && (invitation.ReceiverUserId == senderUserId || invitation.ReceiverAuraId == senderProfile.AuraId),
            cancellationToken);

        if (reverseExists)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationReversePendingExists,
                "A reverse pending invitation already exists.");
        }

        var expiryDays = await GetInvitationExpiryDaysAsync(cancellationToken);
        if (!expiryDays.HasValue)
        {
            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                "Invitation expiry setting is missing or invalid.");
        }

        var now = DateTime.UtcNow;
        var invitation = CoupleInvitation.Create(
            senderUserId,
            receiverProfile.UserId,
            receiverAuraId,
            now.AddDays(expiryDays.Value),
            now);

        _dbContext.CoupleInvitations.Add(invitation);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var response = await BuildSummaryAsync(invitation.Id, cancellationToken);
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

        IQueryable<CoupleInvitation> invitations = _dbContext.CoupleInvitations.AsNoTracking();
        invitations = box == CoupleInvitationBox.Inbox
            ? invitations.Where(invitation => invitation.ReceiverUserId == userId)
            : invitations.Where(invitation => invitation.SenderUserId == userId);

        if (status.HasValue)
        {
            invitations = invitations.Where(invitation => invitation.Status == status.Value);
        }

        var totalItems = await invitations.CountAsync(cancellationToken);
        var invitationIds = await invitations
            .OrderByDescending(invitation => invitation.CreatedAt)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(invitation => invitation.Id)
            .ToArrayAsync(cancellationToken);

        var summaries = new List<CoupleInvitationSummaryResponse>(invitationIds.Length);
        foreach (var invitationId in invitationIds)
        {
            summaries.Add(await BuildSummaryAsync(invitationId, cancellationToken));
        }

        return ApplicationResult<PagedResult<CoupleInvitationSummaryResponse>>.Success(
            PagedResult<CoupleInvitationSummaryResponse>.Create(summaries, pageNumber, pageSize, totalItems));
    }

    public async Task<ApplicationResult<CoupleSummaryResponse>> AcceptAsync(
        Guid receiverUserId,
        Guid invitationId,
        AcceptCoupleInvitationRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var invitation = await _dbContext.CoupleInvitations
            .SingleOrDefaultAsync(candidate => candidate.Id == invitationId, cancellationToken);

        var validation = ValidateInvitationForReceiver<CoupleSummaryResponse>(invitation, receiverUserId);
        if (validation is not null)
        {
            return validation;
        }

        if (invitation!.ExpiresAt <= DateTime.UtcNow)
        {
            invitation.Expire(DateTime.UtcNow);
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

        if (await HasActiveCoupleAsync(invitation.SenderUserId, cancellationToken)
            || await HasActiveCoupleAsync(invitation.ReceiverUserId.Value, cancellationToken))
        {
            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleAlreadyActive,
                "Sender or receiver already has an active couple.");
        }

        var now = DateTime.UtcNow;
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

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);

            return ApplicationResult<CoupleSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationAcceptConcurrencyConflict,
                "Invitation accept conflict.");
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
        var invitation = await _dbContext.CoupleInvitations
            .SingleOrDefaultAsync(candidate => candidate.Id == invitationId, cancellationToken);

        var validation = ValidateInvitationForReceiver<CoupleInvitationSummaryResponse>(invitation, receiverUserId);
        if (validation is not null)
        {
            return validation;
        }

        if (invitation!.ExpiresAt <= DateTime.UtcNow)
        {
            invitation.Expire(DateTime.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);

            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationExpired,
                "Invitation has expired.");
        }

        invitation.Reject(DateTime.UtcNow);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<CoupleInvitationSummaryResponse>.Success(
            await BuildSummaryAsync(invitation.Id, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleInvitationSummaryResponse>> CancelAsync(
        Guid senderUserId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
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

        if (invitation.ExpiresAt <= DateTime.UtcNow)
        {
            invitation.Expire(DateTime.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);

            return ApplicationResult<CoupleInvitationSummaryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.InvitationExpired,
                "Invitation has expired.");
        }

        invitation.Cancel(DateTime.UtcNow);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<CoupleInvitationSummaryResponse>.Success(
            await BuildSummaryAsync(invitation.Id, cancellationToken));
    }

    private ApplicationResult<T>? ValidateInvitationForReceiver<T>(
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

    private async Task<int?> GetInvitationExpiryDaysAsync(CancellationToken cancellationToken)
    {
        var value = await _dbContext.AppSettings
            .AsNoTracking()
            .Where(setting => setting.Key == InvitationExpiryDaysSettingKey)
            .Select(setting => setting.Value)
            .SingleOrDefaultAsync(cancellationToken);

        return int.TryParse(value, out var days) && days > 0 ? days : null;
    }

    private async Task<CoupleInvitationSummaryResponse> BuildSummaryAsync(
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        return await (
            from invitation in _dbContext.CoupleInvitations.AsNoTracking()
            where invitation.Id == invitationId
            select new CoupleInvitationSummaryResponse(
                invitation.Id,
                invitation.SenderUserId,
                _dbContext.UserProfiles
                    .Where(profile => profile.UserId == invitation.SenderUserId)
                    .Select(profile => profile.DisplayName)
                    .FirstOrDefault(),
                invitation.ReceiverUserId,
                invitation.ReceiverAuraId,
                invitation.ReceiverUserId == null
                    ? null
                    : _dbContext.UserProfiles
                        .Where(profile => profile.UserId == invitation.ReceiverUserId)
                        .Select(profile => profile.DisplayName)
                        .FirstOrDefault(),
                invitation.Status.ToString(),
                invitation.ExpiresAt,
                invitation.RespondedAt,
                invitation.CreatedAt))
            .SingleAsync(cancellationToken);
    }

    private static string NormalizeAuraId(string auraId)
    {
        return auraId.Trim().ToUpperInvariant();
    }
}
