using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class DatePlanChecklistItem : Entity
{
    public Guid DatePlanId { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public bool IsCompleted { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public int SortOrder { get; private set; }
}
