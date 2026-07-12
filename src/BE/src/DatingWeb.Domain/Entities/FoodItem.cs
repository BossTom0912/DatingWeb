using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class FoodItem : Entity
{
    public Guid CoupleId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Color { get; private set; }
    public Guid? CategoryId { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public bool IsDeleted { get; private set; }
}
