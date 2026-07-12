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
    public Guid? CoverFileId { get; private set; }
    public DatePlanStatus Status { get; private set; } = DatePlanStatus.Draft;
    public byte ProgressPercent { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
}
