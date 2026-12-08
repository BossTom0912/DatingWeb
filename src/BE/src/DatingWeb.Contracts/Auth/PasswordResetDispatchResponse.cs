namespace DatingWeb.Contracts.Auth;

public sealed record PasswordResetDispatchResponse(
    string Message,
    int ExpiresInMinutes,
    int ResendCooldownSeconds);
