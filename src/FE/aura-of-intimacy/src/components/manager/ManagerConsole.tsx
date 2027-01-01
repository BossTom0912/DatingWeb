import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Flag, Layers, LayoutDashboard, LifeBuoy } from 'lucide-react';
import { CurrentUserResponse } from '../../api/types';
import { hasPermission, PERMISSIONS, syncWorkspaceHash, WorkspaceMode } from '../../utils/permissions';
import OpsShell, { OpsNavItem } from '../ops/OpsShell';
import ManagerDashboardView from './ManagerDashboardView';
import ManagerReportsQueueView from './ManagerReportsQueueView';
import ManagerSupportTicketsView from './ManagerSupportTicketsView';
import ManagerTemplatesView from './ManagerTemplatesView';

interface ManagerConsoleProps {
  currentAuthUser: CurrentUserResponse;
  displayName: string;
  contextKey: string;
  unreadNotificationsCount: number;
  initialSubTab?: string;
  initialSubTabNonce?: number;
  onActiveTabChange?: (tab: string) => void;
  onSwitchWorkspace: (mode: WorkspaceMode) => void;
  onOpenNotifications: () => void;
  onPasswordChanged: () => Promise<void> | void;
  onLogout: () => void;
}

export default function ManagerConsole({
  currentAuthUser,
  displayName,
  contextKey,
  unreadNotificationsCount,
  initialSubTab,
  initialSubTabNonce,
  onActiveTabChange,
  onSwitchWorkspace,
  onOpenNotifications,
  onPasswordChanged,
  onLogout,
}: ManagerConsoleProps) {
  const navItems = useMemo<OpsNavItem[]>(() => {
    const items: OpsNavItem[] = [];
    if (hasPermission(currentAuthUser, PERMISSIONS.CanViewManagerDashboard)) {
      items.push({ id: 'dashboard', label: 'Tổng quan Ops', icon: LayoutDashboard });
    }
    if (hasPermission(currentAuthUser, PERMISSIONS.CanManageReports)) {
      items.push({ id: 'reports', label: 'Kiểm duyệt Báo cáo', icon: Flag });
    }
    if (hasPermission(currentAuthUser, PERMISSIONS.CanManageSupportTickets)) {
      items.push({ id: 'tickets', label: 'Hỗ trợ (Tickets)', icon: LifeBuoy });
    }
    if (hasPermission(currentAuthUser, PERMISSIONS.CanManageContentTemplates)) {
      items.push({ id: 'templates', label: 'Danh mục & Cột mốc', icon: Layers });
    }
    return items;
  }, [currentAuthUser]);

  const [activeTab, setActiveTab] = useState<string>(() => {
    if (initialSubTab && navItems.some((n) => n.id === initialSubTab)) return initialSubTab;
    return navItems[0]?.id ?? 'dashboard';
  });
  const [preselectReportId, setPreselectReportId] = useState<string | null>(null);
  const [preselectTicketId, setPreselectTicketId] = useState<string | null>(null);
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
      syncWorkspaceHash('manager', fallbackTab);
    }
  }, [initialSubTab, initialSubTabNonce]);

  useEffect(() => {
    if (!navItems.some((n) => n.id === activeTab) && navItems[0]) {
      setActiveTab(navItems[0].id);
    }
  }, [navItems, activeTab]);

  useEffect(() => {
    syncWorkspaceHash('manager', activeTab);
    onActiveTabChangeRef.current?.(activeTab);
  }, [activeTab]);

  return (
    <OpsShell
      workspace="manager"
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
      {activeTab === 'dashboard' && (
        <ManagerDashboardView
          onNavigateTab={(tab, preselectId) => {
            if (tab === 'reports' && preselectId) setPreselectReportId(preselectId);
            if (tab === 'tickets' && preselectId) setPreselectTicketId(preselectId);
            setActiveTab(tab);
          }}
        />
      )}
      {activeTab === 'reports' && (
        <ManagerReportsQueueView
          currentAuthUser={currentAuthUser}
          contextKey={contextKey}
          initialSelectedId={preselectReportId}
        />
      )}
      {activeTab === 'tickets' && (
        <ManagerSupportTicketsView
          currentAuthUser={currentAuthUser}
          contextKey={contextKey}
          initialSelectedId={preselectTicketId}
        />
      )}
      {activeTab === 'templates' && <ManagerTemplatesView />}
    </OpsShell>
  );
}
