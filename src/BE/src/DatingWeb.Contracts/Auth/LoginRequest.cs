namespace DatingWeb.Contracts.Auth;

public sealed record LoginRequest(
    string Login,
    string Password);
