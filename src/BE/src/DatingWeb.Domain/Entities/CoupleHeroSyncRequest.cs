using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

/// <summary>
/// Tracks a partner sync invitation when one member uploads a new Home hero background image.
/// </summary>
public sealed class CoupleHeroSyncRequest : Entity
{
    public Guid CoupleId { get; private set; }
    public Guid ProposedByUserId { get; private set; }
    public Guid TargetUserId { get; private set; }
    public Guid FileId { get; private set; }
    public CoupleHeroSyncRequestStatus Status { get; private set; } = CoupleHeroSyncRequestStatus.Pending;
    public DateTime CreatedAt { get; private set; }
    public DateTime? RespondedAt { get; private set; }

    public static CoupleHeroSyncRequest Create(
        Guid coupleId,
        Guid proposedByUserId,
        Guid targetUserId,
        Guid fileId,
        DateTime createdAt)
    {
        return new CoupleHeroSyncRequest
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            ProposedByUserId = proposedByUserId,
            TargetUserId = targetUserId,
            FileId = fileId,
            Status = CoupleHeroSyncRequestStatus.Pending,
            CreatedAt = createdAt
        };
    }

    public void Accept(DateTime respondedAt)
    {
        EnsurePending();
        Status = CoupleHeroSyncRequestStatus.Accepted;
        RespondedAt = respondedAt;
    }

    public void Decline(DateTime respondedAt)
    {
        EnsurePending();
        Status = CoupleHeroSyncRequestStatus.Declined;
        RespondedAt = respondedAt;
    }

    public void Supersede(DateTime respondedAt)
    {
        if (Status != CoupleHeroSyncRequestStatus.Pending)
        {
            return;
        }

        Status = CoupleHeroSyncRequestStatus.Superseded;
        RespondedAt = respondedAt;
    }

    private void EnsurePending()
    {
        if (Status != CoupleHeroSyncRequestStatus.Pending)
        {
            throw new InvalidOperationException("Hero background sync request is no longer pending.");
        }
    }
}
