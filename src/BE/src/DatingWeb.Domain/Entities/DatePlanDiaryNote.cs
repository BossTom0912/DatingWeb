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
}
