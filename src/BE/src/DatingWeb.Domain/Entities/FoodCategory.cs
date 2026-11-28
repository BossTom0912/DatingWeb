using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class FoodCategory : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;

    public static FoodCategory Create(string code, string name, bool isActive = true)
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

        return new FoodCategory
        {
            Id = Guid.NewGuid(),
            Code = trimmedCode,
            Name = trimmedName,
            IsActive = isActive
        };
    }

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
    }
}
