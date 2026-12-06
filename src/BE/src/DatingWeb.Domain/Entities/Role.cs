using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class Role : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool IsSystemRole { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static Role CreateCustom(
        string code,
        string name,
        string? description,
        DateTime createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("Role code is required.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Role name is required.");
        }

        var normalizedCode = code.Trim().ToUpperInvariant();
        var trimmedName = name.Trim();
        var trimmedDesc = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        if (normalizedCode.Length > 50)
        {
            throw new InvalidOperationException("Role code cannot exceed 50 characters.");
        }

        if (trimmedName.Length > 100)
        {
            throw new InvalidOperationException("Role name cannot exceed 100 characters.");
        }

        if (trimmedDesc is { Length: > 300 })
        {
            throw new InvalidOperationException("Role description cannot exceed 300 characters.");
        }

        return new Role
        {
            Id = Guid.NewGuid(),
            Code = normalizedCode,
            Name = trimmedName,
            Description = trimmedDesc,
            IsSystemRole = false,
            CreatedAt = createdAtUtc,
            UpdatedAt = null
        };
    }

    public void UpdateMetadata(string name, string? description, DateTime updatedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Role name is required.");
        }

        var trimmedName = name.Trim();
        var trimmedDesc = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        if (trimmedName.Length > 100)
        {
            throw new InvalidOperationException("Role name cannot exceed 100 characters.");
        }

        if (trimmedDesc is { Length: > 300 })
        {
            throw new InvalidOperationException("Role description cannot exceed 300 characters.");
        }

        Name = trimmedName;
        Description = trimmedDesc;
        UpdatedAt = updatedAtUtc;
    }

    public void Touch(DateTime updatedAtUtc)
    {
        UpdatedAt = updatedAtUtc;
    }
}
