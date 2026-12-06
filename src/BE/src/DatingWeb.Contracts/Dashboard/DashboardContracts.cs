namespace DatingWeb.Contracts.Dashboard;

public sealed record DashboardResponse(
    bool HasActiveCouple,
    DashboardCoupleResponse? Couple,
    DashboardPartnerResponse? Partner,
    int DaysTogether,
    DashboardSummariesResponse Summaries,
    IReadOnlyList<DashboardMilestoneResponse> UpcomingMilestones,
    string? HeroBackgroundUrl = null,
    DashboardHeroSyncRequestResponse? PendingHeroSync = null);

public sealed record DashboardCoupleResponse(
    Guid Id,
    string? DisplayName,
    DateOnly RelationshipStartDate,
    int DaysTogether,
    string Status);

public sealed record DashboardPartnerResponse(
    Guid UserId,
    string DisplayName,
    string? AvatarUrl,
    string? AccountStatus = null);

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

public sealed record DashboardHeroSyncRequestResponse(
    Guid Id,
    Guid ProposedByUserId,
    string ProposedByDisplayName,
    Guid TargetUserId,
    Guid FileId,
    string ImageUrl,
    string Status,
    DateTime CreatedAt);
