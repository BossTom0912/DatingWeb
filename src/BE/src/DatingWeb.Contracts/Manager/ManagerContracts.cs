using DatingWeb.Contracts.Reports;
using DatingWeb.Contracts.SupportTickets;

namespace DatingWeb.Contracts.Manager;

public sealed record ManagerDashboardResponse(
    int PendingReportsCount,
    int ReviewingReportsCount,
    int UnassignedReportsCount,
    int OpenTicketsCount,
    int InProgressTicketsCount,
    int UnassignedTicketsCount,
    int HighPriorityOpenTicketsCount,
    int ActiveFoodCategoriesCount,
    int ActiveMilestoneTemplatesCount,
    IReadOnlyList<ManagerReportSummaryResponse> UrgentReports,
    IReadOnlyList<SupportTicketSummaryResponse> UrgentTickets);

public sealed record ManagerFoodCategoryResponse(
    Guid Id,
    string Code,
    string Name,
    bool IsActive,
    int SortOrder,
    int ReferencedFoodItemCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record CreateFoodCategoryRequest(
    string Code,
    string Name,
    int SortOrder = 0,
    bool IsActive = true);

public sealed record UpdateFoodCategoryRequest(
    string Code,
    string Name,
    int SortOrder = 0,
    bool IsActive = true);

public sealed record ManagerMilestoneTemplateResponse(
    Guid Id,
    string Code,
    string Name,
    int? DayNumber,
    int? MonthNumber,
    bool IsActive,
    int ReferencedCoupleMilestoneCount,
    DateTime CreatedAt);

public sealed record CreateMilestoneTemplateRequest(
    string Code,
    string Name,
    int? DayNumber,
    int? MonthNumber,
    bool IsActive = true);

public sealed record UpdateMilestoneTemplateRequest(
    string Code,
    string Name,
    int? DayNumber,
    int? MonthNumber,
    bool IsActive = true);
