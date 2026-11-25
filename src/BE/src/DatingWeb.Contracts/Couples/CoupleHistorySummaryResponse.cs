namespace DatingWeb.Contracts.Couples;

public sealed record CoupleHistorySummaryResponse(
    Guid Id,
    string? DisplayName,
    DateOnly RelationshipStartDate,
    DateTime? EndedAt,
    int DaysTogether,
    string Status,
    IReadOnlyCollection<CurrentCoupleMemberResponse> Members);
