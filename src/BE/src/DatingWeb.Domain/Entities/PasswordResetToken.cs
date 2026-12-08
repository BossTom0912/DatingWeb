using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class PasswordResetToken : Entity
{
    public Guid UserId { get; private set; }
    public string NormalizedEmail { get; private set; } = string.Empty;
    public string CodeHash { get; private set; } = string.Empty;
    public DateTime ExpiresAt { get; private set; }
    public DateTime LastCodeSentAt { get; private set; }
    public int FailedAttemptCount { get; private set; }
    public DateTime? UsedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static PasswordResetToken Create(
        Guid userId,
        string normalizedEmail,
        string codeHash,
        DateTime expiresAt,
        DateTime createdAt)
    {
        return new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            NormalizedEmail = normalizedEmail,
            CodeHash = codeHash,
            ExpiresAt = expiresAt,
            LastCodeSentAt = createdAt,
            FailedAttemptCount = 0,
            UsedAt = null,
            CreatedAt = createdAt
        };
    }

    public void SetCodeHash(string codeHash)
    {
        CodeHash = codeHash;
    }

    public void RecordFailedAttempt()
    {
        FailedAttemptCount++;
    }

    public void MarkUsed(DateTime usedAt)
    {
        UsedAt ??= usedAt;
    }
}
