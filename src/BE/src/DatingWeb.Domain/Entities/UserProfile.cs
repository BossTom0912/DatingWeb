using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class UserProfile : Entity
{
    public Guid UserId { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public Guid? AvatarFileId { get; private set; }
    public string? Bio { get; private set; }
    public DateOnly? BirthDate { get; private set; }
    public byte? Gender { get; private set; }
    public string AuraId { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static UserProfile Create(Guid userId, string displayName, string auraId, DateTime createdAt)
    {
        return new UserProfile
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DisplayName = displayName,
            AuraId = auraId,
            CreatedAt = createdAt
        };
    }

    public void UpdateProfile(
        string displayName,
        string? bio,
        DateOnly? birthDate,
        Guid? avatarFileId,
        byte? gender,
        DateTime updatedAt)
    {
        DisplayName = displayName;
        Bio = bio;
        BirthDate = birthDate;
        AvatarFileId = avatarFileId;
        Gender = gender;
        UpdatedAt = updatedAt;
    }

    public void RegenerateAuraId(string auraId, DateTime updatedAt)
    {
        AuraId = auraId;
        UpdatedAt = updatedAt;
    }
}
