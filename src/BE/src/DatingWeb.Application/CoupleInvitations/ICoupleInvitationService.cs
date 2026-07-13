using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;

namespace DatingWeb.Application.CoupleInvitations;

public interface ICoupleInvitationService
{
    Task<ApplicationResult<CoupleInvitationSummaryResponse>> SendAsync(
        Guid senderUserId,
        SendCoupleInvitationRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<PagedResult<CoupleInvitationSummaryResponse>>> ListAsync(
        Guid userId,
        CoupleInvitationQuery query,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleSummaryResponse>> AcceptAsync(
        Guid receiverUserId,
        Guid invitationId,
        AcceptCoupleInvitationRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleInvitationSummaryResponse>> RejectAsync(
        Guid receiverUserId,
        Guid invitationId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleInvitationSummaryResponse>> CancelAsync(
        Guid senderUserId,
        Guid invitationId,
        CancellationToken cancellationToken);
}
