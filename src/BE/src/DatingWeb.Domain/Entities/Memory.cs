using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class Memory : AuditableEntity
{
    public Guid CoupleId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string LocationName { get; private set; } = string.Empty;
    public decimal? Latitude { get; private set; }
    public decimal? Longitude { get; private set; }
    public DateOnly MemoryDate { get; private set; }
    public MemoryType Type { get; private set; }
    public string? Description { get; private set; }
    public bool IsFavorite { get; private set; }
    public MemoryVisibility Visibility { get; private set; } = MemoryVisibility.CoupleOnly;
    public MemoryStatus Status { get; private set; } = MemoryStatus.Active;
    public Guid CreatedByUserId { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
}
