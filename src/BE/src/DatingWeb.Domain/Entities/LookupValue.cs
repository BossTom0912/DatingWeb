using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class LookupValue : Entity
{
    public Guid LookupTypeId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
}
