namespace DatingWeb.Infrastructure.Auth;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public int PasswordMinLength { get; init; } = 8;
    public int PasswordMaxLength { get; init; } = 128;
    public string AuraIdPrefix { get; init; } = "AURA";
    public string AuraIdAllowedCharacters { get; init; } = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public int AuraIdRandomLength { get; init; } = 6;
    public int AuraIdMaxGenerationAttempts { get; init; } = 20;
    public bool AuraIdAllowUserRegenerate { get; init; } = true;
}
