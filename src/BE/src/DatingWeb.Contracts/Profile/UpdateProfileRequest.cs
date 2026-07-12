namespace DatingWeb.Contracts.Profile;

public sealed record UpdateProfileRequest(
    string DisplayName,
    string? Bio,
    DateOnly? BirthDate,
    Guid? AvatarFileId,
    byte? Gender);
