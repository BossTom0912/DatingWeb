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

    public static DatePlanActivity Create(
        Guid datePlanId,
        TimeOnly startTime,
        TimeOnly? endTime,
        string title,
        string? description,
        string? locationName,
        int sortOrder)
    {
        ValidateInvariants(startTime, endTime, title, description, locationName);

        return new DatePlanActivity
        {
            Id = Guid.NewGuid(),
            DatePlanId = datePlanId,
            StartTime = startTime,
            EndTime = endTime,
            Title = title.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            LocationName = string.IsNullOrWhiteSpace(locationName) ? null : locationName.Trim(),
            SortOrder = sortOrder
        };
    }

    public void Update(
        TimeOnly startTime,
        TimeOnly? endTime,
        string title,
        string? description,
        string? locationName,
        int sortOrder)
    {
        ValidateInvariants(startTime, endTime, title, description, locationName);

        StartTime = startTime;
        EndTime = endTime;
        Title = title.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        LocationName = string.IsNullOrWhiteSpace(locationName) ? null : locationName.Trim();
        SortOrder = sortOrder;
    }

    private static void ValidateInvariants(
        TimeOnly startTime,
        TimeOnly? endTime,
        string title,
        string? description,
        string? locationName)
    {
        if (endTime.HasValue && endTime.Value < startTime)
        {
            throw new InvalidOperationException("Activity endTime cannot be earlier than startTime.");
        }

        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
        {
            throw new InvalidOperationException("Activity title must be between 1 and 180 characters.");
        }

        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > 1000)
        {
            throw new InvalidOperationException("Activity description cannot exceed 1000 characters.");
        }

        if (!string.IsNullOrWhiteSpace(locationName) && locationName.Trim().Length > 250)
        {
            throw new InvalidOperationException("Activity locationName cannot exceed 250 characters.");
        }
    }
}
