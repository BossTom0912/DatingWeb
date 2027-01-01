import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertCircle,
  CheckCircle2,
  Loader2,
  Lock,
  Plus,
  RefreshCw,
  Save,
  Trash2,
  X,
} from 'lucide-react';
import { adminApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { AdminRolesMatrixResponse } from '../../api/types';
import { PERMISSIONS } from '../../utils/permissions';

const LOCKED_ADMIN_PERMS = new Set<string>([PERMISSIONS.CanManageUsers, PERMISSIONS.CanManageRoles]);

export default function AdminRolesMatrixView() {
  const [matrix, setMatrix] = useState<AdminRolesMatrixResponse | null>(null);
  const [drafts, setDrafts] = useState<Record<string, string[]>>({});
  const [isLoading, setIsLoading] = useState(false);
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  // Create custom role modal
  const [createOpen, setCreateOpen] = useState(false);
  const [newCode, setNewCode] = useState('');
  const [newName, setNewName] = useState('');
  const [newDesc, setNewDesc] = useState('');

  const load = useCallback(async () => {
    setIsLoading(true);
    setError(null);
    try {
      const m = await adminApi.getRolesMatrix();
      setMatrix(m);
      const nextDrafts: Record<string, string[]> = {};
      for (const r of m.roles) {
        nextDrafts[r.id] = [...r.permissionCodes];
      }
      setDrafts(nextDrafts);
    } catch (err) {
      if (!isAbortError(err)) {
        setError(formatApiErrorMessage(err, 'Không thể tải ma trận vai trò & phân quyền.'));
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const groupedPermissions = useMemo(() => {
    if (!matrix) return [];
    const groups = new Map<string, typeof matrix.permissions>();
    for (const p of matrix.permissions) {
      const list = groups.get(p.groupName) ?? [];
      list.push(p);
      groups.set(p.groupName, list);
    }
    return Array.from(groups.entries());
  }, [matrix]);

  const dirtyRoleIds = useMemo(() => {
    if (!matrix) return [];
    return matrix.roles
      .filter((r) => {
        const draft = drafts[r.id] ?? [];
        if (draft.length !== r.permissionCodes.length) return true;
        const set = new Set(r.permissionCodes);
        return draft.some((p) => !set.has(p));
      })
      .map((r) => r.id);
  }, [matrix, drafts]);

  const togglePerm = (roleId: string, roleCode: string, permCode: string) => {
    if (roleCode === 'ADMIN' && LOCKED_ADMIN_PERMS.has(permCode)) return;
    setDrafts((prev) => {
      const current = prev[roleId] ?? [];
      const exists = current.includes(permCode);
      return {
        ...prev,
        [roleId]: exists ? current.filter((p) => p !== permCode) : [...current, permCode],
      };
    });
  };

  const handleSaveAllDirty = async () => {
    if (dirtyRoleIds.length === 0) return;
    setIsSaving(true);
    setError(null);
    setNotice(null);
    let saveError: string | null = null;
    try {
      for (const roleId of dirtyRoleIds) {
        await adminApi.updateRolePermissions(roleId, { permissionCodes: drafts[roleId] ?? [] });
      }
      setNotice(`Đã lưu phân quyền cho ${dirtyRoleIds.length} vai trò.`);
    } catch (err) {
      saveError = formatApiErrorMessage(err, 'Không thể lưu phân quyền.');
    } finally {
      await load();
      if (saveError) {
        setError(saveError);
      }
      setIsSaving(false);
    }
  };

  const handleCreateRole = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsSaving(true);
    setError(null);
    setNotice(null);
    try {
      await adminApi.createRole({
        code: newCode.trim().toUpperCase(),
        name: newName.trim(),
        description: newDesc.trim() || null,
        permissionCodes: [],
      });
      setCreateOpen(false);
      setNewCode('');
      setNewName('');
      setNewDesc('');
      setNotice('Đã tạo vai trò tùy biến mới.');
      await load();
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể tạo vai trò mới.'));
    } finally {
      setIsSaving(false);
    }
  };

  const handleDeleteRole = async (roleId: string, code: string) => {
    if (!window.confirm(`Xác nhận xóa vai trò tùy biến ${code}?`)) return;
    setIsSaving(true);
    setError(null);
    try {
      await adminApi.deleteRole(roleId);
      setNotice(`Đã xóa vai trò ${code}.`);
      await load();
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể xóa vai trò này.'));
    } finally {
      setIsSaving(false);
    }
  };

  return (
    <div className="space-y-4 max-w-7xl mx-auto">
      <div className="flex flex-wrap items-center justify-between gap-2 bg-white border border-[#e7e2df] rounded-xl p-3">
        <div>
          <h2 className="text-sm font-bold text-stone-900">Ma trận Phân quyền RBAC (Roles × Permissions)</h2>
          <p className="text-[11px] text-stone-500">
            Các vai trò hệ thống (USER, MANAGER, ADMIN) được bảo vệ xóa; ADMIN luôn giữ CanManageUsers & CanManageRoles.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => void load()}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} /> Tải lại
          </button>
          <button
            type="button"
            onClick={() => setCreateOpen(true)}
            className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] text-white px-3 py-1.5 text-xs font-bold hover:opacity-95 cursor-pointer"
          >
            <Plus className="w-3.5 h-3.5" /> Tạo Role tùy biến
          </button>
        </div>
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

      {dirtyRoleIds.length > 0 && (
        <div className="sticky top-0 z-20 flex items-center justify-between gap-3 rounded-xl bg-amber-50 border border-amber-300 px-4 py-2.5 text-xs text-amber-900 shadow-sm">
          <span>
            Bạn có thay đổi phân quyền chưa lưu trên <strong>{dirtyRoleIds.length}</strong> vai trò. Người dùng thuộc
            vai trò bị sửa sẽ được làm mới phiên bảo mật.
          </span>
          <button
            type="button"
            disabled={isSaving}
            onClick={() => void handleSaveAllDirty()}
            className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] text-white px-4 py-1.5 font-bold cursor-pointer"
          >
            {isSaving ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Save className="w-3.5 h-3.5" />}
            Lưu thay đổi
          </button>
        </div>
      )}

      {matrix && (
        <div className="rounded-xl bg-white border border-[#e7e2df] overflow-x-auto">
          <table className="w-full text-left text-xs">
            <thead className="bg-[#faf9f7] border-b border-[#e7e2df]">
              <tr>
                <th className="px-4 py-3 text-[11px] uppercase text-stone-500 min-w-[260px]">Permission</th>
                {matrix.roles.map((r) => (
                  <th key={r.id} className="px-3 py-3 text-center min-w-[120px]">
                    <div className="flex flex-col items-center gap-0.5">
                      <div className="flex items-center gap-1">
                        <span className="font-mono font-bold text-stone-900">{r.code}</span>
                        {r.isSystemRole ? (
                          <Lock className="w-3 h-3 text-stone-400" />
                        ) : (
                          <button
                            type="button"
                            onClick={() => void handleDeleteRole(r.id, r.code)}
                            title="Xóa vai trò tùy biến"
                            className="text-stone-400 hover:text-rose-600 cursor-pointer"
                          >
                            <Trash2 className="w-3 h-3" />
                          </button>
                        )}
                      </div>
                      <span className="text-[10px] font-normal text-stone-500 tabular-nums">
                        {r.assignedUserCount} users
                      </span>
                    </div>
                  </th>
                ))}
              </tr>
            </thead>
            <tbody className="divide-y divide-[#e7e2df]">
              {groupedPermissions.map(([groupName, perms]) => (
                <React.Fragment key={groupName}>
                  <tr className="bg-stone-50/90">
                    <td
                      colSpan={matrix.roles.length + 1}
                      className="px-4 py-1.5 text-[10px] font-bold uppercase tracking-wider text-[#78555e]"
                    >
                      Nhóm quyền: {groupName}
                    </td>
                  </tr>
                  {perms.map((p) => (
                    <tr key={p.id} className="hover:bg-[#faf9f7]/60">
                      <td className="px-4 py-2">
                        <p className="font-mono font-semibold text-stone-800">{p.code}</p>
                        <p className="text-[11px] text-stone-500">{p.name}</p>
                      </td>
                      {matrix.roles.map((r) => {
                        const checked = (drafts[r.id] ?? []).includes(p.code);
                        const locked = r.code === 'ADMIN' && LOCKED_ADMIN_PERMS.has(p.code);
                        return (
                          <td key={r.id} className="px-3 py-2 text-center">
                            <input
                              type="checkbox"
                              checked={checked}
                              disabled={locked}
                              onChange={() => togglePerm(r.id, r.code, p.code)}
                              className="w-4 h-4 accent-[#78555e] cursor-pointer disabled:opacity-60"
                            />
                          </td>
                        );
                      })}
                    </tr>
                  ))}
                </React.Fragment>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Create Custom Role Modal */}
      {createOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4"
          onClick={() => setCreateOpen(false)}
        >
          <div
            className="w-full max-w-md rounded-xl bg-white border border-[#e7e2df] shadow-xl overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-5 py-3.5 border-b border-[#e7e2df] flex items-center justify-between">
              <h3 className="text-sm font-bold text-stone-900">Tạo vai trò tùy biến mới</h3>
              <button type="button" onClick={() => setCreateOpen(false)} className="text-stone-400 cursor-pointer">
                <X className="w-4 h-4" />
              </button>
            </div>
            <form onSubmit={(e) => void handleCreateRole(e)} className="p-5 space-y-3 text-xs">
              <div>
                <label className="font-bold text-stone-600">Mã vai trò (Code) *</label>
                <input
                  type="text"
                  required
                  maxLength={50}
                  value={newCode}
                  onChange={(e) => setNewCode(e.target.value)}
                  placeholder="VD: AUDITOR hoặc SUPPORT_LEAD"
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 font-mono uppercase outline-none focus:border-[#78555e]"
                />
              </div>
              <div>
                <label className="font-bold text-stone-600">Tên hiển thị *</label>
                <input
                  type="text"
                  required
                  maxLength={100}
                  value={newName}
                  onChange={(e) => setNewName(e.target.value)}
                  placeholder="Kiểm toán viên hệ thống"
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none focus:border-[#78555e]"
                />
              </div>
              <div>
                <label className="font-bold text-stone-600">Mô tả</label>
                <input
                  type="text"
                  maxLength={300}
                  value={newDesc}
                  onChange={(e) => setNewDesc(e.target.value)}
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none focus:border-[#78555e]"
                />
              </div>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setCreateOpen(false)}
                  className="rounded-lg px-3.5 py-2 font-semibold text-stone-600 hover:bg-stone-100 cursor-pointer"
                >
                  Hủy
                </button>
                <button
                  type="submit"
                  disabled={isSaving}
                  className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] text-white px-4 py-2 font-bold cursor-pointer"
                >
                  {isSaving && <Loader2 className="w-3.5 h-3.5 animate-spin" />} Tạo Role
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
