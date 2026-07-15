using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class Couple : AuditableEntity
{
    public string? DisplayName { get; private set; }
    public DateOnly RelationshipStartDate { get; private set; }
    public CoupleStatus Status { get; private set; } = CoupleStatus.Active;
    public DateTime? DisconnectedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Couple Create(DateOnly relationshipStartDate, DateTime createdAt)
    {
        return new Couple
        {
            Id = Guid.NewGuid(),
            RelationshipStartDate = relationshipStartDate,
            Status = CoupleStatus.Active,
            CreatedAt = createdAt,
            IsDeleted = false
        };
    }

    public void Disconnect(DateTime disconnectedAt)
    {
        if (Status != CoupleStatus.Active)
        {
            throw new InvalidOperationException("Only an active couple can be disconnected.");
        }

        Status = CoupleStatus.Disconnected;
        DisconnectedAt = disconnectedAt;
        UpdatedAt = disconnectedAt;
    }
}
