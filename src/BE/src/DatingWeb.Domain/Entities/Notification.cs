using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class Notification : Entity
{
    public Guid UserId { get; private set; }
    public byte Type { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public string? DataJson { get; private set; }
    public Guid? EventId { get; private set; }
    public DateTime? ReadAt { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static Notification Create(
        Guid userId,
        byte type,
        string title,
        string message,
        string? dataJson,
        Guid? eventId,
        DateTime createdAt)
    {
        return new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = type,
            Title = title,
            Message = message,
            DataJson = dataJson,
            EventId = eventId,
            CreatedAt = createdAt
        };
    }

    public void MarkAsRead(DateTime readAt)
    {
        if (!ReadAt.HasValue)
        {
            ReadAt = readAt;
        }
    }
}
