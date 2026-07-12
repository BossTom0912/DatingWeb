using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class Permission : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string GroupName { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
