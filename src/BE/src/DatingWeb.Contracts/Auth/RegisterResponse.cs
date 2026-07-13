namespace DatingWeb.Contracts.Auth;

public sealed record RegisterResponse(
    Guid Id,
    string Email,
    string UserName,
    string DisplayName,
    string AuraId,
    bool RequiresEmailVerification,
    DateTime VerificationCodeExpiresAt);
