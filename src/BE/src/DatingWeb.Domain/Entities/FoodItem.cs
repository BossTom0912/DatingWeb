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

    public static FoodItem Create(
        Guid coupleId,
        string name,
        string? color,
        Guid? categoryId,
        Guid createdByUserId,
        DateTime createdAt)
    {
        var normalizedName = ValidateName(name);
        var normalizedColor = NormalizeColor(color);

        return new FoodItem
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            Name = normalizedName,
            Color = normalizedColor,
            CategoryId = categoryId,
            CreatedByUserId = createdByUserId,
            IsActive = true,
            CreatedAt = createdAt,
            IsDeleted = false
        };
    }

    public void Update(
        string name,
        string? color,
        Guid? categoryId,
        bool isActive,
        DateTime updatedAt)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot update a soft-deleted food item.");
        }

        Name = ValidateName(name);
        Color = NormalizeColor(color);
        CategoryId = categoryId;
        IsActive = isActive;
        UpdatedAt = updatedAt;
    }

    public void SoftDelete(DateTime deletedAt)
    {
        if (IsDeleted)
        {
            return;
        }

        IsDeleted = true;
        UpdatedAt = deletedAt;
    }

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Food item name is required.");
        }

        var trimmed = name.Trim();
        if (trimmed.Length > 150)
        {
            throw new InvalidOperationException("Food item name cannot exceed 150 characters.");
        }

        return trimmed;
    }

    private static string? NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return null;
        }

        var trimmed = color.Trim();
        if (trimmed.Length > 20)
        {
            throw new InvalidOperationException("Food item color cannot exceed 20 characters.");
        }

        return trimmed;
    }
}
