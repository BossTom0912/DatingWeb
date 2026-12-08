namespace DatingWeb.Infrastructure.Auth;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    public int CodeLength { get; init; } = 6;
    public int CodeExpiryMinutes { get; init; } = 15;
    public int ResendCooldownSeconds { get; init; } = 60;
    public int MaxFailedAttempts { get; init; } = 5;
}
