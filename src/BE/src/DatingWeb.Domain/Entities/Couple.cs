using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class Couple : AuditableEntity
{
    public string? DisplayName { get; private set; }
    public DateOnly RelationshipStartDate { get; private set; }
    public CoupleStatus Status { get; private set; } = CoupleStatus.Active;
    public DateTime? DisconnectedAt { get; private set; }
}
