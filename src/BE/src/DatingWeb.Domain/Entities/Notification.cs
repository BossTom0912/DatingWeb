using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class Notification : Entity
{
    public Guid UserId { get; private set; }
    public byte Type { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public string? DataJson { get; private set; }
    public DateTime? ReadAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
