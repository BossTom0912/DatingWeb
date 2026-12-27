namespace DatingWeb.Application.Common;

public static class CorrelationIdConstants
{
    public const string HttpContextItemKey = "DatingWeb.Audit.CorrelationId";
    public const string HeaderName = "X-Correlation-Id";
    public const string LogPropertyName = "CorrelationId";
    public const int MaxHeaderLength = 64;

    public static bool TryParseValid(string? rawValue, out Guid correlationId)
    {
        correlationId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(rawValue)
            || rawValue.Length > MaxHeaderLength
            || rawValue.IndexOfAny(['\r', '\n']) >= 0)
        {
            return false;
        }

        if (!Guid.TryParse(rawValue, out var parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        correlationId = parsed;
        return true;
    }
}
