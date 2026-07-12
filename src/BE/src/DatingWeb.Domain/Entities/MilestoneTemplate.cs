using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class MilestoneTemplate : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int? DayNumber { get; private set; }
    public int? MonthNumber { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
}
