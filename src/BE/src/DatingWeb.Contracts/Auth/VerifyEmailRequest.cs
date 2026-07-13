namespace DatingWeb.Contracts.Auth;

public sealed record VerifyEmailRequest(
    string Email,
    string Code);
