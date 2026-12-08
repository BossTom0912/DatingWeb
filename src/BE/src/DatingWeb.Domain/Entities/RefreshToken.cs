using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public static class RefreshTokenRevocationReasons
{
    public const string PasswordReset = "PasswordReset";
    public const string PasswordChanged = "PasswordChanged";
}

public sealed class RefreshToken : Entity
{
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public string? RevokedReason { get; private set; }
    public string? DeviceInfo { get; private set; }
    public string? IpAddress { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static RefreshToken Create(
        Guid userId,
        string tokenHash,
        DateTime expiresAt,
        string? deviceInfo,
        string? ipAddress,
        DateTime createdAt)
    {
        return new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = expiresAt,
            DeviceInfo = deviceInfo,
            IpAddress = ipAddress,
            CreatedAt = createdAt
        };
    }

    public bool IsExpired(DateTime utcNow)
    {
        return ExpiresAt <= utcNow;
    }

    public bool IsRevoked()
    {
        return RevokedAt.HasValue;
    }

    public void Revoke(DateTime revokedAt, string? reason = null)
    {
        if (!RevokedAt.HasValue)
        {
            RevokedAt = revokedAt;
            RevokedReason = reason;
        }
    }
}
