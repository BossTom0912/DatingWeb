using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class CoupleMilestone : Entity
{
    public Guid CoupleId { get; private set; }
    public Guid? TemplateId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public DateOnly TargetDate { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static CoupleMilestone Create(
        Guid coupleId,
        string title,
        DateOnly targetDate,
        Guid? templateId,
        DateTime createdAt)
    {
        return new CoupleMilestone
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            Title = title,
            TargetDate = targetDate,
            TemplateId = templateId,
            CreatedAt = createdAt
        };
    }

    public void MarkCompleted(DateTime completedAt)
    {
        CompletedAt ??= completedAt;
    }
}
