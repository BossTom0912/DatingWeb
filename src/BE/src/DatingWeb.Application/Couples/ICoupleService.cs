using DatingWeb.Application.Common;
using DatingWeb.Contracts.Couples;

namespace DatingWeb.Application.Couples;

public interface ICoupleService
{
    Task<ApplicationResult<CurrentCoupleResponse>> GetCurrentAsync(
        Guid userId,
        CancellationToken cancellationToken);
}
