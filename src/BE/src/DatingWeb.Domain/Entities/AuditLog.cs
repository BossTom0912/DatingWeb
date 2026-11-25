using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class AuditLog : Entity
{
    public Guid? ActorUserId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityName { get; private set; } = string.Empty;
    public Guid? EntityId { get; private set; }
    public string? OldValueJson { get; private set; }
    public string? NewValueJson { get; private set; }
    public Guid? EventId { get; private set; }
    public Guid? CorrelationId { get; private set; }
    public string? RequestPath { get; private set; }
    public string? HttpMethod { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static AuditLog Create(
        Guid? actorUserId,
        string action,
        string entityName,
        Guid? entityId,
        string? oldValueJson,
        string? newValueJson,
        Guid? eventId,
        Guid? correlationId,
        string? requestPath,
        string? httpMethod,
        string? ipAddress,
        string? userAgent,
        DateTime createdAt)
    {
        return new AuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            OldValueJson = oldValueJson,
            NewValueJson = newValueJson,
            EventId = eventId,
            CorrelationId = correlationId,
            RequestPath = requestPath,
            HttpMethod = httpMethod,
            IpAddress = ipAddress,
            UserAgent = userAgent,
            CreatedAt = createdAt
        };
    }
}
