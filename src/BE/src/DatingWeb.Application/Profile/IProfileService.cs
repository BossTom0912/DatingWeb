using DatingWeb.Application.Common;
using DatingWeb.Contracts.Profile;

namespace DatingWeb.Application.Profile;

public interface IProfileService
{
    Task<ApplicationResult<CurrentProfileResponse>> GetCurrentProfileAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CurrentProfileResponse>> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AuraIdResponse>> RegenerateAuraIdAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AuraLookupResponse>> LookupByAuraIdAsync(
        Guid currentUserId,
        string auraId,
        CancellationToken cancellationToken);
}
