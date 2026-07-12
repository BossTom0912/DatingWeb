using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class DatePlanActivity : Entity
{
    public Guid DatePlanId { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly? EndTime { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? LocationName { get; private set; }
    public int SortOrder { get; private set; }
}
