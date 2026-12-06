import { CurrentUserResponse } from '../api/types';

export const PERMISSIONS = {
  CanUseUserApp: 'CanUseUserApp',
  CanManageOwnProfile: 'CanManageOwnProfile',
  CanManageOwnCouple: 'CanManageOwnCouple',
  CanManageOwnMemories: 'CanManageOwnMemories',
  CanManageOwnFoodItems: 'CanManageOwnFoodItems',
  CanManageOwnDatePlans: 'CanManageOwnDatePlans',
  CanManageOwnPiggyBank: 'CanManageOwnPiggyBank',
  CanReadOwnNotifications: 'CanReadOwnNotifications',
  CanCreateSupportTicket: 'CanCreateSupportTicket',
  CanCreateReport: 'CanCreateReport',
  CanManageReports: 'CanManageReports',
  CanManageSupportTickets: 'CanManageSupportTickets',
  CanManageContentTemplates: 'CanManageContentTemplates',
  CanViewManagerDashboard: 'CanViewManagerDashboard',
  CanModerateUserContent: 'CanModerateUserContent',
  CanManageUsers: 'CanManageUsers',
  CanManageRoles: 'CanManageRoles',
  CanManageSystemSettings: 'CanManageSystemSettings',
  CanViewAuditLogs: 'CanViewAuditLogs',
} as const;

export type WorkspaceMode = 'app' | 'manager' | 'admin';

export function hasPermission(user: CurrentUserResponse | null | undefined, permission: string): boolean {
  if (!user?.permissions) return false;
  return user.permissions.includes(permission);
}

export function hasAnyPermission(user: CurrentUserResponse | null | undefined, permissions: string[]): boolean {
  if (!user?.permissions) return false;
  return permissions.some((p) => user.permissions.includes(p));
}

export function canUseUserApp(user: CurrentUserResponse | null | undefined): boolean {
  return hasPermission(user, PERMISSIONS.CanUseUserApp);
}

export function canAccessManagerConsole(user: CurrentUserResponse | null | undefined): boolean {
  return hasAnyPermission(user, [
    PERMISSIONS.CanViewManagerDashboard,
    PERMISSIONS.CanManageReports,
    PERMISSIONS.CanManageSupportTickets,
    PERMISSIONS.CanManageContentTemplates,
  ]);
}

export function canAccessAdminConsole(user: CurrentUserResponse | null | undefined): boolean {
  return hasAnyPermission(user, [
    PERMISSIONS.CanManageUsers,
    PERMISSIONS.CanManageRoles,
    PERMISSIONS.CanManageSystemSettings,
    PERMISSIONS.CanViewAuditLogs,
  ]);
}

export function resolveDefaultWorkspace(user: CurrentUserResponse | null | undefined): WorkspaceMode {
  if (!user) return 'app';
  const hash = parseWorkspaceHash();
  if (hash) {
    if (hash.workspace === 'admin' && canAccessAdminConsole(user)) return 'admin';
    if (hash.workspace === 'manager' && canAccessManagerConsole(user)) return 'manager';
    if (hash.workspace === 'app' && canUseUserApp(user)) return 'app';
  }
  if (canAccessAdminConsole(user) && !canUseUserApp(user)) return 'admin';
  if (canAccessManagerConsole(user) && !canUseUserApp(user)) return 'manager';
  return 'app';
}

export function parseWorkspaceHash(): { workspace: WorkspaceMode; subTab?: string } | null {
  if (typeof window === 'undefined') return null;
  const raw = window.location.hash.replace(/^#\/?/, '').trim();
  if (!raw) return null;
  const [first, second] = raw.split('/');
  if (first === 'app' || first === 'manager' || first === 'admin') {
    return { workspace: first, subTab: second || undefined };
  }
  return null;
}

export function syncWorkspaceHash(workspace: WorkspaceMode, subTab?: string): void {
  if (typeof window === 'undefined') return;
  const next = subTab ? `#/${workspace}/${subTab}` : `#/${workspace}`;
  if (window.location.hash !== next) {
    window.history.replaceState(null, '', next);
  }
}
