namespace DatingWeb.Application.Common;

public static class AuthPolicies
{
    public const string CanUseUserApp = nameof(CanUseUserApp);
    public const string CanManageReports = nameof(CanManageReports);
    public const string CanManageSupportTickets = nameof(CanManageSupportTickets);
    public const string CanManageContentTemplates = nameof(CanManageContentTemplates);
    public const string CanViewManagerDashboard = nameof(CanViewManagerDashboard);
    public const string CanManageUsers = nameof(CanManageUsers);
    public const string CanManageRoles = nameof(CanManageRoles);
    public const string CanManageSystemSettings = nameof(CanManageSystemSettings);
    public const string CanViewAuditLogs = nameof(CanViewAuditLogs);
}
