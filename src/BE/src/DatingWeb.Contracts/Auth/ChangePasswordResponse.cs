namespace DatingWeb.Contracts.Auth;

public sealed record ChangePasswordResponse(
    string Message,
    int RevokedRefreshTokenCount);
