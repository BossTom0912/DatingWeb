import React, { useState } from 'react';
import {
  Bell,
  ChevronLeft,
  ChevronRight,
  Heart,
  KeyRound,
  LogOut,
  Menu,
  Shield,
  ShieldCheck,
  X,
} from 'lucide-react';
import { CurrentUserResponse } from '../../api/types';
import {
  canAccessAdminConsole,
  canAccessManagerConsole,
  canUseUserApp,
  WorkspaceMode,
} from '../../utils/permissions';
import ChangePasswordModal from '../ChangePasswordModal';

export interface OpsNavItem {
  id: string;
  label: string;
  icon: React.ComponentType<{ className?: string }>;
  badge?: number;
}

interface OpsShellProps {
  workspace: 'manager' | 'admin';
  navItems: OpsNavItem[];
  activeTab: string;
  onSelectTab: (tabId: string) => void;
  currentAuthUser: CurrentUserResponse;
  displayName: string;
  unreadNotificationsCount: number;
  onSwitchWorkspace: (mode: WorkspaceMode) => void;
  onOpenNotifications: () => void;
  onPasswordChanged: () => Promise<void> | void;
  onLogout: () => void;
  children: React.ReactNode;
}

export default function OpsShell({
  workspace,
  navItems,
  activeTab,
  onSelectTab,
  currentAuthUser,
  displayName,
  unreadNotificationsCount,
  onSwitchWorkspace,
  onOpenNotifications,
  onPasswordChanged,
  onLogout,
  children,
}: OpsShellProps) {
  const [collapsed, setCollapsed] = useState(false);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [isChangePasswordOpen, setIsChangePasswordOpen] = useState(false);

  const activeNav = navItems.find((n) => n.id === activeTab) ?? navItems[0];
  const showUserSwitch = canUseUserApp(currentAuthUser);
  const showManagerSwitch = canAccessManagerConsole(currentAuthUser);
  const showAdminSwitch = canAccessAdminConsole(currentAuthUser);

  const renderNavList = (isMobileDrawer = false) => {
    const compact = !isMobileDrawer && collapsed;
    return (
      <nav className="flex-1 px-2.5 py-3 space-y-1 overflow-y-auto">
        {navItems.map((item) => {
          const Icon = item.icon;
          const active = item.id === activeTab;
          return (
            <button
              key={item.id}
              type="button"
              onClick={() => {
                onSelectTab(item.id);
                if (isMobileDrawer) setMobileOpen(false);
              }}
              title={compact ? item.label : undefined}
              className={`w-full flex items-center justify-between gap-2.5 px-3 py-2.5 rounded-xl text-xs font-semibold transition cursor-pointer ${
                active
                  ? 'bg-[#78555e] text-white shadow-xs'
                  : 'text-stone-600 hover:bg-stone-100 hover:text-stone-900'
              }`}
            >
              <div className="flex items-center gap-2.5 min-w-0">
                <Icon className="w-4 h-4 shrink-0" />
                {!compact && <span className="truncate">{item.label}</span>}
              </div>
              {!compact && typeof item.badge === 'number' && item.badge > 0 && (
                <span
                  className={`rounded-full px-1.5 py-0.5 text-[10px] font-bold tabular-nums ${
                    active ? 'bg-white/20 text-white' : 'bg-rose-100 text-rose-700'
                  }`}
                >
                  {item.badge > 99 ? '99+' : item.badge}
                </span>
              )}
            </button>
          );
        })}
      </nav>
    );
  };

  return (
    <div className="flex h-dvh w-full bg-[#faf9f7] text-stone-900 overflow-hidden font-body">
      {/* Desktop Sidebar */}
      <aside
        className={`hidden lg:flex flex-col bg-white border-r border-[#e7e2df] transition-all duration-200 shrink-0 ${
          collapsed ? 'w-[72px]' : 'w-64'
        }`}
      >
        <div className="h-14 px-4 border-b border-[#e7e2df] flex items-center justify-between gap-2">
          <div className="flex items-center gap-2.5 min-w-0">
            <div className="w-8 h-8 rounded-lg bg-[#78555e] text-white flex items-center justify-center shrink-0">
              {workspace === 'admin' ? <ShieldCheck className="w-4 h-4" /> : <Shield className="w-4 h-4" />}
            </div>
            {!collapsed && (
              <div className="min-w-0">
                <p className="text-sm font-bold text-stone-900 truncate">Aura Console</p>
                <p className="text-[10px] font-semibold uppercase tracking-wider text-[#78555e]">
                  {workspace === 'admin' ? 'Admin Governance' : 'Manager Operations'}
                </p>
              </div>
            )}
          </div>
          <button
            type="button"
            onClick={() => setCollapsed((c) => !c)}
            className="p-1 rounded-lg text-stone-400 hover:text-stone-700 hover:bg-stone-100 cursor-pointer"
            title={collapsed ? 'Mở rộng' : 'Thu gọn'}
          >
            {collapsed ? <ChevronRight className="w-4 h-4" /> : <ChevronLeft className="w-4 h-4" />}
          </button>
        </div>

        {renderNavList(false)}

        <div className="p-3 border-t border-[#e7e2df] space-y-2">
          {!collapsed && (
            <div className="px-2 py-1.5 rounded-xl bg-[#faf9f7] border border-[#e7e2df]">
              <p className="text-xs font-bold text-stone-800 truncate">{displayName}</p>
              <p className="text-[10px] text-stone-500 font-mono truncate">{currentAuthUser.email}</p>
              <div className="mt-1 flex flex-wrap gap-1">
                {currentAuthUser.roles.map((r) => (
                  <span
                    key={r}
                    className="rounded px-1.5 py-0.5 text-[9px] font-bold uppercase bg-[#78555e]/10 text-[#78555e]"
                  >
                    {r}
                  </span>
                ))}
              </div>
            </div>
          )}
          <button
            type="button"
            onClick={() => setIsChangePasswordOpen(true)}
            title={collapsed ? 'Đổi mật khẩu' : undefined}
            className="w-full flex items-center justify-center gap-2 rounded-xl border border-[#e7e2df] py-2 text-xs font-semibold text-stone-600 hover:text-[#78555e] hover:border-[#78555e]/40 hover:bg-[#faf9f7] transition cursor-pointer"
          >
            <KeyRound className="w-3.5 h-3.5" />
            {!collapsed && <span>Đổi mật khẩu</span>}
          </button>
          <button
            type="button"
            onClick={onLogout}
            title={collapsed ? 'Đăng xuất' : undefined}
            className="w-full flex items-center justify-center gap-2 rounded-xl border border-[#e7e2df] py-2 text-xs font-semibold text-stone-600 hover:text-rose-700 hover:border-rose-200 hover:bg-rose-50/50 transition cursor-pointer"
          >
            <LogOut className="w-3.5 h-3.5" />
            {!collapsed && <span>Đăng xuất</span>}
          </button>
        </div>
      </aside>

      {/* Mobile Drawer */}
      {mobileOpen && (
        <div
          className="fixed inset-0 z-50 bg-black/40 lg:hidden"
          onClick={() => setMobileOpen(false)}
        >
          <div
            className="w-64 h-full bg-white flex flex-col border-r border-[#e7e2df]"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="h-14 px-4 border-b border-[#e7e2df] flex items-center justify-between">
              <span className="font-bold text-sm text-[#78555e]">
                {workspace === 'admin' ? 'Admin Governance' : 'Manager Operations'}
              </span>
              <button type="button" onClick={() => setMobileOpen(false)} className="p-1 text-stone-500">
                <X className="w-4 h-4" />
              </button>
            </div>
            {renderNavList(true)}
            <div className="p-3 border-t border-[#e7e2df] space-y-2">
              <button
                type="button"
                onClick={() => {
                  setMobileOpen(false);
                  setIsChangePasswordOpen(true);
                }}
                className="w-full flex items-center justify-center gap-2 rounded-xl border border-[#e7e2df] py-2 text-xs font-semibold text-stone-700 hover:text-[#78555e]"
              >
                <KeyRound className="w-3.5 h-3.5" /> Đổi mật khẩu
              </button>
              <button
                type="button"
                onClick={onLogout}
                className="w-full flex items-center justify-center gap-2 rounded-xl border border-[#e7e2df] py-2 text-xs font-semibold text-stone-700"
              >
                <LogOut className="w-3.5 h-3.5" /> Đăng xuất
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Main Content Area */}
      <div className="flex-1 flex flex-col min-w-0 overflow-hidden">
        {/* Top Utility Header */}
        <header className="h-14 bg-white border-b border-[#e7e2df] px-4 lg:px-6 flex items-center justify-between gap-3 shrink-0">
          <div className="flex items-center gap-3 min-w-0">
            <button
              type="button"
              onClick={() => setMobileOpen(true)}
              className="lg:hidden p-1.5 rounded-lg text-stone-600 hover:bg-stone-100"
            >
              <Menu className="w-5 h-5" />
            </button>
            <div className="flex items-center gap-2 text-xs text-stone-500 truncate">
              <span className="font-semibold uppercase tracking-wider text-[#78555e]">
                {workspace === 'admin' ? 'Admin' : 'Manager'}
              </span>
              <span>/</span>
              <span className="font-bold text-stone-900 truncate">{activeNav?.label ?? 'Tổng quan'}</span>
            </div>
          </div>

          <div className="flex items-center gap-2.5">
            {/* Workspace Switcher */}
            <div className="inline-flex items-center rounded-xl bg-[#faf9f7] border border-[#e7e2df] p-0.5 text-[11px] font-bold">
              {showUserSwitch && (
                <button
                  type="button"
                  onClick={() => onSwitchWorkspace('app')}
                  className="inline-flex items-center gap-1 rounded-lg px-2.5 py-1 text-stone-600 hover:text-[#78555e] cursor-pointer"
                >
                  <Heart className="w-3 h-3" />
                  <span className="hidden sm:inline">User App</span>
                </button>
              )}
              {showManagerSwitch && (
                <button
                  type="button"
                  onClick={() => onSwitchWorkspace('manager')}
                  className={`inline-flex items-center gap-1 rounded-lg px-2.5 py-1 cursor-pointer transition ${
                    workspace === 'manager'
                      ? 'bg-[#78555e] text-white shadow-xs'
                      : 'text-stone-600 hover:text-[#78555e]'
                  }`}
                >
                  <Shield className="w-3 h-3" />
                  <span>Manager</span>
                </button>
              )}
              {showAdminSwitch && (
                <button
                  type="button"
                  onClick={() => onSwitchWorkspace('admin')}
                  className={`inline-flex items-center gap-1 rounded-lg px-2.5 py-1 cursor-pointer transition ${
                    workspace === 'admin'
                      ? 'bg-[#78555e] text-white shadow-xs'
                      : 'text-stone-600 hover:text-[#78555e]'
                  }`}
                >
                  <ShieldCheck className="w-3 h-3" />
                  <span>Admin</span>
                </button>
              )}
            </div>

            <button
              type="button"
              onClick={() => setIsChangePasswordOpen(true)}
              aria-label="Đổi mật khẩu"
              className="inline-flex items-center gap-1.5 rounded-xl border border-[#e7e2df] px-3 py-1.5 text-xs font-semibold text-stone-600 hover:text-[#78555e] hover:border-[#78555e]/40 hover:bg-stone-50 cursor-pointer"
            >
              <KeyRound className="w-3.5 h-3.5" />
              <span className="hidden sm:inline">Đổi mật khẩu</span>
            </button>

            <button
              type="button"
              onClick={onOpenNotifications}
              aria-label="Thông báo"
              className="relative p-2 rounded-xl border border-[#e7e2df] text-stone-600 hover:text-[#78555e] hover:bg-stone-50 cursor-pointer"
            >
              <Bell className="w-4 h-4" />
              {unreadNotificationsCount > 0 && (
                <span className="absolute -top-1 -right-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-rose-600 px-1 text-[9px] font-bold text-white">
                  {unreadNotificationsCount > 99 ? '99+' : unreadNotificationsCount}
                </span>
              )}
            </button>
          </div>
        </header>

        {/* Scrollable Workspace Content */}
        <main className="flex-1 overflow-y-auto p-4 lg:p-6">{children}</main>
      </div>

      <ChangePasswordModal
        isOpen={isChangePasswordOpen}
        onClose={() => setIsChangePasswordOpen(false)}
        onPasswordChanged={onPasswordChanged}
      />
    </div>
  );
}
