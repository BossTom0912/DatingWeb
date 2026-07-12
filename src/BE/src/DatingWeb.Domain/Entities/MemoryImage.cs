using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class MemoryImage : Entity
{
    public Guid MemoryId { get; private set; }
    public Guid FileId { get; private set; }
    public int SortOrder { get; private set; }
    public string? Caption { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
