using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class FoodCategory : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
}
