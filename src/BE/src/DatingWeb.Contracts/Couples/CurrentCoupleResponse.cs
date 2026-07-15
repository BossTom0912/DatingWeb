namespace DatingWeb.Contracts.Couples;

public sealed record CurrentCoupleResponse(
    Guid Id,
    string? DisplayName,
    DateOnly RelationshipStartDate,
    int DaysTogether,
    string Status,
    IReadOnlyCollection<CurrentCoupleMemberResponse> Members);

public sealed record CurrentCoupleMemberResponse(
    Guid UserId,
    string DisplayName,
    string? AvatarUrl,
    string MemberRole);

public sealed record DisconnectCoupleResponse(
    Guid CoupleId,
    string Status,
    DateTime DisconnectedAt);
