namespace DatingWeb.Contracts.Profile;

public sealed record CurrentProfileResponse(
    Guid Id,
    string Email,
    string UserName,
    string DisplayName,
    string? Bio,
    DateOnly? BirthDate,
    byte? Gender,
    Guid? AvatarFileId,
    string? AvatarUrl,
    string AuraId,
    string Status,
    Guid? ActiveCoupleId);
