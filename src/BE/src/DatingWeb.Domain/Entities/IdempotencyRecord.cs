using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class IdempotencyRecord : Entity
{
    public string KeyScope { get; private set; } = string.Empty;
    public Guid IdempotencyKey { get; private set; }
    public Guid ActorUserId { get; private set; }
    public string OperationName { get; private set; } = string.Empty;
    public string? ResourceId { get; private set; }
    public string RequestPayloadHash { get; private set; } = string.Empty;
    public int ResponseStatusCode { get; private set; }
    public string ResponseBodyJson { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }

    private IdempotencyRecord() { }

    public static IdempotencyRecord Create(
        string keyScope,
        Guid idempotencyKey,
        Guid actorUserId,
        string operationName,
        string? resourceId,
        string requestPayloadHash,
        int responseStatusCode,
        string responseBodyJson,
        DateTime createdAt,
        DateTime? expiresAt = null)
    {
        return new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            KeyScope = keyScope,
            IdempotencyKey = idempotencyKey,
            ActorUserId = actorUserId,
            OperationName = operationName,
            ResourceId = resourceId,
            RequestPayloadHash = requestPayloadHash,
            ResponseStatusCode = responseStatusCode,
            ResponseBodyJson = responseBodyJson,
            CreatedAt = createdAt,
            ExpiresAt = expiresAt
        };
    }
}
