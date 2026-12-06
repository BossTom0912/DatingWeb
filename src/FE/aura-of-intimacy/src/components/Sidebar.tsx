import React from 'react';
import {
  LayoutDashboard,
  Map,
  Utensils,
  CalendarDays,
  PiggyBank as PiggyIcon,
  PlusCircle,
  Heart,
  LogOut,
  Bell,
  LifeBuoy,
  Shield,
  ShieldCheck,
} from 'lucide-react';
import { Couple } from '../types';
import AuthImage from './AuthImage';
import { DEFAULT_PARTNER_AVATAR_FALLBACK, DEFAULT_USER_AVATAR_FALLBACK } from '../api/adapters';
import { WorkspaceMode } from '../utils/permissions';

interface SidebarProps {
  activeTab: string;
  setActiveTab: (tab: string) => void;
  couple: Couple;
  daysTogether: number;
  isDemoMode: boolean;
  isReadOnlyHistory: boolean;
  unreadNotificationsCount: number;
  contextKey: string;
  canAccessManager?: boolean;
  canAccessAdmin?: boolean;
  onSwitchWorkspace?: (mode: WorkspaceMode) => void;
  onAddMemoryClick: () => void;
  onReturnToPairing: () => void;
  onProfileClick: () => void;
  onOpenNotifications: () => void;
}

