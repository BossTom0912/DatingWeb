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
}
