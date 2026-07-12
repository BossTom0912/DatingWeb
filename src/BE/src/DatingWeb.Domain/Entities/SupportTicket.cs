using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class SupportTicket : Entity
{
    public Guid UserId { get; private set; }
    public string Subject { get; private set; } = string.Empty;
    public SupportTicketStatus Status { get; private set; } = SupportTicketStatus.Open;
    public SupportTicketPriority Priority { get; private set; } = SupportTicketPriority.Normal;
    public Guid? AssignedManagerId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
}
