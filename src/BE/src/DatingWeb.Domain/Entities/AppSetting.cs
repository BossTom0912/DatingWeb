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
}
