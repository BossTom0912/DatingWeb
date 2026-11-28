using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.Food;

public sealed record FoodCategoryResponse(
    Guid Id,
    string Code,
    string Name,
    bool IsActive);

public sealed class FoodItemQuery
{
    public Guid? CategoryId { get; init; }
    public bool? IsActive { get; init; }
    public Guid? CoupleId { get; init; }
    public string? Search { get; init; }
    public string? Keyword { get; init; }
    public string? SortBy { get; init; }
    public string? SortDirection { get; init; }
}

public sealed record CreateFoodItemRequest(
    string? Name,
    string? Color = null,
    Guid? CategoryId = null);

public sealed record UpdateFoodItemRequest(
    string? Name,
    string? Color = null,
    Guid? CategoryId = null,
    bool? IsActive = null);

public sealed record FoodItemResponse(
    Guid Id,
    Guid CoupleId,
    string Name,
    string? Color,
    Guid? CategoryId,
    string? CategoryCode,
    string? CategoryName,
    Guid CreatedByUserId,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record SpinFoodRouletteRequest(
    Guid? CategoryId = null,
    string? Note = null);

public sealed record SelectedFoodItemSummary(
    Guid Id,
    string Name,
    string? Color,
    Guid? CategoryId);

public sealed record FoodRouletteSpinResultResponse(
    Guid SpinId,
    Guid CoupleId,
    Guid SelectedFoodItemId,
    string SelectedFoodItemNameSnapshot,
    Guid SpunByUserId,
    string? SpunByDisplayName,
    DateTime ResultAt,
    string? Note,
    SelectedFoodItemSummary SelectedFoodItem);

public sealed class FoodRouletteSpinHistoryQuery : PagedQuery
{
    public Guid? CoupleId { get; init; }
    public string? Search { get; init; }
    public Guid? SelectedFoodItemId { get; init; }
}

public sealed record FoodRouletteSpinHistoryResponse(
    Guid Id,
    Guid CoupleId,
    Guid SelectedFoodItemId,
    string SelectedFoodItemNameSnapshot,
    Guid SpunByUserId,
    string? SpunByDisplayName,
    DateTime ResultAt,
    string? Note);
