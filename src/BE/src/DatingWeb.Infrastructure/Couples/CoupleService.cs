using System.Data;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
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

    public CoupleService(DatingWebDbContext dbContext, IOptions<CoupleDisconnectionOptions> disconnectionOptions)
    {
        _dbContext = dbContext;
        _disconnectionOptions = disconnectionOptions.Value;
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
            select new CurrentCoupleMemberResponse(member.UserId, member.Nickname ?? profile.DisplayName, avatar == null || avatar.IsDeleted ? null : avatar.PublicUrl, member.MemberRole.ToString()))
            .ToArrayAsync(cancellationToken);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var daysTogether = Math.Max(1, today.DayNumber - currentCouple.RelationshipStartDate.DayNumber + 1);
        return ApplicationResult<CurrentCoupleResponse>.Success(new CurrentCoupleResponse(currentCouple.Id, currentCouple.DisplayName, currentCouple.RelationshipStartDate, daysTogether, currentCouple.Status.ToString(), members));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> GetCurrentDisconnectionRequestAsync(Guid userId, CancellationToken cancellationToken)
    {
        var context = await GetActiveCoupleContextAsync(userId, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleNotFound, CoupleDisconnectionMessages.ActiveCoupleNotFound);
        }

        var request = await _dbContext.CoupleDisconnectionRequests.AsNoTracking()
            .Where(candidate => candidate.CoupleId == context.Value.CoupleId
                && (candidate.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                    || candidate.Status == CoupleDisconnectionRequestStatus.PartnerRejected
                    || candidate.Status == CoupleDisconnectionRequestStatus.PendingAdminReview))
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> CreateDisconnectionRequestAsync(Guid userId, CreateCoupleDisconnectionRequest command, CancellationToken cancellationToken)
    {
        var reasonFailure = ValidateReason(command.Reason);
        if (reasonFailure is not null) return reasonFailure;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var context = await GetActiveCoupleContextAsync(userId, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleNotFound, CoupleDisconnectionMessages.ActiveCoupleNotFound);
        }

        var hasOpenRequest = await _dbContext.CoupleDisconnectionRequests.AnyAsync(candidate => candidate.CoupleId == context.Value.CoupleId
            && (candidate.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                || candidate.Status == CoupleDisconnectionRequestStatus.PartnerRejected
                || candidate.Status == CoupleDisconnectionRequestStatus.PendingAdminReview), cancellationToken);
        if (hasOpenRequest)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectionRequestAlreadyPending, CoupleDisconnectionMessages.RequestAlreadyPending);
        }

        var request = CoupleDisconnectionRequest.Create(context.Value.CoupleId, userId, command.Reason.Trim(), DateTime.UtcNow);
        _dbContext.CoupleDisconnectionRequests.Add(request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(
            await ToResponseAsync(request, cancellationToken),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> RespondToDisconnectionRequestAsync(Guid userId, Guid requestId, RespondToCoupleDisconnectionRequest command, CancellationToken cancellationToken)
    {
        var reasonFailure = ValidateReason(command.Reason);
        if (reasonFailure is not null) return reasonFailure;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.Status != CoupleDisconnectionRequestStatus.PendingPartnerApproval)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectionRequestNotPending, CoupleDisconnectionMessages.RequestNotPending);
        }

        if (request.RequestedByUserId == userId || !await IsActiveMemberAsync(request.CoupleId, userId, cancellationToken))
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Forbidden, ErrorCodes.CoupleDisconnectionRequestResponderOnly, CoupleDisconnectionMessages.RequestResponderOnly);
        }

        request.Respond(userId, command.Reason.Trim(), command.Approve, DateTime.UtcNow);
        if (command.Approve)
        {
            var disconnectFailure = await DisconnectCoupleAsync(request.CoupleId, cancellationToken);
            if (disconnectFailure is not null) return disconnectFailure;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, cancellationToken));
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> EscalateDisconnectionRequestAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.RequestedByUserId != userId || !await IsActiveMemberAsync(request.CoupleId, userId, cancellationToken))
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Forbidden, ErrorCodes.CoupleDisconnectionRequestRequesterOnly, CoupleDisconnectionMessages.RequestRequesterOnly);
        }

        var isRejectedByPartner = request.Status == CoupleDisconnectionRequestStatus.PartnerRejected;
        var responseDeadlinePassed = request.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
            && request.CreatedAt <= DateTime.UtcNow.AddHours(-_disconnectionOptions.PartnerResponseHours);
        if (!isRejectedByPartner && !responseDeadlinePassed)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectionRequestNotEscalatable, CoupleDisconnectionMessages.RequestNotEscalatable);
        }

        request.EscalateToAdmin();
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, cancellationToken));
    }

    public async Task<ApplicationResult<IReadOnlyList<CoupleDisconnectionRequestResponse>>> GetPendingAdminDisconnectionRequestsAsync(CancellationToken cancellationToken)
    {
        var requests = await _dbContext.CoupleDisconnectionRequests.AsNoTracking()
            .Where(request => request.Status == CoupleDisconnectionRequestStatus.PendingAdminReview)
            .OrderBy(request => request.CreatedAt)
            .ToArrayAsync(cancellationToken);
        var responses = new List<CoupleDisconnectionRequestResponse>(requests.Length);
        foreach (var request in requests)
        {
            responses.Add(await ToResponseAsync(request, cancellationToken));
        }
        return ApplicationResult<IReadOnlyList<CoupleDisconnectionRequestResponse>>.Success(responses);
    }

    public async Task<ApplicationResult<CoupleDisconnectionRequestResponse>> ReviewDisconnectionRequestByAdminAsync(Guid adminUserId, Guid requestId, ReviewCoupleDisconnectionRequestByAdmin command, CancellationToken cancellationToken)
    {
        var reasonFailure = ValidateReason(command.Reason);
        if (reasonFailure is not null) return reasonFailure;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var request = await _dbContext.CoupleDisconnectionRequests.SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.NotFound, ErrorCodes.CoupleDisconnectionRequestNotFound, CoupleDisconnectionMessages.RequestNotFound);
        }

        if (request.Status != CoupleDisconnectionRequestStatus.PendingAdminReview)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleDisconnectionRequestNotUnderAdminReview, CoupleDisconnectionMessages.RequestNotUnderAdminReview);
        }

        request.ReviewByAdmin(adminUserId, command.Reason.Trim(), command.Approve, DateTime.UtcNow);
        if (command.Approve)
        {
            var disconnectFailure = await DisconnectCoupleAsync(request.CoupleId, cancellationToken);
            if (disconnectFailure is not null) return disconnectFailure;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApplicationResult<CoupleDisconnectionRequestResponse>.Success(await ToResponseAsync(request, cancellationToken));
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

    private Task<bool> IsActiveMemberAsync(Guid coupleId, Guid userId, CancellationToken cancellationToken) =>
        _dbContext.CoupleMembers.AnyAsync(candidate => candidate.CoupleId == coupleId && candidate.UserId == userId && candidate.Status == CoupleMemberStatus.Active, cancellationToken);

    private async Task<ApplicationResult<CoupleDisconnectionRequestResponse>?> DisconnectCoupleAsync(Guid coupleId, CancellationToken cancellationToken)
    {
        var couple = await _dbContext.Couples.SingleOrDefaultAsync(candidate => candidate.Id == coupleId && !candidate.IsDeleted, cancellationToken);
        if (couple is null || couple.Status != CoupleStatus.Active)
        {
            return ApplicationResult<CoupleDisconnectionRequestResponse>.Failure(ApplicationResultStatus.Conflict, ErrorCodes.CoupleNotActive, CoupleDisconnectionMessages.CoupleNotActive);
        }

        var members = await _dbContext.CoupleMembers.Where(candidate => candidate.CoupleId == couple.Id && candidate.Status == CoupleMemberStatus.Active).ToArrayAsync(cancellationToken);
        var now = DateTime.UtcNow;
        couple.Disconnect(now);
        foreach (var member in members) member.Leave(now);
        return null;
    }

    private async Task<CoupleDisconnectionRequestResponse> ToResponseAsync(CoupleDisconnectionRequest request, CancellationToken cancellationToken)
    {
        var requesterDisplayName = await _dbContext.UserProfiles.AsNoTracking().Where(profile => profile.UserId == request.RequestedByUserId).Select(profile => profile.DisplayName).SingleAsync(cancellationToken);
        return new CoupleDisconnectionRequestResponse(request.Id, request.CoupleId, request.RequestedByUserId, requesterDisplayName, request.RequestReason, request.RespondedByUserId, request.PartnerReason, request.AdminReviewedByUserId, request.AdminDecisionReason, request.Status.ToString(), request.CreatedAt, request.RespondedAt, request.AdminReviewedAt);
    }
}
