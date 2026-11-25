namespace DatingWeb.Application.Common;

public sealed record IdempotencyReplayResult(
    bool IsReplay,
    int StatusCode,
    string? ResponseBodyJson,
    ApplicationResultStatus? ErrorStatus = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static IdempotencyReplayResult NoReplay() =>
        new(false, 0, null);

    public static IdempotencyReplayResult Replay(int statusCode, string responseBodyJson) =>
        new(true, statusCode, responseBodyJson);

    public static IdempotencyReplayResult Failure(ApplicationResultStatus status, string code, string message, int? customStatusCode = null) =>
        new(false, customStatusCode ?? MapToHttpStatusCode(status), null, status, code, message);

    public static int MapToHttpStatusCode(ApplicationResultStatus status) => status switch
    {
        ApplicationResultStatus.Ok => 200,
        ApplicationResultStatus.Created => 201,
        ApplicationResultStatus.ValidationError => 400,
        ApplicationResultStatus.Unauthorized => 401,
        ApplicationResultStatus.Forbidden => 403,
        ApplicationResultStatus.NotFound => 404,
        ApplicationResultStatus.Conflict => 409,
        ApplicationResultStatus.ServiceUnavailable => 503,
        ApplicationResultStatus.InternalServerError => 500,
        _ => 500
    };
}

public interface IIdempotencyService
{
    string ComputePayloadHash(string? rawJson);

    Task<IdempotencyReplayResult> CheckOrReplayAsync(
        string? idempotencyKeyHeader,
        Guid actorUserId,
        string operationName,
        string? resourceIdOrCoupleId,
        string? rawPayloadJson,
        Func<CancellationToken, Task<bool>> isReadOnlyCheck,
        CancellationToken cancellationToken = default);

    void StageSnapshot(
        string idempotencyKeyHeader,
        Guid actorUserId,
        string operationName,
        string? resourceIdOrCoupleId,
        string? rawPayloadJson,
        int statusCode,
        string responseBodyJson,
        TimeSpan? ttl = null);
}
