using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class CoupleInvitation : Entity
{
    public Guid SenderUserId { get; private set; }
    public Guid? ReceiverUserId { get; private set; }
    public string ReceiverAuraId { get; private set; } = string.Empty;
    public CoupleInvitationStatus Status { get; private set; } = CoupleInvitationStatus.Pending;
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RespondedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static CoupleInvitation Create(
        Guid senderUserId,
        Guid receiverUserId,
        string receiverAuraId,
        DateTime expiresAt,
        DateTime createdAt)
    {
        return new CoupleInvitation
        {
            Id = Guid.NewGuid(),
            SenderUserId = senderUserId,
            ReceiverUserId = receiverUserId,
            ReceiverAuraId = receiverAuraId,
            Status = CoupleInvitationStatus.Pending,
            ExpiresAt = expiresAt,
            CreatedAt = createdAt
        };
    }

    public void Accept(DateTime respondedAt)
    {
        Status = CoupleInvitationStatus.Accepted;
        RespondedAt = respondedAt;
    }

    public void Reject(DateTime respondedAt)
    {
        Status = CoupleInvitationStatus.Rejected;
        RespondedAt = respondedAt;
    }

    public void Cancel(DateTime respondedAt)
    {
        Status = CoupleInvitationStatus.Cancelled;
        RespondedAt = respondedAt;
    }

    public void Expire(DateTime respondedAt)
    {
        Status = CoupleInvitationStatus.Expired;
        RespondedAt = respondedAt;
    }
}
