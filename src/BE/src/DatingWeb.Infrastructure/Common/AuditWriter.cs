using System.Text.Json;
using System.Text.Json.Nodes;
using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;

namespace DatingWeb.Infrastructure.Common;

public sealed class AuditWriter : IAuditWriter
{
    private const int MaxRequestPathLength = 500;
    private const int MaxHttpMethodLength = 10;
    private const int MaxIpAddressLength = 64;
    private const int MaxUserAgentLength = 500;
    private static readonly HashSet<string> ExactSensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "code",
        "emailcode",
        "verificationcode",
        "resetcode",
        "passwordresetcode",
        "otp",
        "password",
        "passwordhash",
        "password_hash",
        "oldpassword",
        "newpassword",
        "confirmpassword",
        "codehash",
        "token",
        "rawtoken",
        "refreshtoken",
        "refresh_token",
        "accesstoken",
        "access_token",
        "id_token",
        "jwt",
        "securitystamp",
        "security_stamp",
        "secret",
        "clientsecret",
        "signingkey",
        "signing_key",
        "smtppassword",
        "smtp_password",
        "apikey",
        "api_key",
        "connectionstring",
        "authorization",
        "cookie",
        "set-cookie",
        "pin",
        "cvv"
    };

    private static readonly string[] SensitiveSuffixes =
    {
        "password",
        "passwordhash",
        "password_hash",
        "token",
        "_token",
        "secret",
        "_secret",
        "otp",
        "_otp",
        "codehash",
        "verificationcode",
        "apikey",
        "api_key",
        "connectionstring"
    };

    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public AuditWriter(
        DatingWebDbContext dbContext,
        TimeProvider timeProvider,
        IHttpContextAccessor? httpContextAccessor = null)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
        _httpContextAccessor = httpContextAccessor;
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
        var httpContext = _httpContextAccessor?.HttpContext;
        if (httpContext is not null)
        {
            correlationId ??= ResolveCorrelationId(httpContext);
            requestPath ??= NormalizeAndTruncate(httpContext.Request.Path.Value, MaxRequestPathLength);
            httpMethod ??= NormalizeAndTruncate(httpContext.Request.Method, MaxHttpMethodLength);
            ipAddress ??= NormalizeAndTruncate(httpContext.Connection.RemoteIpAddress?.ToString(), MaxIpAddressLength);
            userAgent ??= NormalizeAndTruncate(httpContext.Request.Headers.UserAgent.ToString(), MaxUserAgentLength);
        }
        else
        {
            requestPath = NormalizeAndTruncate(requestPath, MaxRequestPathLength);
            httpMethod = NormalizeAndTruncate(httpMethod, MaxHttpMethodLength);
            ipAddress = NormalizeAndTruncate(ipAddress, MaxIpAddressLength);
            userAgent = NormalizeAndTruncate(userAgent, MaxUserAgentLength);
        }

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

    private static Guid ResolveCorrelationId(HttpContext httpContext)
    {
        if (httpContext.Items.TryGetValue(CorrelationIdConstants.HttpContextItemKey, out var existing)
            && existing is Guid existingGuid
            && existingGuid != Guid.Empty)
        {
            return existingGuid;
        }

        Guid resolved;
        if (httpContext.Request.Headers.TryGetValue(CorrelationIdConstants.HeaderName, out var headerValues)
            && headerValues.Count == 1
            && CorrelationIdConstants.TryParseValid(headerValues[0], out var headerGuid))
        {
            resolved = headerGuid;
        }
        else if (CorrelationIdConstants.TryParseValid(httpContext.TraceIdentifier, out var traceGuid))
        {
            resolved = traceGuid;
        }
        else
        {
            resolved = Guid.NewGuid();
        }

        httpContext.Items[CorrelationIdConstants.HttpContextItemKey] = resolved;
        return resolved;
    }

    private static string? NormalizeAndTruncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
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
