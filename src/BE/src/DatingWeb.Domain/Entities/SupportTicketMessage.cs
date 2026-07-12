using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class SupportTicketMessage : Entity
{
    public Guid TicketId { get; private set; }
    public Guid SenderUserId { get; private set; }
    public string Message { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
}