export default function Sidebar({
  activeTab,
  setActiveTab,
  couple,
  daysTogether,
  isDemoMode,
  isReadOnlyHistory,
  unreadNotificationsCount,
  contextKey,
  canAccessManager = false,
  canAccessAdmin = false,
  onSwitchWorkspace,
  onAddMemoryClick,
  onReturnToPairing,
  onProfileClick,
  onOpenNotifications,
}: SidebarProps) {
  const navItems = [
    { id: 'dashboard', name: 'Dashboard', icon: LayoutDashboard },
    { id: 'map', name: 'Memory Map', icon: Map },
    { id: 'food', name: 'Food Roulette', icon: Utensils },
    { id: 'planner', name: 'Date Planner', icon: CalendarDays },
    { id: 'piggy', name: 'Piggy Bank', icon: PiggyIcon },
    ...(!isDemoMode ? [{ id: 'support', name: 'Hỗ trợ & Báo cáo', icon: LifeBuoy }] : []),
  ];

  const canWriteCoupleData = isDemoMode || (couple.isConnected && !isReadOnlyHistory);

  return (
    <aside
      id="app-sidebar"
      className="hidden lg:flex flex-col h-screen w-72 bg-surface-container-low border-r border-outline-variant/20 py-8 space-y-4 shrink-0 z-40 relative shadow-[8px_0_24px_rgba(183,110,121,0.08)]"
    >
      {/* Brand Header */}
      <div className="px-6 mb-4">
        <div className="flex items-center justify-between gap-2 mb-2">
          <div className="flex items-center gap-3 min-w-0">
            <Heart className="w-8 h-8 text-primary heart-pulse fill-primary/20 shrink-0" />
            <h1 className="font-headline text-2xl font-bold text-primary truncate">Aura of Intimacy</h1>
          </div>
          {!isDemoMode && (
            <button
              type="button"
              id="btn-sidebar-notifications"
              onClick={onOpenNotifications}
              aria-label="Mở thông báo"
              className="relative rounded-full bg-white p-2 text-primary shadow-sm border border-outline-variant/25 hover:bg-primary-container/40 transition cursor-pointer shrink-0"
            >
              <Bell className="w-4 h-4" />
              {unreadNotificationsCount > 0 && (
                <span className="absolute -top-1 -right-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-error px-1 text-[9px] font-bold text-white">
                  {unreadNotificationsCount > 99 ? '99+' : unreadNotificationsCount}
                </span>
              )}
            </button>
          )}
        </div>
        <p className="font-body text-xs text-on-surface-variant/80 font-medium">
          {isReadOnlyHistory
            ? `Lịch sử ${daysTogether} ngày (Chỉ đọc)`
            : couple.isConnected
              ? `Hành trình ${daysTogether} ngày yêu`
              : 'Không gian riêng của bạn'}
        </p>
      </div>

      {/* Navigation Links */}
      <nav className="flex-1 space-y-2 px-2">
        {navItems.map((item) => {
          const Icon = item.icon;
          const isActive = activeTab === item.id;
          return (
            <button
              key={item.id}
              id={`nav-${item.id}`}
              onClick={() => setActiveTab(item.id)}
              className={`w-full flex items-center gap-4 px-4 py-3 rounded-full transition-all duration-300 cursor-pointer ${
                isActive
                  ? 'bg-primary-container text-on-primary-container font-bold translate-x-1 shadow-sm'
                  : 'text-on-surface-variant hover:bg-surface-variant/50 font-medium'
              }`}
            >
              <Icon className={`w-5 h-5 ${isActive ? 'fill-primary/10' : ''}`} />
              <span className="font-body text-sm">{item.name}</span>
            </button>
          );
        })}
      </nav>

      {/* Actions & Profile */}
      <div className="px-4 mt-auto space-y-3">
        {/* Add Memory Trigger */}
        <button
          id="btn-sidebar-add-memory"
          type="button"
          disabled={!canWriteCoupleData}
          onClick={onAddMemoryClick}
          title={!canWriteCoupleData ? 'Cần có couple đang kết nối (không phải lịch sử) để thêm kỷ niệm' : undefined}
          className="w-full bg-primary hover:bg-primary/90 disabled:opacity-45 disabled:cursor-not-allowed text-on-primary font-bold py-3.5 px-4 rounded-full shadow-lg transition-all active:scale-[0.98] flex items-center justify-center gap-2 cursor-pointer"
        >
          <PlusCircle className="w-5 h-5" />
          <span className="font-body text-sm">Add New Memory</span>
        </button>

        {/* Personal profile button */}
        <button
          id="btn-sidebar-profile"
          type="button"
          onClick={onProfileClick}
          className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all active:scale-[0.98] flex items-center justify-center gap-2 cursor-pointer"
        >
          <Heart className="w-4 h-4" />
          <span className="font-body text-xs">Chỉnh sửa hồ sơ cá nhân</span>
        </button>

        {/* Return to pairing screen button (navigation only) */}
        <button
          id="btn-sidebar-pairing"
          type="button"
          onClick={onReturnToPairing}
          className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all active:scale-[0.98] flex items-center justify-center gap-2 cursor-pointer"
        >
          <LogOut className="w-4 h-4" />
          <span className="font-body text-xs">Quay lại Trang ghép</span>
        </button>

        {/* Workspace Switcher for Staff (Manager / Admin) */}
        {!isDemoMode && onSwitchWorkspace && (canAccessManager || canAccessAdmin) && (
          <div className="grid grid-cols-2 gap-1.5">
            {canAccessManager && (
              <button
                type="button"
                onClick={() => onSwitchWorkspace('manager')}
                className="flex items-center justify-center gap-1.5 rounded-full bg-[#78555e]/12 hover:bg-[#78555e] text-[#78555e] hover:text-white font-bold py-2 px-3 text-[11px] transition cursor-pointer"
              >
                <Shield className="w-3.5 h-3.5" />
                <span>Manager</span>
              </button>
            )}
            {canAccessAdmin && (
              <button
                type="button"
                onClick={() => onSwitchWorkspace('admin')}
                className="flex items-center justify-center gap-1.5 rounded-full bg-stone-900/10 hover:bg-stone-900 text-stone-800 hover:text-white font-bold py-2 px-3 text-[11px] transition cursor-pointer"
              >
                <ShieldCheck className="w-3.5 h-3.5" />
                <span>Admin</span>
              </button>
            )}
          </div>
        )}

        {/* Profile Widget */}
        <div className="p-3 bg-surface-container rounded-2xl border border-outline-variant/20 flex items-center gap-3">
          <div className="relative flex shrink-0">
            <AuthImage
              className="w-10 h-10 rounded-full object-cover border-2 border-white shadow-sm z-10"
              src={couple.avatar1}
              fallbackSrc={isDemoMode ? DEFAULT_USER_AVATAR_FALLBACK : undefined}
              alt={couple.name1}
              contextKey={contextKey}
            />
            {(couple.isConnected || isReadOnlyHistory) && (
              <AuthImage
                className="w-10 h-10 rounded-full object-cover border-2 border-white shadow-sm -ml-4"
                src={couple.avatar2}
                fallbackSrc={isDemoMode ? DEFAULT_PARTNER_AVATAR_FALLBACK : undefined}
                alt={couple.name2 || 'Partner'}
                contextKey={contextKey}
              />
            )}
          </div>
          <div className="overflow-hidden">
            <p className="text-sm font-bold text-on-surface truncate">
              {couple.isConnected || isReadOnlyHistory ? `${couple.name1} & ${couple.name2}` : couple.name1}
            </p>
            <p className="text-xs text-on-surface-variant/70 font-medium truncate">
              {isReadOnlyHistory ? 'Lịch sử (Chỉ đọc)' : couple.isConnected ? 'Couple Profile' : 'Hồ sơ cá nhân'}
            </p>
          </div>
        </div>
      </div>
    </aside>
  );
}
