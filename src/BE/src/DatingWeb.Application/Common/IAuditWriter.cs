namespace DatingWeb.Application.Common;

public interface IAuditWriter
{
    void Stage(
        Guid? actorUserId,
        string action,
        string entityName,
        Guid? entityId,
        string? oldValueJson = null,
        string? newValueJson = null,
        Guid? eventId = null,
        Guid? correlationId = null,
        string? requestPath = null,
        string? httpMethod = null,
        string? ipAddress = null,
        string? userAgent = null);
}
