namespace DatingWeb.Contracts.Couples;

public sealed record CoupleDetailResponse(
    Guid Id,
    string? DisplayName,
    DateOnly RelationshipStartDate,
    DateTime? EndedAt,
    int DaysTogether,
    string Status,
    DateTime CreatedAt,
    IReadOnlyCollection<CurrentCoupleMemberResponse> Members);
