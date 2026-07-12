using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class Role : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool IsSystemRole { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
}
