using System.Text.Json;
using System.Text.Json.Nodes;
using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;

namespace DatingWeb.Infrastructure.Common;

public sealed class AuditWriter : IAuditWriter
{
    private static readonly HashSet<string> ExactSensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "code",
        "emailcode",
        "verificationcode",
        "otp",
        "password",
        "passwordhash",
        "oldpassword",
        "newpassword",
        "confirmpassword",
        "codehash",
        "token",
        "rawtoken",
        "refreshtoken",
        "accesstoken",
        "secret",
        "clientsecret",
        "signingkey",
        "smtppassword",
        "authorization",
        "pin",
        "cvv"
    };

    private static readonly string[] SensitiveSuffixes =
    {
        "password",
        "passwordhash",
        "token",
        "secret",
        "otp",
        "codehash",
        "verificationcode"
    };

    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public AuditWriter(DatingWebDbContext dbContext, TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    public void Stage(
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
        string? userAgent = null)
    {
        var sanitizedOld = SanitizeJson(oldValueJson);
        var sanitizedNew = SanitizeJson(newValueJson);

        var auditLog = AuditLog.Create(
            actorUserId,
            action,
            entityName,
            entityId,
            sanitizedOld,
            sanitizedNew,
            eventId,
            correlationId,
            requestPath,
            httpMethod,
            ipAddress,
            userAgent,
            _timeProvider.GetUtcNow().UtcDateTime);

        _dbContext.AuditLogs.Add(auditLog);
    }

    public static string? SanitizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            var node = JsonNode.Parse(json);
            if (node == null) return json;

            RedactNode(node);
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        }
        catch
        {
            // Do not persist raw sensitive data if parsing/sanitizing fails
            return "[UNPARSEABLE_DATA_REDACTED]";
        }
    }

    private static void RedactNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var property in obj.ToList())
            {
                if (IsSensitive(property.Key))
                {
                    obj[property.Key] = "[REDACTED]";
                }
                else if (property.Value != null)
                {
                    RedactNode(property.Value);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item != null)
                {
                    RedactNode(item);
                }
            }
        }
    }

    private static bool IsSensitive(string key)
    {
        if (ExactSensitiveKeys.Contains(key))
        {
            return true;
        }

        foreach (var suffix in SensitiveSuffixes)
        {
            if (key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
