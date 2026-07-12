namespace DatingWeb.Application.Common;

public static class AuthorizationPolicyNames
{
    public static readonly string[] All =
    [
        AuthPolicies.CanUseUserApp,
        AuthPolicies.CanManageOwnProfile,
        AuthPolicies.CanManageOwnCouple,
        AuthPolicies.CanManageOwnMemories,
        AuthPolicies.CanManageOwnFoodItems,
        AuthPolicies.CanManageOwnDatePlans,
        AuthPolicies.CanManageOwnPiggyBank,
        AuthPolicies.CanReadOwnNotifications,
        AuthPolicies.CanCreateSupportTicket,
        AuthPolicies.CanCreateReport,
        AuthPolicies.CanManageReports,
        AuthPolicies.CanManageSupportTickets,
        AuthPolicies.CanManageContentTemplates,
        AuthPolicies.CanViewManagerDashboard,
        AuthPolicies.CanModerateUserContent,
        AuthPolicies.CanManageUsers,
        AuthPolicies.CanManageRoles,
        AuthPolicies.CanManageSystemSettings,
        AuthPolicies.CanViewAuditLogs
    ];
}
