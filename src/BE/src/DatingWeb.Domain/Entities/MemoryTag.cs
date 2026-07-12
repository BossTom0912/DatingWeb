using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class MemoryTag : Entity
{
    public Guid MemoryId { get; private set; }
    public string Name { get; private set; } = string.Empty;
}
