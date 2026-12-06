using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class PendingRegistration : Entity
{
    public string Email { get; private set; } = string.Empty;
    public string NormalizedEmail { get; private set; } = string.Empty;
    public string UserName { get; private set; } = string.Empty;
    public string NormalizedUserName { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string CodeHash { get; private set; } = string.Empty;
    public DateTime ExpiresAt { get; private set; }
    public DateTime LastCodeSentAt { get; private set; }
    public int FailedAttemptCount { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static PendingRegistration Create(
        string email,
        string normalizedEmail,
        string userName,
        string normalizedUserName,
        string displayName,
        string passwordHash,
        string codeHash,
        DateTime expiresAt,
        DateTime createdAt)
    {
        return new PendingRegistration
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = normalizedEmail,
            UserName = userName,
            NormalizedUserName = normalizedUserName,
            DisplayName = displayName,
            PasswordHash = passwordHash,
            CodeHash = codeHash,
            ExpiresAt = expiresAt,
            LastCodeSentAt = createdAt,
            CreatedAt = createdAt
        };
    }

    public void ReplaceVerificationCode(string codeHash, DateTime expiresAt, DateTime sentAt)
    {
        CodeHash = codeHash;
        ExpiresAt = expiresAt;
        LastCodeSentAt = sentAt;
        FailedAttemptCount = 0;
    }

    public void RefreshRegistration(
        string userName,
        string normalizedUserName,
        string displayName,
        string passwordHash,
        string codeHash,
        DateTime expiresAt,
        DateTime sentAt)
    {
        UserName = userName;
        NormalizedUserName = normalizedUserName;
        DisplayName = displayName;
        PasswordHash = passwordHash;
        CodeHash = codeHash;
        ExpiresAt = expiresAt;
        LastCodeSentAt = sentAt;
        FailedAttemptCount = 0;
    }

    public void RecordFailedAttempt()
    {
        FailedAttemptCount++;
    }
}
