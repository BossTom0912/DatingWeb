using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class DatePlanChecklistItem : Entity
{
    public Guid DatePlanId { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public bool IsCompleted { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public int SortOrder { get; private set; }

    public static DatePlanChecklistItem Create(
        Guid datePlanId,
        string text,
        int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > 300)
        {
            throw new InvalidOperationException("Checklist text must be between 1 and 300 characters.");
        }

        return new DatePlanChecklistItem
        {
            Id = Guid.NewGuid(),
            DatePlanId = datePlanId,
            Text = text.Trim(),
            IsCompleted = false,
            CompletedAt = null,
            SortOrder = sortOrder
        };
    }

    public void UpdateText(string text, int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > 300)
        {
            throw new InvalidOperationException("Checklist text must be between 1 and 300 characters.");
        }

        Text = text.Trim();
        SortOrder = sortOrder;
    }

    public void SetCompleted(bool isCompleted, DateTime nowUtc)
    {
        IsCompleted = isCompleted;
        CompletedAt = isCompleted ? nowUtc : null;
    }
}
