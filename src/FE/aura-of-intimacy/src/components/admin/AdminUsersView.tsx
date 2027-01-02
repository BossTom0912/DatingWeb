import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
  KeyRound,
  Loader2,
  Lock,
  LogOut,
  RefreshCw,
  Search,
  Trash2,
  Unlock,
  X,
} from 'lucide-react';
import { adminApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import {
  AdminRoleItemResponse,
  AdminUserDetailResponse,
  AdminUserSummaryResponse,
  CurrentUserResponse,
} from '../../api/types';
import { hasPermission, PERMISSIONS } from '../../utils/permissions';
import { formatUtcDateTime } from '../../utils/dateTime';

const DEFAULT_ROLE_FILTER_CODES = ['USER', 'MANAGER', 'ADMIN'] as const;

interface AdminUsersViewProps {
  currentAuthUser: CurrentUserResponse;
}

export default function AdminUsersView({ currentAuthUser }: AdminUsersViewProps) {
  const [users, setUsers] = useState<AdminUserSummaryResponse[]>([]);
  const [totalItems, setTotalItems] = useState(0);
  const [pageNumber, setPageNumber] = useState(1);
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState('');
  const [roleFilter, setRoleFilter] = useState('');
  const [isLoading, setIsLoading] = useState(false);

  const [selectedUserId, setSelectedUserId] = useState<string | null>(null);
  const [detail, setDetail] = useState<AdminUserDetailResponse | null>(null);
  const [isLoadingDetail, setIsLoadingDetail] = useState(false);
  const [availableRoles, setAvailableRoles] = useState<AdminRoleItemResponse[]>([]);
  const [draftRoles, setDraftRoles] = useState<string[]>([]);

  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  // Reason modal for Lock / SoftDelete
  const [reasonModal, setReasonModal] = useState<{ mode: 'lock' | 'delete'; user: AdminUserDetailResponse } | null>(
    null,
  );
  const [reasonInput, setReasonInput] = useState('');

  const loadSeqRef = useRef(0);
  const detailAbortRef = useRef<AbortController | null>(null);
  const listSeqRef = useRef(0);
  const listAbortRef = useRef<AbortController | null>(null);
  const pageNumberRef = useRef(pageNumber);
  pageNumberRef.current = pageNumber;

  const canManageRoles = hasPermission(currentAuthUser, PERMISSIONS.CanManageRoles);

  useEffect(() => {
    return () => {
      listAbortRef.current?.abort();
      listSeqRef.current += 1;
      detailAbortRef.current?.abort();
      loadSeqRef.current += 1;
    };
  }, []);

  const loadUsers = useCallback(
    async (page = pageNumberRef.current) => {
      listAbortRef.current?.abort();
      const controller = new AbortController();
      listAbortRef.current = controller;
      const seq = ++listSeqRef.current;

      setIsLoading(true);
      setError(null);
      try {
        const res = await adminApi.listUsers(
          {
            pageNumber: page,
            pageSize: 20,
            search: search.trim() || undefined,
            status: statusFilter || undefined,
            roleCode: roleFilter || undefined,
          },
          controller.signal,
        );
        if (controller.signal.aborted || seq !== listSeqRef.current) return;
        setUsers(res.items);
        setTotalItems(res.totalItems);
        setPageNumber(res.pageNumber);
      } catch (err) {
        if (controller.signal.aborted || isAbortError(err) || seq !== listSeqRef.current) return;
        setError(formatApiErrorMessage(err, 'Không thể tải danh sách người dùng.'));
      } finally {
        if (seq === listSeqRef.current) {
          setIsLoading(false);
        }
      }
    },
    [search, statusFilter, roleFilter],
  );

  const latestLoadUsersRef = useRef(loadUsers);
  latestLoadUsersRef.current = loadUsers;

  const loadDetail = useCallback(async (id: string) => {
    detailAbortRef.current?.abort();
    const controller = new AbortController();
    detailAbortRef.current = controller;
    const seq = ++loadSeqRef.current;

    setIsLoadingDetail(true);
    setError(null);
    try {
      const d = await adminApi.getUserDetail(id, controller.signal);
      if (controller.signal.aborted || seq !== loadSeqRef.current) return;
      setDetail(d);
      setDraftRoles(d.roles);
    } catch (err) {
      if (controller.signal.aborted || isAbortError(err) || seq !== loadSeqRef.current) return;
      setError(formatApiErrorMessage(err, 'Không thể tải hồ sơ chi tiết người dùng.'));
    } finally {
      if (seq === loadSeqRef.current) {
        setIsLoadingDetail(false);
      }
    }
  }, []);

  useEffect(() => {
    detailAbortRef.current?.abort();
    loadSeqRef.current += 1;
    void latestLoadUsersRef.current(1);
  }, [statusFilter, roleFilter]);

  useEffect(() => {
    if (!canManageRoles) return;
    const controller = new AbortController();
    adminApi
      .getRolesMatrix(controller.signal)
      .then((m) => {
        if (!controller.signal.aborted) {
          setAvailableRoles(m.roles);
        }
      })
      .catch(() => undefined);
    return () => controller.abort();
  }, [canManageRoles]);

  useEffect(() => {
    if (selectedUserId) {
      void loadDetail(selectedUserId);
    } else {
      detailAbortRef.current?.abort();
      loadSeqRef.current += 1;
      setDetail(null);
      setIsLoadingDetail(false);
    }
  }, [selectedUserId, loadDetail]);

  const handleConfirmReasonAction = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!reasonModal) return;
    if (reasonInput.trim().length < 5) {
      setError('Vui lòng nhập lý do tối thiểu 5 ký tự.');
      return;
    }

    setIsMutating(true);
    setError(null);
    setNotice(null);
    try {
      const updated =
        reasonModal.mode === 'lock'
          ? await adminApi.lockUser(reasonModal.user.id, reasonInput.trim())
          : await adminApi.softDeleteUser(reasonModal.user.id, reasonInput.trim());
      setDetail(updated);
      setReasonModal(null);
      setReasonInput('');
      setNotice(
        reasonModal.mode === 'lock'
          ? `Đã khóa tài khoản ${updated.email} và thu hồi toàn bộ phiên đăng nhập.`
          : `Đã vô hiệu hóa tài khoản ${updated.email}${reasonModal.user.hasActiveCouple ? ' và tự động ngắt kết nối cặp đôi.' : '.'}`,
      );
      await loadUsers(pageNumber);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể thực hiện thao tác.'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleUnlock = async () => {
    if (!detail) return;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    try {
      const updated = await adminApi.unlockUser(detail.id);
      setDetail(updated);
      setNotice(`Đã mở khóa tài khoản ${updated.email}.`);
      await loadUsers(pageNumber);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể mở khóa tài khoản.'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleForceLogout = async () => {
    if (!detail) return;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    try {
      const res = await adminApi.forceLogoutUser(detail.id);
      setNotice(`Đã cưỡng bức đăng xuất (${res.revokedRefreshTokensCount} refresh tokens đã thu hồi).`);
      await loadDetail(detail.id);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể đăng xuất người dùng.'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleForceRegenAuraId = async () => {
    if (!detail) return;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    try {
      const res = await adminApi.forceRegenerateAuraId(detail.id);
      setNotice(`Đã đổi Aura ID từ ${res.oldAuraId} sang ${res.newAuraId}.`);
      await Promise.all([loadDetail(detail.id), loadUsers(pageNumber)]);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể cấp lại Aura ID.'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleSaveRoles = async () => {
    if (!detail || draftRoles.length === 0) return;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    try {
      const updated = await adminApi.updateUserRoles(detail.id, draftRoles);
      setDetail(updated);
      setDraftRoles(updated.roles);
      setNotice(`Đã cập nhật vai trò cho ${updated.email}.`);
      await loadUsers(pageNumber);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể cập nhật vai trò người dùng.'));
    } finally {
      setIsMutating(false);
    }
  };

  return (
    <div className="space-y-4 max-w-7xl mx-auto">
      {/* Toolbar */}
      <div className="flex flex-wrap items-center justify-between gap-2 bg-white border border-[#e7e2df] rounded-xl p-3">
        <div className="flex flex-wrap items-center gap-2">
          <div className="relative">
            <Search className="w-3.5 h-3.5 text-stone-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') void loadUsers(1);
              }}
              placeholder="Email, username, tên, Aura ID..."
              className="pl-8 pr-3 py-1.5 text-xs rounded-lg border border-[#e7e2df] bg-[#faf9f7] outline-none focus:border-[#78555e] w-64"
            />
          </div>
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="">Tất cả trạng thái</option>
            <option value="Active">Active</option>
            <option value="Locked">Locked</option>
            <option value="Deleted">Deleted</option>
          </select>
          <select
            value={roleFilter}
            onChange={(e) => setRoleFilter(e.target.value)}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="">Tất cả vai trò</option>
            {(canManageRoles && availableRoles.length > 0
              ? availableRoles.map((r) => r.code)
              : DEFAULT_ROLE_FILTER_CODES
            ).map((roleCode) => (
              <option key={roleCode} value={roleCode}>
                {roleCode}
              </option>
            ))}
          </select>
        </div>

        <button
          type="button"
          onClick={() => void loadUsers(pageNumber)}
          className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} /> Tải lại ({totalItems})
        </button>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs text-rose-700">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{error}</span>
        </div>
      )}
      {notice && (
        <div className="flex items-center gap-2 rounded-xl bg-emerald-50 border border-emerald-200 px-3.5 py-2.5 text-xs text-emerald-700">
          <CheckCircle2 className="w-4 h-4 shrink-0" />
          <span>{notice}</span>
        </div>
      )}

      {/* Dense User Table */}
      <div className="rounded-xl bg-white border border-[#e7e2df] overflow-x-auto">
        <table className="w-full text-left text-xs">
          <thead className="bg-[#faf9f7] border-b border-[#e7e2df] text-[11px] uppercase text-stone-500">
            <tr>
              <th className="px-4 py-2.5">Người dùng</th>
              <th className="px-4 py-2.5">Aura ID</th>
              <th className="px-4 py-2.5">Vai trò</th>
              <th className="px-4 py-2.5">Couple</th>
              <th className="px-4 py-2.5">Trạng thái</th>
              <th className="px-4 py-2.5">Đăng nhập cuối</th>
              <th className="px-4 py-2.5 text-right">Chi tiết</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-[#e7e2df]">
            {users.map((u) => (
              <tr
                key={u.id}
                onClick={() => setSelectedUserId(u.id)}
                className={`cursor-pointer transition ${
                  selectedUserId === u.id ? 'bg-[#78555e]/8' : 'hover:bg-[#faf9f7]'
                }`}
              >
                <td className="px-4 py-2.5">
                  <p className="font-bold text-stone-900">{u.displayName}</p>
                  <p className="text-[11px] text-stone-500 font-mono">{u.email}</p>
                </td>
                <td className="px-4 py-2.5 font-mono font-semibold text-stone-700">{u.auraId || '—'}</td>
                <td className="px-4 py-2.5">
                  <div className="flex flex-wrap gap-1">
                    {u.roles.map((r) => (
                      <span
                        key={r}
                        className="rounded bg-[#78555e]/10 text-[#78555e] px-1.5 py-0.5 text-[10px] font-bold"
                      >
                        {r}
                      </span>
                    ))}
                  </div>
                </td>
                <td className="px-4 py-2.5 text-stone-600">{u.hasActiveCouple ? 'Đang ghép đôi' : 'Độc thân'}</td>
                <td className="px-4 py-2.5">
                  <span
                    className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                      u.status === 'Active'
                        ? 'bg-emerald-50 text-emerald-700'
                        : u.status === 'Locked'
                          ? 'bg-amber-100 text-amber-800'
                          : 'bg-rose-100 text-rose-700'
                    }`}
                  >
                    {u.status}
                  </span>
                </td>
                <td className="px-4 py-2.5 font-mono text-[11px] text-stone-500">
                  {u.lastLoginAt ? formatUtcDateTime(u.lastLoginAt) : 'Chưa từng'}
                </td>
                <td className="px-4 py-2.5 text-right font-semibold text-[#78555e]">Kiểm tra →</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {/* Pagination */}
      {totalItems > 20 && (
        <div className="flex items-center justify-between text-xs text-stone-500">
          <span>
            Trang {pageNumber} / {Math.ceil(totalItems / 20)} ({totalItems} tài khoản)
          </span>
          <div className="flex gap-2">
            <button
              type="button"
              disabled={pageNumber <= 1}
              onClick={() => void loadUsers(pageNumber - 1)}
              className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
            >
              Trang trước
            </button>
            <button
              type="button"
              disabled={pageNumber * 20 >= totalItems}
              onClick={() => void loadUsers(pageNumber + 1)}
              className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
            >
              Trang sau
            </button>
          </div>
        </div>
      )}

      {/* Slide-Over User Inspector Drawer */}
      {selectedUserId && (
        <div
          className="fixed inset-0 z-50 flex justify-end bg-black/35 backdrop-blur-xs"
          onClick={() => setSelectedUserId(null)}
        >
          <div
            className="w-full max-w-lg bg-white h-full border-l border-[#e7e2df] shadow-2xl flex flex-col overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-5 py-4 border-b border-[#e7e2df] flex items-center justify-between bg-[#faf9f7]">
              <div>
                <h3 className="text-sm font-bold text-stone-900">Hồ sơ quản trị người dùng</h3>
                <p className="font-mono text-[10px] text-stone-500">{selectedUserId}</p>
              </div>
              <button
                type="button"
                onClick={() => setSelectedUserId(null)}
                className="p-1.5 rounded-lg text-stone-500 hover:bg-stone-200/60 cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            {isLoadingDetail || !detail ? (
              <div className="flex-1 flex items-center justify-center text-xs text-stone-400">
                <Loader2 className="w-5 h-5 animate-spin mr-2 text-[#78555e]" /> Đang tải chi tiết...
              </div>
            ) : (
              <div className="flex-1 overflow-y-auto p-5 space-y-5 text-xs">
                {/* Identity Summary */}
                <div className="rounded-xl bg-[#faf9f7] border border-[#e7e2df] p-4 space-y-2">
                  <div className="flex items-start justify-between gap-2">
                    <div>
                      <p className="text-sm font-bold text-stone-900">{detail.displayName}</p>
                      <p className="font-mono text-[11px] text-stone-600">{detail.email}</p>
                      <p className="font-mono text-[11px] text-stone-500">
                        @{detail.userName} • Aura ID: <strong>{detail.auraId}</strong>
                      </p>
                    </div>
                    <span
                      className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                        detail.status === 'Active'
                          ? 'bg-emerald-50 text-emerald-700'
                          : detail.status === 'Locked'
                            ? 'bg-amber-100 text-amber-800'
                            : 'bg-rose-100 text-rose-700'
                      }`}
                    >
                      {detail.status}
                    </span>
                  </div>
                  <div className="grid grid-cols-3 gap-2 pt-2 border-t border-[#e7e2df] text-[11px]">
                    <div>
                      <span className="text-stone-400 block">Phiên active</span>
                      <strong className="tabular-nums">{detail.activeRefreshTokenCount}</strong>
                    </div>
                    <div>
                      <span className="text-stone-400 block">Báo cáo gửi</span>
                      <strong className="tabular-nums">{detail.reportsFiledCount}</strong>
                    </div>
                    <div>
                      <span className="text-stone-400 block">Support Tickets</span>
                      <strong className="tabular-nums">{detail.supportTicketsCount}</strong>
                    </div>
                  </div>
                  {detail.lockReason && (
                    <div className="rounded-lg bg-amber-50 border border-amber-200 p-2.5 text-[11px] text-amber-900">
                      <strong>Lý do khóa/xóa:</strong> {detail.lockReason}
                      {detail.lockedByName && ` (Bởi ${detail.lockedByName})`}
                    </div>
                  )}
                </div>

                {/* Couple Info */}
                <div className="rounded-xl border border-[#e7e2df] p-3.5 space-y-1">
                  <p className="text-[11px] font-bold uppercase tracking-wider text-stone-500">Trạng thái cặp đôi</p>
                  {detail.hasActiveCouple ? (
                    <p className="text-stone-800">
                      Đang ghép đôi với <strong>{detail.partnerDisplayName}</strong> ({detail.partnerEmail})
                    </p>
                  ) : (
                    <p className="text-stone-500">Hiện không có cặp đôi đang hoạt động.</p>
                  )}
                </div>

                {/* Roles Assignment */}
                {canManageRoles && detail.status !== 'Deleted' && (
                  <div className="rounded-xl border border-[#e7e2df] p-3.5 space-y-2.5">
                    <p className="text-[11px] font-bold uppercase tracking-wider text-stone-500">
                      Gán vai trò (RBAC)
                    </p>
                    <div className="flex flex-wrap gap-2">
                      {availableRoles.map((r) => {
                        const checked = draftRoles.includes(r.code);
                        return (
                          <label
                            key={r.id}
                            className={`inline-flex items-center gap-1.5 rounded-lg border px-2.5 py-1.5 text-xs font-semibold cursor-pointer ${
                              checked
                                ? 'border-[#78555e] bg-[#78555e]/10 text-[#78555e]'
                                : 'border-[#e7e2df] text-stone-600'
                            }`}
                          >
                            <input
                              type="checkbox"
                              checked={checked}
                              onChange={(e) => {
                                setDraftRoles((prev) =>
                                  e.target.checked ? [...prev, r.code] : prev.filter((x) => x !== r.code),
                                );
                              }}
                              className="accent-[#78555e]"
                            />
                            {r.code}
                          </label>
                        );
                      })}
                    </div>
                    <button
                      type="button"
                      disabled={isMutating || draftRoles.length === 0}
                      onClick={() => void handleSaveRoles()}
                      className="rounded-lg bg-[#78555e] text-white px-3.5 py-1.5 text-xs font-bold hover:opacity-95 disabled:opacity-50 cursor-pointer"
                    >
                      Lưu vai trò (Sẽ buộc đăng nhập lại)
                    </button>
                  </div>
                )}

                {/* Governance Actions */}
                {detail.status !== 'Deleted' && (
                  <div className="rounded-xl border border-[#e7e2df] p-3.5 space-y-2.5">
                    <p className="text-[11px] font-bold uppercase tracking-wider text-stone-500">
                      Hành động quản trị tài khoản
                    </p>
                    <div className="grid grid-cols-2 gap-2">
                      <button
                        type="button"
                        disabled={isMutating}
                        onClick={() => void handleForceLogout()}
                        className="inline-flex items-center justify-center gap-1.5 rounded-lg border border-[#e7e2df] px-3 py-2 font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
                      >
                        <LogOut className="w-3.5 h-3.5" /> Force Logout
                      </button>
                      <button
                        type="button"
                        disabled={isMutating}
                        onClick={() => void handleForceRegenAuraId()}
                        className="inline-flex items-center justify-center gap-1.5 rounded-lg border border-[#e7e2df] px-3 py-2 font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
                      >
                        <KeyRound className="w-3.5 h-3.5" /> Đổi Aura ID
                      </button>

                      {detail.status === 'Locked' ? (
                        <button
                          type="button"
                          disabled={isMutating}
                          onClick={() => void handleUnlock()}
                          className="col-span-2 inline-flex items-center justify-center gap-1.5 rounded-lg bg-emerald-600 hover:bg-emerald-700 text-white py-2 font-bold cursor-pointer"
                        >
                          <Unlock className="w-3.5 h-3.5" /> Mở khóa tài khoản
                        </button>
                      ) : (
                        <button
                          type="button"
                          disabled={isMutating || detail.id === currentAuthUser.id}
                          title={detail.id === currentAuthUser.id ? 'Không thể tự khóa tài khoản của chính mình' : undefined}
                          onClick={() => {
                            setReasonInput('');
                            setReasonModal({ mode: 'lock', user: detail });
                          }}
                          className="inline-flex items-center justify-center gap-1.5 rounded-lg bg-amber-600 hover:bg-amber-700 disabled:opacity-40 text-white py-2 font-bold cursor-pointer"
                        >
                          <Lock className="w-3.5 h-3.5" /> Khóa tài khoản
                        </button>
                      )}

                      <button
                        type="button"
                        disabled={isMutating || detail.id === currentAuthUser.id}
                        title={detail.id === currentAuthUser.id ? 'Không thể tự xóa tài khoản của chính mình' : undefined}
                        onClick={() => {
                          setReasonInput('');
                          setReasonModal({ mode: 'delete', user: detail });
                        }}
                        className="inline-flex items-center justify-center gap-1.5 rounded-lg bg-rose-600 hover:bg-rose-700 disabled:opacity-40 text-white py-2 font-bold cursor-pointer"
                      >
                        <Trash2 className="w-3.5 h-3.5" /> Xóa mềm (Soft Delete)
                      </button>
                    </div>
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      )}

      {/* High-Friction Reason Dialog (Lock / Soft Delete) */}
      {reasonModal && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4"
          onClick={() => setReasonModal(null)}
        >
          <div
            className="w-full max-w-md rounded-xl bg-white border border-[#e7e2df] shadow-2xl overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-5 py-3.5 border-b border-[#e7e2df] flex items-center gap-2 text-rose-700 bg-rose-50/70">
              <AlertTriangle className="w-4 h-4 shrink-0" />
              <h3 className="text-sm font-bold">
                {reasonModal.mode === 'lock' ? 'Xác nhận khóa tài khoản' : 'Xác nhận xóa mềm tài khoản'}
              </h3>
            </div>
            <form onSubmit={(e) => void handleConfirmReasonAction(e)} className="p-5 space-y-3 text-xs">
              <p className="text-stone-700">
                Đối tượng: <strong>{reasonModal.user.displayName}</strong> ({reasonModal.user.email})
              </p>
              {reasonModal.mode === 'delete' && reasonModal.user.hasActiveCouple && (
                <div className="rounded-lg bg-rose-50 border border-rose-200 p-3 text-rose-800">
                  <strong>Cảnh báo tác động Couple:</strong> Tài khoản này đang ghép đôi với{' '}
                  <strong>{reasonModal.user.partnerDisplayName}</strong>. Khi xóa mềm, hệ thống sẽ tự động ngắt kết
                  nối cặp đôi và gửi thông báo cho đối tác!
                </div>
              )}
              <div>
                <label className="font-bold text-stone-600">Lý do bắt buộc (tối thiểu 5 ký tự) *</label>
                <textarea
                  rows={3}
                  required
                  minLength={5}
                  maxLength={500}
                  value={reasonInput}
                  onChange={(e) => setReasonInput(e.target.value)}
                  placeholder="Nhập lý do để lưu vào AuditLog..."
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none focus:border-[#78555e] resize-none"
                />
              </div>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setReasonModal(null)}
                  className="rounded-lg px-3.5 py-2 font-semibold text-stone-600 hover:bg-stone-100 cursor-pointer"
                >
                  Hủy
                </button>
                <button
                  type="submit"
                  disabled={isMutating}
                  className={`inline-flex items-center gap-1.5 rounded-lg px-4 py-2 font-bold text-white cursor-pointer ${
                    reasonModal.mode === 'lock' ? 'bg-amber-600 hover:bg-amber-700' : 'bg-rose-600 hover:bg-rose-700'
                  }`}
                >
                  {isMutating && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
                  Xác nhận
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
