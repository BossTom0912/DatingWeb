using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class AppSetting : Entity
{
    public string Key { get; private set; } = string.Empty;
    public string Value { get; private set; } = string.Empty;
    public string ValueType { get; private set; } = string.Empty;
    public string GroupName { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool IsSensitive { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }

    public static AppSetting Create(
        string key,
        string value,
        string valueType = "int",
        string groupName = "System",
        string? description = null,
        bool isSensitive = false)
    {
        return new AppSetting
        {
            Id = Guid.NewGuid(),
            Key = key,
            Value = value,
            ValueType = valueType,
            GroupName = groupName,
            Description = description,
            IsSensitive = isSensitive,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public void UpdateValue(string newValue, string? description, Guid updatedByUserId, DateTime updatedAtUtc)
    {
        if (newValue is null || newValue.Length > 2000)
        {
            throw new InvalidOperationException("Setting value cannot exceed 2000 characters.");
        }

        Value = newValue;
        if (description is not null)
        {
            var trimmedDesc = description.Trim();
            Description = trimmedDesc.Length == 0 ? null : (trimmedDesc.Length > 500 ? trimmedDesc[..500] : trimmedDesc);
        }

        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAtUtc;
    }
}
