namespace DatingWeb.Contracts.Common;

public sealed record HealthCheckResponse(
    string ApplicationAssembly,
    DateTimeOffset ServerTimeUtc);
