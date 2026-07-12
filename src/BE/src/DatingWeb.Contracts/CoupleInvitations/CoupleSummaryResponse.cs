namespace DatingWeb.Contracts.CoupleInvitations;

public sealed record CoupleSummaryResponse(
    Guid CoupleId,
    string? DisplayName,
    DateOnly RelationshipStartDate,
    string Status);
