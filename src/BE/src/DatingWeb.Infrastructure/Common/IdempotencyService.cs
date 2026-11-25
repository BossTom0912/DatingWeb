using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Common;

public sealed class IdempotencyService : IIdempotencyService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public IdempotencyService(DatingWebDbContext dbContext, TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    public string ComputePayloadHash(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return ComputeSha256(string.Empty);
        }

        try
        {
            var node = JsonNode.Parse(rawJson);
            if (node == null)
            {
                return ComputeSha256(string.Empty);
            }

            var canonical = CanonicalizeNode(node);
            var canonicalJson = canonical?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? string.Empty;
            return ComputeSha256(canonicalJson);
        }
        catch
        {
            // If not valid json, hash the raw trimmed text
            return ComputeSha256(rawJson.Trim());
        }
    }

    public async Task<IdempotencyReplayResult> CheckOrReplayAsync(
        string? idempotencyKeyHeader,
        Guid actorUserId,
        string operationName,
        string? resourceIdOrCoupleId,
        string? rawPayloadJson,
        Func<CancellationToken, Task<bool>> isReadOnlyCheck,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKeyHeader))
        {
            return IdempotencyReplayResult.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Idempotency-Key header is required.");
        }

        if (!TryParseUuidV4(idempotencyKeyHeader, out var idempotencyKey))
        {
            return IdempotencyReplayResult.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Idempotency-Key header must be a valid UUID v4.");
        }

        var scope = BuildScope(actorUserId, operationName, resourceIdOrCoupleId, idempotencyKey);
        var payloadHash = ComputePayloadHash(rawPayloadJson);

        var existingRecord = await _dbContext.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.KeyScope == scope, cancellationToken);

        if (existingRecord == null)
        {
            return IdempotencyReplayResult.NoReplay();
        }

        // Key exists: check payload hash match
        if (!string.Equals(existingRecord.RequestPayloadHash, payloadHash, StringComparison.OrdinalIgnoreCase))
        {
            return IdempotencyReplayResult.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch,
                "Idempotency key reused with different request payload.");
        }

        // Re-check permissions and read-only status before replay
        var isReadOnly = await isReadOnlyCheck(cancellationToken);
        if (isReadOnly)
        {
            return IdempotencyReplayResult.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CoupleDisconnectedReadonly,
                "Couple is disconnected, cannot perform write mutations.");
        }

        return IdempotencyReplayResult.Replay(
            existingRecord.ResponseStatusCode,
            existingRecord.ResponseBodyJson);
    }

    public void StageSnapshot(
        string idempotencyKeyHeader,
        Guid actorUserId,
        string operationName,
        string? resourceIdOrCoupleId,
        string? rawPayloadJson,
        int statusCode,
        string responseBodyJson,
        TimeSpan? ttl = null)
    {
        if (!TryParseUuidV4(idempotencyKeyHeader, out var idempotencyKey))
        {
            throw new ArgumentException("Idempotency key must be a valid UUID v4.", nameof(idempotencyKeyHeader));
        }

        var scope = BuildScope(actorUserId, operationName, resourceIdOrCoupleId, idempotencyKey);
        var payloadHash = ComputePayloadHash(rawPayloadJson);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var expiresAt = ttl.HasValue ? now.Add(ttl.Value) : (DateTime?)null;

        var record = IdempotencyRecord.Create(
            scope,
            idempotencyKey,
            actorUserId,
            operationName,
            resourceIdOrCoupleId,
            payloadHash,
            statusCode,
            responseBodyJson,
            now,
            expiresAt);

        _dbContext.IdempotencyRecords.Add(record);
    }

    public static string BuildScope(Guid actorUserId, string operationName, string? resourceIdOrCoupleId, Guid idempotencyKey)
    {
        return $"{actorUserId}:{operationName}:{resourceIdOrCoupleId ?? string.Empty}:{idempotencyKey}";
    }

    public static bool TryParseUuidV4(string? input, out Guid guid)
    {
        guid = Guid.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        if (!Guid.TryParse(input, out var parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        var formatted = parsed.ToString("D");
        if (formatted.Length != 36)
        {
            return false;
        }

        // UUID version 4: character at index 14 must be '4'
        if (formatted[14] != '4')
        {
            return false;
        }

        // UUID RFC 4122 variant: character at index 19 must be '8', '9', 'a', 'b', 'A', 'B'
        var variantChar = formatted[19];
        if (variantChar != '8' && variantChar != '9' &&
            variantChar != 'a' && variantChar != 'b' &&
            variantChar != 'A' && variantChar != 'B')
        {
            return false;
        }

        guid = parsed;
        return true;
    }

    private static JsonNode? CanonicalizeNode(JsonNode? node)
    {
        if (node == null)
        {
            return null;
        }

        if (node is JsonObject obj)
        {
            var sortedObj = new JsonObject();
            foreach (var property in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                sortedObj[property.Key] = CanonicalizeNode(property.Value);
            }
            return sortedObj;
        }

        if (node is JsonArray arr)
        {
            var resultArr = new JsonArray();
            foreach (var item in arr)
            {
                resultArr.Add(CanonicalizeNode(item));
            }
            return resultArr;
        }

        if (node is JsonValue val)
        {
            var kind = val.GetValueKind();
            if (kind == JsonValueKind.String)
            {
                var str = val.GetValue<string>();
                return JsonValue.Create(str.Trim());
            }

            if (kind == JsonValueKind.Number)
            {
                if (val.TryGetValue<decimal>(out var dec))
                {
                    var normalizedStr = dec.ToString("0.############################", CultureInfo.InvariantCulture);
                    return JsonNode.Parse(normalizedStr);
                }

                return val.DeepClone();
            }

            if (kind == JsonValueKind.True) return JsonValue.Create(true);
            if (kind == JsonValueKind.False) return JsonValue.Create(false);
            if (kind == JsonValueKind.Null) return null;

            return val.DeepClone();
        }

        return node.DeepClone();
    }

    private static string ComputeSha256(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
