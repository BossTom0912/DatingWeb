using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class CoupleInvitation : Entity
{
    public const int MaxMessageLength = 200;

    public Guid SenderUserId { get; private set; }
    public Guid? ReceiverUserId { get; private set; }
    public string ReceiverAuraId { get; private set; } = string.Empty;
    public string? Message { get; private set; }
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
        DateTime createdAt,
        string? message = null)
    {
        var normalizedMessage = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        if (normalizedMessage is not null && normalizedMessage.Length > MaxMessageLength)
        {
            throw new InvalidOperationException($"Invitation message cannot exceed {MaxMessageLength} characters.");
        }

        return new CoupleInvitation
        {
            Id = Guid.NewGuid(),
            SenderUserId = senderUserId,
            ReceiverUserId = receiverUserId,
            ReceiverAuraId = receiverAuraId,
            Message = normalizedMessage,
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
