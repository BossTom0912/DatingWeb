using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class User : AuditableEntity
{
    public string Email { get; private set; } = string.Empty;
    public string NormalizedEmail { get; private set; } = string.Empty;
    public string UserName { get; private set; } = string.Empty;
    public string NormalizedUserName { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string SecurityStamp { get; private set; } = string.Empty;
    public string? PhoneNumber { get; private set; }
    public bool EmailConfirmed { get; private set; }
    public UserStatus Status { get; private set; } = UserStatus.Active;
    public DateTime? LastLoginAt { get; private set; }
    public string? LockReason { get; private set; }
    public DateTime? LockedAt { get; private set; }
    public Guid? LockedByUserId { get; private set; }

    public static User Create(
        string email,
        string normalizedEmail,
        string userName,
        string normalizedUserName,
        string passwordHash,
        DateTime createdAt)
    {
        return new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = normalizedEmail,
            UserName = userName,
            NormalizedUserName = normalizedUserName,
            PasswordHash = passwordHash,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            EmailConfirmed = false,
            Status = UserStatus.Active,
            CreatedAt = createdAt,
            IsDeleted = false
        };
    }

    public void SetPasswordHash(string passwordHash)
    {
        PasswordHash = passwordHash;
    }

    public void RotateSecurityStamp(DateTime updatedAt)
    {
        SecurityStamp = Guid.NewGuid().ToString("N");
        UpdatedAt = updatedAt;
    }

    public void ConfirmEmail(DateTime confirmedAt)
    {
        EmailConfirmed = true;
        UpdatedAt = confirmedAt;
    }

    public void RecordLogin(DateTime loggedInAt)
    {
        LastLoginAt = loggedInAt;
        UpdatedAt = loggedInAt;
    }

    public void DiscardUnconfirmedRegistration(DateTime discardedAt)
    {
        if (EmailConfirmed)
        {
            throw new InvalidOperationException("A confirmed user cannot be discarded as a pending registration.");
        }

        SecurityStamp = Guid.NewGuid().ToString("N");
        IsDeleted = true;
        DeletedAt = discardedAt;
        UpdatedAt = discardedAt;
    }

    public void Lock(string reason, Guid lockedByUserId, DateTime lockedAtUtc)
    {
        if (IsDeleted || Status == UserStatus.Deleted)
        {
            throw new InvalidOperationException("Cannot lock a deleted user.");
        }

        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > 500)
        {
            throw new InvalidOperationException("Lock reason must be between 1 and 500 characters.");
        }

        Status = UserStatus.Locked;
        LockReason = trimmedReason;
        LockedAt = lockedAtUtc;
        LockedByUserId = lockedByUserId;
        SecurityStamp = Guid.NewGuid().ToString("N");
        UpdatedAt = lockedAtUtc;
    }

    public void Unlock(DateTime unlockedAtUtc)
    {
        if (IsDeleted || Status == UserStatus.Deleted)
        {
            throw new InvalidOperationException("Cannot unlock a deleted user.");
        }

        Status = UserStatus.Active;
        LockReason = null;
        LockedAt = null;
        LockedByUserId = null;
        UpdatedAt = unlockedAtUtc;
    }

    public void SoftDeleteByAdmin(string reason, Guid actorUserId, DateTime deletedAtUtc)
    {
        if (IsDeleted || Status == UserStatus.Deleted)
        {
            return;
        }

        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > 500)
        {
            throw new InvalidOperationException("Delete reason must be between 1 and 500 characters.");
        }

        Status = UserStatus.Deleted;
        LockReason = trimmedReason;
        LockedAt = deletedAtUtc;
        LockedByUserId = actorUserId;
        SecurityStamp = Guid.NewGuid().ToString("N");
        IsDeleted = true;
        DeletedAt = deletedAtUtc;
        UpdatedAt = deletedAtUtc;
    }
}
