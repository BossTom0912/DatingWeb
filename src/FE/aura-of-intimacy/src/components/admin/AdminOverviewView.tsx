import React, { useCallback, useEffect, useState } from 'react';
import {
  Activity,
  AlertCircle,
  HeartHandshake,
  Loader2,
  RefreshCw,
  ScrollText,
  ShieldAlert,
  ShieldCheck,
  Users,
} from 'lucide-react';
import { adminApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { AdminOverviewResponse, CurrentUserResponse } from '../../api/types';
import { hasPermission, PERMISSIONS } from '../../utils/permissions';

interface AdminOverviewViewProps {
  currentAuthUser?: CurrentUserResponse;
  onNavigateTab: (tab: string) => void;
}

export default function AdminOverviewView({ currentAuthUser, onNavigateTab }: AdminOverviewViewProps) {
  const [data, setData] = useState<AdminOverviewResponse | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const canManageUsers = hasPermission(currentAuthUser, PERMISSIONS.CanManageUsers);
  const canManageRoles = hasPermission(currentAuthUser, PERMISSIONS.CanManageRoles);
  const canViewAuditLogs = hasPermission(currentAuthUser, PERMISSIONS.CanViewAuditLogs);
  const canManageSettings = hasPermission(currentAuthUser, PERMISSIONS.CanManageSystemSettings);

  const load = useCallback(async () => {
    setIsLoading(true);
    setError(null);
    try {
      setData(await adminApi.getOverview());
    } catch (err) {
      if (!isAbortError(err)) {
        setError(formatApiErrorMessage(err, 'Không thể tải tổng quan hệ thống.'));
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  if (isLoading && !data) {
    return (
      <div className="flex items-center justify-center py-20 text-xs text-stone-500">
        <Loader2 className="w-5 h-5 animate-spin mr-2 text-[#78555e]" />
        Đang tải số liệu quản trị...
      </div>
    );
  }

  return (
    <div className="space-y-6 max-w-7xl mx-auto">
      <div className="flex items-center justify-between gap-3">
        <div>
          <h1 className="text-xl font-bold text-stone-900">Trung tâm Quản trị Hệ thống</h1>
          <p className="text-xs text-stone-500 mt-0.5">
            Giám sát tài khoản, phân xử ly thân cặp đôi, ma trận phân quyền RBAC và nhật ký kiểm toán.
          </p>
        </div>
        <button
          type="button"
          onClick={() => void load()}
          className="inline-flex items-center gap-1.5 rounded-xl bg-white border border-[#e7e2df] px-3 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} /> Làm mới
        </button>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-xl bg-rose-50 border border-rose-200 px-4 py-3 text-xs text-rose-700">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{error}</span>
        </div>
      )}

      {data && (
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
          <button
            type="button"
            disabled={!canManageUsers}
            onClick={() => {
              if (canManageUsers) onNavigateTab('users');
            }}
            className={`text-left rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2 ${
              canManageUsers ? 'hover:border-[#78555e]/50 transition cursor-pointer' : 'cursor-default'
            }`}
          >
            <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
              <span>Tổng người dùng</span>
              <Users className="w-4 h-4 text-[#78555e]" />
            </div>
            <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.totalUsersCount}</p>
            <p className="text-[11px] text-stone-500 tabular-nums">
              <span className="text-emerald-700 font-semibold">{data.activeUsersCount} Active</span> •{' '}
              <span className="text-amber-700 font-semibold">{data.lockedUsersCount} Locked</span> •{' '}
              <span>{data.deletedUsersCount} Deleted</span>
            </p>
          </button>

          <button
            type="button"
            disabled={!canManageUsers}
            onClick={() => {
              if (canManageUsers) onNavigateTab('disconnections');
            }}
            className={`text-left rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2 ${
              canManageUsers ? 'hover:border-[#78555e]/50 transition cursor-pointer' : 'cursor-default'
            }`}
          >
            <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
              <span>Yêu cầu ngắt kết nối chờ Admin</span>
              <HeartHandshake className="w-4 h-4 text-rose-600" />
            </div>
            <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.pendingAdminDisconnectionsCount}</p>
            <p className="text-[11px] text-stone-500 tabular-nums">
              {data.activeCouplesCount} cặp đôi đang hoạt động
            </p>
          </button>

          <div className="rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2">
            <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
              <span>Tồn đọng Vận hành (Manager)</span>
              <ShieldAlert className="w-4 h-4 text-amber-600" />
            </div>
            <p className="text-2xl font-bold text-stone-900 tabular-nums">
              {data.openReportsCount + data.openSupportTicketsCount}
            </p>
            <p className="text-[11px] text-stone-500 tabular-nums">
              {data.openReportsCount} báo cáo mở • {data.openSupportTicketsCount} tickets mở
            </p>
          </div>

          <button
            type="button"
            disabled={!canManageRoles}
            onClick={() => {
              if (canManageRoles) onNavigateTab('roles');
            }}
            className={`text-left rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2 ${
              canManageRoles ? 'hover:border-[#78555e]/50 transition cursor-pointer' : 'cursor-default'
            }`}
          >
            <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
              <span>Vai trò hệ thống & tùy biến</span>
              <ShieldCheck className="w-4 h-4 text-sky-600" />
            </div>
            <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.rolesCount}</p>
            {canManageRoles && (
              <p className="text-[11px] text-[#78555e] font-semibold">Mở ma trận phân quyền RBAC →</p>
            )}
          </button>

          <button
            type="button"
            disabled={!canViewAuditLogs}
            onClick={() => {
              if (canViewAuditLogs) onNavigateTab('audit');
            }}
            className={`text-left rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2 ${
              canViewAuditLogs ? 'hover:border-[#78555e]/50 transition cursor-pointer' : 'cursor-default'
            }`}
          >
            <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
              <span>Nhật ký Audit (24 giờ qua)</span>
              <ScrollText className="w-4 h-4 text-emerald-600" />
            </div>
            <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.auditLogsLast24HoursCount}</p>
            {canViewAuditLogs && (
              <p className="text-[11px] text-[#78555e] font-semibold">Truy vết & Xuất báo cáo CSV/JSON →</p>
            )}
          </button>

          <button
            type="button"
            disabled={!canManageSettings}
            onClick={() => {
              if (canManageSettings) onNavigateTab('settings');
            }}
            className={`text-left rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2 ${
              canManageSettings ? 'hover:border-[#78555e]/50 transition cursor-pointer' : 'cursor-default'
            }`}
          >
            <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
              <span>Cấu hình Runtime AppSettings</span>
              <Activity className="w-4 h-4 text-stone-600" />
            </div>
            <p className="text-sm font-bold text-stone-900 pt-1">Áp dụng tức thì (Cache invalidation)</p>
            {canManageSettings && (
              <p className="text-[11px] text-[#78555e] font-semibold">Quản lý tham số hệ thống →</p>
            )}
          </button>
        </div>
      )}
    </div>
  );
}
