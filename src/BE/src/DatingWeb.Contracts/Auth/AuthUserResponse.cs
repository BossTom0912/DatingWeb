namespace DatingWeb.Contracts.Auth;

public sealed record AuthUserResponse(
    Guid Id,
    string Email,
    string UserName,
    string? DisplayName,
    IReadOnlyCollection<string> Roles);
