namespace DatingWeb.Application.Auth;

public sealed record GeneratedAccessToken(
    string AccessToken,
    DateTimeOffset ExpiresAt);
