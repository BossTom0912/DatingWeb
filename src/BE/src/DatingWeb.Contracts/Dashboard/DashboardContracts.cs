namespace DatingWeb.Contracts.Dashboard;

public sealed record DashboardResponse(
    bool HasActiveCouple,
    DashboardCoupleResponse? Couple,
    DashboardPartnerResponse? Partner,
    int DaysTogether,
    DashboardSummariesResponse Summaries,
    IReadOnlyList<DashboardMilestoneResponse> UpcomingMilestones);

public sealed record DashboardCoupleResponse(
    Guid Id,
    string? DisplayName,
    DateOnly RelationshipStartDate,
    int DaysTogether,
    string Status);

public sealed record DashboardPartnerResponse(
    Guid UserId,
    string DisplayName,
    string? AvatarUrl);

public sealed record DashboardSummariesResponse(
    int MemoriesCount,
    int DatePlansCount,
    int FoodItemsCount,
    int ActivePiggyGoalsCount);

public sealed record DashboardMilestoneResponse(
    Guid Id,
    Guid? TemplateId,
    string Title,
    DateOnly TargetDate,
    int DaysUntil);
