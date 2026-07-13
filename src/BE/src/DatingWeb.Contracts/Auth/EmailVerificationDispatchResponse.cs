namespace DatingWeb.Contracts.Auth;

public sealed record EmailVerificationDispatchResponse(
    string Email,
    DateTime VerificationCodeExpiresAt);
