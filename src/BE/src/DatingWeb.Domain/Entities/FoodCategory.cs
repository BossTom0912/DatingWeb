using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class FoodCategory : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public int SortOrder { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static FoodCategory Create(
        string code,
        string name,
        bool isActive = true,
        int sortOrder = 0,
        DateTime? createdAtUtc = null)
    {
        var (trimmedCode, trimmedName) = ValidateCodeAndName(code, name);

        return new FoodCategory
        {
            Id = Guid.NewGuid(),
            Code = trimmedCode,
            Name = trimmedName,
            IsActive = isActive,
            SortOrder = sortOrder,
            CreatedAt = createdAtUtc ?? DateTime.UtcNow,
            UpdatedAt = null
        };
    }

    public void Update(string code, string name, bool isActive, int sortOrder, DateTime updatedAtUtc)
    {
        var (trimmedCode, trimmedName) = ValidateCodeAndName(code, name);
        Code = trimmedCode;
        Name = trimmedName;
        IsActive = isActive;
        SortOrder = sortOrder;
        UpdatedAt = updatedAtUtc;
    }

    public void SetActive(bool isActive, DateTime? updatedAtUtc = null)
    {
        IsActive = isActive;
        UpdatedAt = updatedAtUtc ?? DateTime.UtcNow;
    }

    private static (string Code, string Name) ValidateCodeAndName(string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("Food category code is required.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Food category name is required.");
        }

        var trimmedCode = code.Trim();
        var trimmedName = name.Trim();

        if (trimmedCode.Length > 50)
        {
            throw new InvalidOperationException("Food category code cannot exceed 50 characters.");
        }

        if (trimmedName.Length > 120)
        {
            throw new InvalidOperationException("Food category name cannot exceed 120 characters.");
        }

        return (trimmedCode, trimmedName);
    }
}
