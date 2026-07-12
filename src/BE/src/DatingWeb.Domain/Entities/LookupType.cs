using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class LookupType : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
}
