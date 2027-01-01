import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  HeartHandshake,
  LayoutDashboard,
  ScrollText,
  ShieldCheck,
  Sliders,
  Users,
} from 'lucide-react';
import { CurrentUserResponse } from '../../api/types';
import { hasPermission, PERMISSIONS, syncWorkspaceHash, WorkspaceMode } from '../../utils/permissions';
import OpsShell, { OpsNavItem } from '../ops/OpsShell';
import AdminOverviewView from './AdminOverviewView';
import AdminUsersView from './AdminUsersView';
import AdminDisconnectionQueueView from './AdminDisconnectionQueueView';
import AdminRolesMatrixView from './AdminRolesMatrixView';
import AdminSettingsView from './AdminSettingsView';
import AdminAuditLogsView from './AdminAuditLogsView';

interface AdminConsoleProps {
  currentAuthUser: CurrentUserResponse;
  displayName: string;
  unreadNotificationsCount: number;
  initialSubTab?: string;
  initialSubTabNonce?: number;
  onActiveTabChange?: (tab: string) => void;
  onSwitchWorkspace: (mode: WorkspaceMode) => void;
  onOpenNotifications: () => void;
  onPasswordChanged: () => Promise<void> | void;
  onLogout: () => void;
}

export default function AdminConsole({
  currentAuthUser,
  displayName,
  unreadNotificationsCount,
  initialSubTab,
  initialSubTabNonce,
  onActiveTabChange,
  onSwitchWorkspace,
  onOpenNotifications,
  onPasswordChanged,
  onLogout,
}: AdminConsoleProps) {
  const navItems = useMemo<OpsNavItem[]>(() => {
    const items: OpsNavItem[] = [];
    if (hasPermission(currentAuthUser, PERMISSIONS.CanManageUsers)) {
      items.push({ id: 'overview', label: 'Tổng quan Hệ thống', icon: LayoutDashboard });
      items.push({ id: 'users', label: 'Quản lý Người dùng', icon: Users });
      items.push({ id: 'disconnections', label: 'Phân xử Ly thân', icon: HeartHandshake });
    }
    if (hasPermission(currentAuthUser, PERMISSIONS.CanManageRoles)) {
      items.push({ id: 'roles', label: 'Ma trận RBAC', icon: ShieldCheck });
    }
    if (hasPermission(currentAuthUser, PERMISSIONS.CanManageSystemSettings)) {
      items.push({ id: 'settings', label: 'Cấu hình Hệ thống', icon: Sliders });
    }
    if (hasPermission(currentAuthUser, PERMISSIONS.CanViewAuditLogs)) {
      items.push({ id: 'audit', label: 'Nhật ký Audit', icon: ScrollText });
    }
    return items;
  }, [currentAuthUser]);

  const [activeTab, setActiveTab] = useState<string>(() => {
    if (initialSubTab && navItems.some((n) => n.id === initialSubTab)) return initialSubTab;
    return navItems[0]?.id ?? 'overview';
  });
  const navItemsRef = useRef(navItems);
  navItemsRef.current = navItems;
  const activeTabRef = useRef(activeTab);
  activeTabRef.current = activeTab;
  const onActiveTabChangeRef = useRef(onActiveTabChange);
  onActiveTabChangeRef.current = onActiveTabChange;

  useEffect(() => {
    if (!initialSubTab) return;
    if (navItemsRef.current.some((n) => n.id === initialSubTab)) {
      setActiveTab(initialSubTab);
    } else {
      const fallbackTab = navItemsRef.current.some((n) => n.id === activeTabRef.current)
        ? activeTabRef.current
        : (navItemsRef.current[0]?.id ?? activeTabRef.current);
      syncWorkspaceHash('admin', fallbackTab);
    }
  }, [initialSubTab, initialSubTabNonce]);

  useEffect(() => {
    if (!navItems.some((n) => n.id === activeTab) && navItems[0]) {
      setActiveTab(navItems[0].id);
    }
  }, [navItems, activeTab]);

  useEffect(() => {
    syncWorkspaceHash('admin', activeTab);
    onActiveTabChangeRef.current?.(activeTab);
  }, [activeTab]);

  return (
    <OpsShell
      workspace="admin"
      navItems={navItems}
      activeTab={activeTab}
      onSelectTab={(t) => setActiveTab(t)}
      currentAuthUser={currentAuthUser}
      displayName={displayName}
      unreadNotificationsCount={unreadNotificationsCount}
      onSwitchWorkspace={onSwitchWorkspace}
      onOpenNotifications={onOpenNotifications}
      onPasswordChanged={onPasswordChanged}
      onLogout={onLogout}
    >
      {activeTab === 'overview' && (
        <AdminOverviewView currentAuthUser={currentAuthUser} onNavigateTab={(tab) => setActiveTab(tab)} />
      )}
      {activeTab === 'users' && <AdminUsersView currentAuthUser={currentAuthUser} />}
      {activeTab === 'disconnections' && <AdminDisconnectionQueueView />}
      {activeTab === 'roles' && <AdminRolesMatrixView />}
      {activeTab === 'settings' && <AdminSettingsView />}
      {activeTab === 'audit' && <AdminAuditLogsView />}
    </OpsShell>
  );
}
