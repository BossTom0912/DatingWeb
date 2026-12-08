namespace DatingWeb.Contracts.Common;

public static class ReadinessHealthStatuses
{
    public const string Ready = "Ready";
    public const string Healthy = "Healthy";
    public const string Unhealthy = "Unhealthy";
}

public static class ReadinessCheckNames
{
    public const string Database = "Database";
    public const string FileStorage = "FileStorage";
}

public sealed record ReadinessHealthCheckItem(
    string Name,
    string Status);

public sealed record ReadinessHealthResponse(
    string Status,
    DateTimeOffset ServerTimeUtc,
    IReadOnlyCollection<ReadinessHealthCheckItem> Checks);
