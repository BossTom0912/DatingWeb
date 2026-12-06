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

    public static MilestoneTemplate Create(
        string code,
        string name,
        int? dayNumber,
        int? monthNumber,
        bool isActive,
        DateTime createdAtUtc)
    {
        var (trimmedCode, trimmedName) = Validate(code, name, dayNumber, monthNumber);

        return new MilestoneTemplate
        {
            Id = Guid.NewGuid(),
            Code = trimmedCode,
            Name = trimmedName,
            DayNumber = dayNumber,
            MonthNumber = monthNumber,
            IsActive = isActive,
            CreatedAt = createdAtUtc
        };
    }

    public void Update(string code, string name, int? dayNumber, int? monthNumber, bool isActive)
    {
        var (trimmedCode, trimmedName) = Validate(code, name, dayNumber, monthNumber);
        Code = trimmedCode;
        Name = trimmedName;
        DayNumber = dayNumber;
        MonthNumber = monthNumber;
        IsActive = isActive;
    }

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
    }

    private static (string Code, string Name) Validate(string code, string name, int? dayNumber, int? monthNumber)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("Milestone template code is required.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Milestone template name is required.");
        }

        var trimmedCode = code.Trim().ToUpperInvariant();
        var trimmedName = name.Trim();

        if (trimmedCode.Length > 50)
        {
            throw new InvalidOperationException("Milestone template code cannot exceed 50 characters.");
        }

        if (trimmedName.Length > 150)
        {
            throw new InvalidOperationException("Milestone template name cannot exceed 150 characters.");
        }

        var hasDay = dayNumber.HasValue;
        var hasMonth = monthNumber.HasValue;
        if (hasDay == hasMonth)
        {
            throw new InvalidOperationException("Exactly one of DayNumber or MonthNumber must be provided.");
        }

        if (dayNumber is <= 0 or > 36500)
        {
            throw new InvalidOperationException("DayNumber must be between 1 and 36500.");
        }

        if (monthNumber is <= 0 or > 1200)
        {
            throw new InvalidOperationException("MonthNumber must be between 1 and 1200.");
        }

        return (trimmedCode, trimmedName);
    }
}
