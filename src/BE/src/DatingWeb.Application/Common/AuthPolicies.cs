namespace DatingWeb.Application.Common;

public static class AuthPolicies
{
    public const string CanUseUserApp = nameof(CanUseUserApp);
    public const string CanManageOwnProfile = nameof(CanManageOwnProfile);
    public const string CanManageOwnCouple = nameof(CanManageOwnCouple);
    public const string CanManageOwnMemories = nameof(CanManageOwnMemories);
    public const string CanManageOwnFoodItems = nameof(CanManageOwnFoodItems);
    public const string CanManageOwnDatePlans = nameof(CanManageOwnDatePlans);
    public const string CanManageOwnPiggyBank = nameof(CanManageOwnPiggyBank);
    public const string CanReadOwnNotifications = nameof(CanReadOwnNotifications);
    public const string CanCreateSupportTicket = nameof(CanCreateSupportTicket);
    public const string CanCreateReport = nameof(CanCreateReport);
    public const string CanManageReports = nameof(CanManageReports);
    public const string CanManageSupportTickets = nameof(CanManageSupportTickets);
    public const string CanManageContentTemplates = nameof(CanManageContentTemplates);
    public const string CanViewManagerDashboard = nameof(CanViewManagerDashboard);
    public const string CanModerateUserContent = nameof(CanModerateUserContent);
    public const string CanManageUsers = nameof(CanManageUsers);
    public const string CanManageRoles = nameof(CanManageRoles);
    public const string CanManageSystemSettings = nameof(CanManageSystemSettings);
    public const string CanViewAuditLogs = nameof(CanViewAuditLogs);
}
