using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

/// <summary>
/// Ordered stop or venue attached to a date plan.
/// </summary>
public sealed class DatePlanLocation : Entity
{
    public const int MaxNameLength = 250;

    public Guid DatePlanId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }

    public static DatePlanLocation Create(Guid datePlanId, string name, int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Date plan location name is required.");
        }

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new InvalidOperationException($"Location name cannot exceed {MaxNameLength} characters.");
        }

        return new DatePlanLocation
        {
            Id = Guid.NewGuid(),
            DatePlanId = datePlanId,
            Name = trimmed,
            SortOrder = sortOrder
        };
    }
}
