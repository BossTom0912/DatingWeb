using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Food;

namespace DatingWeb.Application.Food;

public sealed record FoodRouletteSpinOutcome(
    FoodRouletteSpinResultResponse Result,
    bool IsIdempotentReplay = false,
    int ReplayStatusCode = 200,
    string? ReplayBodyJson = null);

public interface IFoodService
{
    Task<ApplicationResult<IReadOnlyList<FoodCategoryResponse>>> GetCategoriesAsync(
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<IReadOnlyList<FoodItemResponse>>> ListItemsAsync(
        Guid userId,
        FoodItemQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<FoodItemResponse>> CreateItemAsync(
        Guid userId,
        CreateFoodItemRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<FoodItemResponse>> UpdateItemAsync(
        Guid userId,
        Guid foodItemId,
        UpdateFoodItemRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<bool>> DeleteItemAsync(
        Guid userId,
        Guid foodItemId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<FoodRouletteSpinOutcome>> SpinAsync(
        Guid userId,
        string? idempotencyKeyHeader,
        SpinFoodRouletteRequest request,
        string? rawPayloadJson = null,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>> ListSpinsAsync(
        Guid userId,
        FoodRouletteSpinHistoryQuery query,
        CancellationToken cancellationToken = default);
}
