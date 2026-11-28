using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class DatePlanDiaryNote : Entity
{
    public Guid DatePlanId { get; private set; }
    public Guid UserId { get; private set; }
    public string? Mood { get; private set; }
    public string Content { get; private set; } = string.Empty;
    public DiaryVisibility Visibility { get; private set; } = DiaryVisibility.CoupleOnly;
    public DateTime WrittenAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }
    public bool IsDeleted { get; private set; }

    public static DatePlanDiaryNote Create(
        Guid datePlanId,
        Guid userId,
        string content,
        string? mood,
        DiaryVisibility visibility,
        DateTime writtenAtUtc)
    {
        ValidateInvariants(content, mood, visibility);

        return new DatePlanDiaryNote
        {
            Id = Guid.NewGuid(),
            DatePlanId = datePlanId,
            UserId = userId,
            Mood = string.IsNullOrWhiteSpace(mood) ? null : mood.Trim(),
            Content = content.Trim(),
            Visibility = visibility,
            WrittenAt = writtenAtUtc,
            UpdatedAt = null,
            DeletedAt = null,
            IsDeleted = false
        };
    }

    public void Update(
        string content,
        string? mood,
        DiaryVisibility visibility,
        DateTime updatedAtUtc)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot update a soft-deleted diary note.");
        }

        ValidateInvariants(content, mood, visibility);

        Content = content.Trim();
        Mood = string.IsNullOrWhiteSpace(mood) ? null : mood.Trim();
        Visibility = visibility;
        UpdatedAt = updatedAtUtc;
    }

    public void SoftDelete(DateTime deletedAtUtc)
    {
        if (IsDeleted)
        {
            return;
        }

        IsDeleted = true;
        DeletedAt = deletedAtUtc;
        UpdatedAt = deletedAtUtc;
    }

    private static void ValidateInvariants(string content, string? mood, DiaryVisibility visibility)
    {
        if (string.IsNullOrWhiteSpace(content) || content.Trim().Length > 3000)
        {
            throw new InvalidOperationException("Diary note content must be between 1 and 3000 characters.");
        }

        if (!string.IsNullOrWhiteSpace(mood) && mood.Trim().Length > 30)
        {
            throw new InvalidOperationException("Diary note mood cannot exceed 30 characters.");
        }

        if (!Enum.IsDefined(visibility))
        {
            throw new InvalidOperationException("Diary visibility is invalid.");
        }
    }
}
