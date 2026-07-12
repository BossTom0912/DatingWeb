namespace DatingWeb.Contracts.Auth;

public sealed record CurrentUserResponse(
    Guid Id,
    string? Email,
    string? UserName,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> Permissions);
