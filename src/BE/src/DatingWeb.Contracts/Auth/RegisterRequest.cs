namespace DatingWeb.Contracts.Auth;

public sealed record RegisterRequest(
    string Email,
    string UserName,
    string Password,
    string DisplayName);
