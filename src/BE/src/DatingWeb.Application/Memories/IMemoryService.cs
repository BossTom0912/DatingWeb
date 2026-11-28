using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Memories;

namespace DatingWeb.Application.Memories;

public interface IMemoryService
{
    Task<ApplicationResult<PagedResult<MemorySummaryResponse>>> ListAsync(
        Guid userId,
        MemoryQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<MemoryDetailResponse>> GetByIdAsync(
        Guid userId,
        Guid memoryId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<MemoryDetailResponse>> CreateAsync(
        Guid userId,
        CreateMemoryRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<MemoryDetailResponse>> UpdateAsync(
        Guid userId,
        Guid memoryId,
        UpdateMemoryRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<bool>> DeleteAsync(
        Guid userId,
        Guid memoryId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<MemoryDetailResponse>> ToggleFavoriteAsync(
        Guid userId,
        Guid memoryId,
        FavoriteMemoryRequest? request,
        CancellationToken cancellationToken = default);
}
