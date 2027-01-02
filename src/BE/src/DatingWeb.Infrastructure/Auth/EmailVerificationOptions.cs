namespace DatingWeb.Infrastructure.Auth;

public sealed class EmailVerificationOptions
{
    public const string SectionName = "EmailVerification";
    public const int DefaultSmtpTimeoutSeconds = 15;
    public const int MinSmtpTimeoutSeconds = 1;
    public const int MaxSmtpTimeoutSeconds = 120;

    public int CodeLength { get; init; } = 6;
    public int CodeExpiryMinutes { get; init; } = 10;
    public int ResendCooldownSeconds { get; init; } = 60;
    public int MaxFailedAttempts { get; init; } = 5;
    public string SmtpHost { get; init; } = string.Empty;
    public int SmtpPort { get; init; } = 587;
    public bool UseSsl { get; init; } = true;
    public string SmtpUserName { get; init; } = string.Empty;
    public string SmtpPassword { get; init; } = string.Empty;
    public string SenderEmail { get; init; } = string.Empty;
    public string SenderName { get; init; } = "Aura of Intimacy";
    public int SmtpTimeoutSeconds { get; init; } = DefaultSmtpTimeoutSeconds;
}
