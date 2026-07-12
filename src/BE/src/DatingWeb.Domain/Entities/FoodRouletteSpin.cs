using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class FoodRouletteSpin : Entity
{
    public Guid CoupleId { get; private set; }
    public Guid SelectedFoodItemId { get; private set; }
    public Guid SpunByUserId { get; private set; }
    public DateTime ResultAt { get; private set; }
    public string? Note { get; private set; }
}
