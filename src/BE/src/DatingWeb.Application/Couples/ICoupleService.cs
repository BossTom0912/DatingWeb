using DatingWeb.Application.Common;
using DatingWeb.Contracts.Couples;

namespace DatingWeb.Application.Couples;

public interface ICoupleService
{
    Task<ApplicationResult<CurrentCoupleResponse>> GetCurrentAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleDisconnectionRequestResponse>> GetCurrentDisconnectionRequestAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleDisconnectionRequestResponse>> CreateDisconnectionRequestAsync(
        Guid userId,
        CreateCoupleDisconnectionRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleDisconnectionRequestResponse>> RespondToDisconnectionRequestAsync(
        Guid userId,
        Guid requestId,
        RespondToCoupleDisconnectionRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleDisconnectionRequestResponse>> EscalateDisconnectionRequestAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<IReadOnlyList<CoupleDisconnectionRequestResponse>>> GetPendingAdminDisconnectionRequestsAsync(
        CancellationToken cancellationToken);

    Task<ApplicationResult<CoupleDisconnectionRequestResponse>> ReviewDisconnectionRequestByAdminAsync(
        Guid adminUserId,
        Guid requestId,
        ReviewCoupleDisconnectionRequestByAdmin request,
        CancellationToken cancellationToken);
}
