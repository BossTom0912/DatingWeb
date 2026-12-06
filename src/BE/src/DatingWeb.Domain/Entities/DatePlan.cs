using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class DatePlan : AuditableEntity
{
    public Guid CoupleId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTime PlannedAt { get; private set; }
    public string? LocationName { get; private set; }
    public decimal? BudgetAmount { get; private set; }
    public string? CurrencyCode { get; private set; }
    public Guid? CoverFileId { get; private set; }
    public DatePlanStatus Status { get; private set; } = DatePlanStatus.Draft;
    public byte ProgressPercent { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    public DateTime? CancelledAt { get; private set; }

    public static DatePlan Create(
        Guid coupleId,
        string title,
        string? description,
        DateTime plannedAtUtc,
        string? locationName,
        decimal? budgetAmount,
        string? currencyCode,
        Guid? coverFileId,
        DatePlanStatus initialStatus,
        Guid createdByUserId,
        DateTime createdAt)
    {
        if (initialStatus is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
        {
            throw new InvalidOperationException("Date plan can only be created in Draft or Planned status.");
        }

        ValidateBudget(budgetAmount, currencyCode);

        return new DatePlan
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            Title = ValidateRequiredText(title, 200, "Title"),
            Description = NormalizeOptionalText(description, 2000, "Description"),
            PlannedAt = EnsureUtc(plannedAtUtc),
            LocationName = NormalizeOptionalText(locationName, 250, "LocationName"),
            BudgetAmount = budgetAmount,
            CurrencyCode = currencyCode,
            CoverFileId = coverFileId,
            Status = initialStatus,
            ProgressPercent = 0,
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt,
            IsDeleted = false
        };
    }

    public void Update(
        string title,
        string? description,
        DateTime plannedAtUtc,
        string? locationName,
        decimal? budgetAmount,
        string? currencyCode,
        Guid? coverFileId,
        Guid updatedByUserId,
        DateTime updatedAt)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot update a soft-deleted date plan.");
        }

        if (Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
        {
            throw new InvalidOperationException("Date plan can only be updated in Draft or Planned status.");
        }

        ValidateBudget(budgetAmount, currencyCode);

        Title = ValidateRequiredText(title, 200, "Title");
        Description = NormalizeOptionalText(description, 2000, "Description");
        PlannedAt = EnsureUtc(plannedAtUtc);
        LocationName = NormalizeOptionalText(locationName, 250, "LocationName");
        BudgetAmount = budgetAmount;
        CurrencyCode = currencyCode;
        CoverFileId = coverFileId;
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt;
    }

    public void TransitionStatus(DatePlanStatus targetStatus, Guid updatedByUserId, DateTime updatedAt)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot change status of a soft-deleted date plan.");
        }

        if (!CanTransitionTo(Status, targetStatus))
        {
            throw new InvalidOperationException($"Invalid date plan status transition from {Status} to {targetStatus}.");
        }

        Status = targetStatus;
        if (targetStatus == DatePlanStatus.Cancelled)
        {
            CancelledAt = EnsureUtc(updatedAt);
        }
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt;
    }

    public void UpdateProgress(byte progressPercent, Guid updatedByUserId, DateTime updatedAt)
    {
        if (progressPercent > 100)
        {
            throw new InvalidOperationException("Progress percent cannot exceed 100.");
        }

        ProgressPercent = progressPercent;
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt;
    }

    public static bool CanTransitionTo(DatePlanStatus from, DatePlanStatus to)
    {
        return (from, to) switch
        {
            (DatePlanStatus.Draft, DatePlanStatus.Planned) => true,
            (DatePlanStatus.Draft, DatePlanStatus.Cancelled) => true,
            (DatePlanStatus.Draft, DatePlanStatus.Archived) => true,
            (DatePlanStatus.Planned, DatePlanStatus.Done) => true,
            (DatePlanStatus.Planned, DatePlanStatus.Cancelled) => true,
            (DatePlanStatus.Planned, DatePlanStatus.Archived) => true,
            (DatePlanStatus.Done, DatePlanStatus.Archived) => true,
            (DatePlanStatus.Cancelled, DatePlanStatus.Archived) => true,
            _ => false
        };
    }

    private static void ValidateBudget(decimal? budgetAmount, string? currencyCode)
    {
        if (budgetAmount.HasValue != (currencyCode is not null))
        {
            throw new InvalidOperationException("BudgetAmount and CurrencyCode must both be provided or both be null.");
        }

        if (budgetAmount.HasValue)
        {
            if (budgetAmount.Value <= 0m)
            {
                throw new InvalidOperationException("BudgetAmount must be greater than zero.");
            }

            if (currencyCode!.Length != 3 || !currencyCode.All(static c => c is >= 'A' and <= 'Z'))
            {
                throw new InvalidOperationException("CurrencyCode must be exactly 3 uppercase ASCII letters.");
            }
        }
    }

    private static string ValidateRequiredText(string value, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{fieldName} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new InvalidOperationException($"{fieldName} cannot exceed {maxLength} characters.");
        }

        return trimmed;
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new InvalidOperationException($"{fieldName} cannot exceed {maxLength} characters.");
        }

        return trimmed;
    }

    private static DateTime EnsureUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }
}
