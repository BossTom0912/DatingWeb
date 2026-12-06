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
}
