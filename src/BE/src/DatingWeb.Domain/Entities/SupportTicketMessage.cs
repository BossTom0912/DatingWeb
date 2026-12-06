using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class SupportTicketMessage : Entity
{
    public const int MaxMessageLength = 3000;

    public Guid TicketId { get; private set; }
    public Guid SenderUserId { get; private set; }
    public string Message { get; private set; } = string.Empty;
    public Guid? AttachmentFileId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static SupportTicketMessage Create(
        Guid ticketId,
        Guid senderUserId,
        string message,
        Guid? attachmentFileId,
        DateTime createdAtUtc)
    {
        if (ticketId == Guid.Empty)
        {
            throw new InvalidOperationException("Ticket ID is required.");
        }

        if (senderUserId == Guid.Empty)
        {
            throw new InvalidOperationException("Sender user ID is required.");
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new InvalidOperationException("Message content is required.");
        }

        var trimmed = message.Trim();
        if (trimmed.Length > MaxMessageLength)
        {
            throw new InvalidOperationException($"Message cannot exceed {MaxMessageLength} characters.");
        }

        return new SupportTicketMessage
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            SenderUserId = senderUserId,
            Message = trimmed,
            AttachmentFileId = attachmentFileId,
            CreatedAt = createdAtUtc.Kind == DateTimeKind.Utc
                ? createdAtUtc
                : DateTime.SpecifyKind(createdAtUtc.ToUniversalTime(), DateTimeKind.Utc)
        };
    }
}
