using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class FoodRouletteSpin : Entity
{
    public Guid CoupleId { get; private set; }
    public Guid SelectedFoodItemId { get; private set; }
    public string SelectedFoodItemNameSnapshot { get; private set; } = string.Empty;
    public Guid SpunByUserId { get; private set; }
    public DateTime ResultAt { get; private set; }
    public string? Note { get; private set; }

    public static FoodRouletteSpin Create(
        Guid coupleId,
        Guid selectedFoodItemId,
        string selectedFoodItemNameSnapshot,
        Guid spunByUserId,
        DateTime resultAt,
        string? note)
    {
        if (string.IsNullOrWhiteSpace(selectedFoodItemNameSnapshot))
        {
            throw new InvalidOperationException("Selected food item name snapshot is required.");
        }

        var trimmedSnapshot = selectedFoodItemNameSnapshot.Trim();
        if (trimmedSnapshot.Length > 150)
        {
            throw new InvalidOperationException("Selected food item name snapshot cannot exceed 150 characters.");
        }

        var normalizedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (normalizedNote is { Length: > 500 })
        {
            throw new InvalidOperationException("Spin note cannot exceed 500 characters.");
        }

        return new FoodRouletteSpin
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            SelectedFoodItemId = selectedFoodItemId,
            SelectedFoodItemNameSnapshot = trimmedSnapshot,
            SpunByUserId = spunByUserId,
            ResultAt = resultAt,
            Note = normalizedNote
        };
    }
}
