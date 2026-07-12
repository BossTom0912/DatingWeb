namespace DatingWeb.Contracts.Profile;

public sealed record AuraLookupResponse(
    string AuraId,
    string DisplayName,
    string? AvatarUrl);
