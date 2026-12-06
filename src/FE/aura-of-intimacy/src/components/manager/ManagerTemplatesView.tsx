import React, { useCallback, useEffect, useState } from 'react';
import {
  AlertCircle,
  CheckCircle2,
  Edit3,
  Layers,
  Loader2,
  Plus,
  RefreshCw,
  Utensils,
  X,
} from 'lucide-react';
import { managerApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { ManagerFoodCategoryResponse, ManagerMilestoneTemplateResponse } from '../../api/types';

export default function ManagerTemplatesView() {
  const [subTab, setSubTab] = useState<'food' | 'milestones'>('food');
  const [foodCategories, setFoodCategories] = useState<ManagerFoodCategoryResponse[]>([]);
  const [milestones, setMilestones] = useState<ManagerMilestoneTemplateResponse[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  // Food modal
  const [foodModalOpen, setFoodModalOpen] = useState(false);
  const [editingFood, setEditingFood] = useState<ManagerFoodCategoryResponse | null>(null);
  const [foodCode, setFoodCode] = useState('');
  const [foodName, setFoodName] = useState('');
  const [foodSortOrder, setFoodSortOrder] = useState(0);
  const [foodIsActive, setFoodIsActive] = useState(true);

  // Milestone modal
  const [msModalOpen, setMsModalOpen] = useState(false);
  const [editingMs, setEditingMs] = useState<ManagerMilestoneTemplateResponse | null>(null);
  const [msCode, setMsCode] = useState('');
  const [msName, setMsName] = useState('');
  const [msUnit, setMsUnit] = useState<'day' | 'month'>('day');
  const [msValue, setMsValue] = useState(100);
  const [msIsActive, setMsIsActive] = useState(true);

  const loadAll = useCallback(async () => {
    setIsLoading(true);
    setError(null);
    try {
      const [cats, templates] = await Promise.all([
        managerApi.listFoodCategories(),
        managerApi.listMilestones(),
      ]);
      setFoodCategories(cats);
      setMilestones(templates);
    } catch (err) {
      if (!isAbortError(err)) {
        setError(formatApiErrorMessage(err, 'Không thể tải danh mục nội dung.'));
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadAll();
  }, [loadAll]);

  const openFoodModal = (cat?: ManagerFoodCategoryResponse) => {
    setEditingFood(cat ?? null);
    setFoodCode(cat?.code ?? '');
    setFoodName(cat?.name ?? '');
    setFoodSortOrder(cat?.sortOrder ?? foodCategories.length + 1);
    setFoodIsActive(cat?.isActive ?? true);
    setFoodModalOpen(true);
  };

  const handleSaveFood = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsSaving(true);
    setError(null);
    setNotice(null);
    try {
      const body = {
        code: foodCode.trim().toUpperCase(),
        name: foodName.trim(),
        sortOrder: Number(foodSortOrder) || 0,
        isActive: foodIsActive,
      };
      if (editingFood) {
        await managerApi.updateFoodCategory(editingFood.id, body);
        setNotice(`Đã cập nhật danh mục ${body.name}.`);
      } else {
        await managerApi.createFoodCategory(body);
        setNotice(`Đã tạo danh mục ${body.name}.`);
      }
      setFoodModalOpen(false);
      await loadAll();
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể lưu danh mục món ăn.'));
    } finally {
      setIsSaving(false);
    }
  };

  const openMsModal = (ms?: ManagerMilestoneTemplateResponse) => {
    setEditingMs(ms ?? null);
    setMsCode(ms?.code ?? '');
    setMsName(ms?.name ?? '');
    if (ms?.monthNumber) {
      setMsUnit('month');
      setMsValue(ms.monthNumber);
    } else {
      setMsUnit('day');
      setMsValue(ms?.dayNumber ?? 100);
    }
    setMsIsActive(ms?.isActive ?? true);
    setMsModalOpen(true);
  };

  const handleSaveMs = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsSaving(true);
    setError(null);
    setNotice(null);
    try {
      const num = Math.max(1, Number(msValue) || 1);
      const body = {
        code: msCode.trim().toUpperCase(),
        name: msName.trim(),
        dayNumber: msUnit === 'day' ? num : null,
        monthNumber: msUnit === 'month' ? num : null,
        isActive: msIsActive,
      };
      if (editingMs) {
        await managerApi.updateMilestone(editingMs.id, body);
        setNotice(`Đã cập nhật cột mốc ${body.name}.`);
      } else {
        await managerApi.createMilestone(body);
        setNotice(`Đã tạo cột mốc ${body.name}.`);
      }
      setMsModalOpen(false);
      await loadAll();
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể lưu mẫu cột mốc.'));
    } finally {
      setIsSaving(false);
    }
  };

  return (
    <div className="space-y-4 max-w-6xl mx-auto">
      <div className="flex flex-wrap items-center justify-between gap-3 bg-white border border-[#e7e2df] rounded-xl p-3">
        <div className="inline-flex rounded-lg bg-[#faf9f7] border border-[#e7e2df] p-0.5 text-xs font-bold">
          <button
            type="button"
            onClick={() => setSubTab('food')}
            className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 cursor-pointer ${
              subTab === 'food' ? 'bg-[#78555e] text-white' : 'text-stone-600'
            }`}
          >
            <Utensils className="w-3.5 h-3.5" /> Food Categories ({foodCategories.length})
          </button>
          <button
            type="button"
            onClick={() => setSubTab('milestones')}
            className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 cursor-pointer ${
              subTab === 'milestones' ? 'bg-[#78555e] text-white' : 'text-stone-600'
            }`}
          >
            <Layers className="w-3.5 h-3.5" /> Milestone Templates ({milestones.length})
          </button>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => void loadAll()}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} /> Tải lại
          </button>
          <button
            type="button"
            onClick={() => (subTab === 'food' ? openFoodModal() : openMsModal())}
            className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] text-white px-3 py-1.5 text-xs font-bold hover:opacity-95 cursor-pointer"
          >
            <Plus className="w-3.5 h-3.5" />
            {subTab === 'food' ? 'Thêm danh mục món' : 'Thêm mẫu cột mốc'}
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

      {subTab === 'food' ? (
        <div className="rounded-xl bg-white border border-[#e7e2df] overflow-x-auto">
          <table className="w-full text-left text-xs">
            <thead className="bg-[#faf9f7] border-b border-[#e7e2df] text-[11px] uppercase text-stone-500">
              <tr>
                <th className="px-4 py-2.5">Mã (Code)</th>
                <th className="px-4 py-2.5">Tên danh mục</th>
                <th className="px-4 py-2.5 text-right">Thứ tự</th>
                <th className="px-4 py-2.5 text-right">Món đang dùng</th>
                <th className="px-4 py-2.5">Trạng thái</th>
                <th className="px-4 py-2.5 text-right">Thao tác</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-[#e7e2df]">
              {foodCategories.map((c) => (
                <tr key={c.id} className="hover:bg-[#faf9f7]/60">
                  <td className="px-4 py-2.5 font-mono font-bold text-stone-800">{c.code}</td>
                  <td className="px-4 py-2.5 font-semibold text-stone-900">{c.name}</td>
                  <td className="px-4 py-2.5 text-right tabular-nums text-stone-600">{c.sortOrder}</td>
                  <td className="px-4 py-2.5 text-right tabular-nums font-semibold text-stone-700">
                    {c.referencedFoodItemCount}
                  </td>
                  <td className="px-4 py-2.5">
                    <span
                      className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                        c.isActive ? 'bg-emerald-50 text-emerald-700' : 'bg-stone-100 text-stone-500'
                      }`}
                    >
                      {c.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                  <td className="px-4 py-2.5 text-right">
                    <button
                      type="button"
                      onClick={() => openFoodModal(c)}
                      className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1 text-[11px] font-semibold text-stone-700 hover:text-[#78555e] cursor-pointer"
                    >
                      <Edit3 className="w-3 h-3" /> Sửa
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div className="rounded-xl bg-white border border-[#e7e2df] overflow-x-auto">
          <table className="w-full text-left text-xs">
            <thead className="bg-[#faf9f7] border-b border-[#e7e2df] text-[11px] uppercase text-stone-500">
              <tr>
                <th className="px-4 py-2.5">Mã (Code)</th>
                <th className="px-4 py-2.5">Tên cột mốc</th>
                <th className="px-4 py-2.5">Chu kỳ</th>
                <th className="px-4 py-2.5 text-right">Cặp đôi đã dùng</th>
                <th className="px-4 py-2.5">Trạng thái</th>
                <th className="px-4 py-2.5 text-right">Thao tác</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-[#e7e2df]">
              {milestones.map((m) => (
                <tr key={m.id} className="hover:bg-[#faf9f7]/60">
                  <td className="px-4 py-2.5 font-mono font-bold text-stone-800">{m.code}</td>
                  <td className="px-4 py-2.5 font-semibold text-stone-900">{m.name}</td>
                  <td className="px-4 py-2.5 font-mono text-stone-700">
                    {m.dayNumber ? `${m.dayNumber} ngày` : `${m.monthNumber} tháng`}
                  </td>
                  <td className="px-4 py-2.5 text-right tabular-nums font-semibold text-stone-700">
                    {m.referencedCoupleMilestoneCount}
                  </td>
                  <td className="px-4 py-2.5">
                    <span
                      className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                        m.isActive ? 'bg-emerald-50 text-emerald-700' : 'bg-stone-100 text-stone-500'
                      }`}
                    >
                      {m.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                  <td className="px-4 py-2.5 text-right">
                    <button
                      type="button"
                      onClick={() => openMsModal(m)}
                      className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1 text-[11px] font-semibold text-stone-700 hover:text-[#78555e] cursor-pointer"
                    >
                      <Edit3 className="w-3 h-3" /> Sửa
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Food Modal */}
      {foodModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4"
          onClick={() => setFoodModalOpen(false)}
        >
          <div
            className="w-full max-w-md rounded-xl bg-white border border-[#e7e2df] shadow-xl overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-5 py-3.5 border-b border-[#e7e2df] flex items-center justify-between">
              <h3 className="text-sm font-bold text-stone-900">
                {editingFood ? 'Chỉnh sửa danh mục món ăn' : 'Thêm danh mục món ăn'}
              </h3>
              <button type="button" onClick={() => setFoodModalOpen(false)} className="text-stone-400 cursor-pointer">
                <X className="w-4 h-4" />
              </button>
            </div>
            <form onSubmit={(e) => void handleSaveFood(e)} className="p-5 space-y-3.5 text-xs">
              <div>
                <label className="font-bold text-stone-600">Mã danh mục (Code) *</label>
                <input
                  type="text"
                  required
                  maxLength={50}
                  value={foodCode}
                  onChange={(e) => setFoodCode(e.target.value)}
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 font-mono outline-none focus:border-[#78555e]"
                />
              </div>
              <div>
                <label className="font-bold text-stone-600">Tên hiển thị *</label>
                <input
                  type="text"
                  required
                  maxLength={120}
                  value={foodName}
                  onChange={(e) => setFoodName(e.target.value)}
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none focus:border-[#78555e]"
                />
              </div>
              <div>
                <label className="font-bold text-stone-600">Thứ tự sắp xếp</label>
                <input
                  type="number"
                  value={foodSortOrder}
                  onChange={(e) => setFoodSortOrder(Number(e.target.value))}
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none focus:border-[#78555e]"
                />
              </div>
              <label className="flex items-center gap-2 font-semibold text-stone-700 cursor-pointer">
                <input
                  type="checkbox"
                  checked={foodIsActive}
                  onChange={(e) => setFoodIsActive(e.target.checked)}
                  className="accent-[#78555e]"
                />
                Hiển thị cho người dùng chọn khi tạo món mới
              </label>
              {editingFood && !foodIsActive && editingFood.referencedFoodItemCount > 0 && (
                <p className="rounded-lg bg-amber-50 border border-amber-200 p-2.5 text-[11px] text-amber-800">
                  Lưu ý: Có {editingFood.referencedFoodItemCount} món ăn hiện tại đang dùng danh mục này. Người dùng vẫn
                  chỉnh sửa được món cũ nhưng sẽ không thể chọn danh mục này cho món mới.
                </p>
              )}
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setFoodModalOpen(false)}
                  className="rounded-lg px-3.5 py-2 font-semibold text-stone-600 hover:bg-stone-100 cursor-pointer"
                >
                  Hủy
                </button>
                <button
                  type="submit"
                  disabled={isSaving}
                  className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] text-white px-4 py-2 font-bold cursor-pointer"
                >
                  {isSaving && <Loader2 className="w-3.5 h-3.5 animate-spin" />} Lưu
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Milestone Modal */}
      {msModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4"
          onClick={() => setMsModalOpen(false)}
        >
          <div
            className="w-full max-w-md rounded-xl bg-white border border-[#e7e2df] shadow-xl overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-5 py-3.5 border-b border-[#e7e2df] flex items-center justify-between">
              <h3 className="text-sm font-bold text-stone-900">
                {editingMs ? 'Chỉnh sửa mẫu cột mốc' : 'Thêm mẫu cột mốc'}
              </h3>
              <button type="button" onClick={() => setMsModalOpen(false)} className="text-stone-400 cursor-pointer">
                <X className="w-4 h-4" />
              </button>
            </div>
            <form onSubmit={(e) => void handleSaveMs(e)} className="p-5 space-y-3.5 text-xs">
              <div>
                <label className="font-bold text-stone-600">Mã cột mốc (Code) *</label>
                <input
                  type="text"
                  required
                  maxLength={50}
                  value={msCode}
                  onChange={(e) => setMsCode(e.target.value)}
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 font-mono outline-none focus:border-[#78555e]"
                />
              </div>
              <div>
                <label className="font-bold text-stone-600">Tên hiển thị *</label>
                <input
                  type="text"
                  required
                  maxLength={150}
                  value={msName}
                  onChange={(e) => setMsName(e.target.value)}
                  className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none focus:border-[#78555e]"
                />
              </div>
              <div className="grid grid-cols-2 gap-2">
                <div>
                  <label className="font-bold text-stone-600">Đơn vị chu kỳ</label>
                  <select
                    value={msUnit}
                    onChange={(e) => setMsUnit(e.target.value as 'day' | 'month')}
                    className="mt-1 w-full rounded-lg border border-[#e7e2df] bg-white px-3 py-2 outline-none"
                  >
                    <option value="day">Theo ngày (DayNumber)</option>
                    <option value="month">Theo tháng (MonthNumber)</option>
                  </select>
                </div>
                <div>
                  <label className="font-bold text-stone-600">Giá trị *</label>
                  <input
                    type="number"
                    min={1}
                    max={msUnit === 'day' ? 36500 : 1200}
                    required
                    value={msValue}
                    onChange={(e) => setMsValue(Number(e.target.value))}
                    className="mt-1 w-full rounded-lg border border-[#e7e2df] px-3 py-2 outline-none"
                  />
                </div>
              </div>
              <label className="flex items-center gap-2 font-semibold text-stone-700 cursor-pointer">
                <input
                  type="checkbox"
                  checked={msIsActive}
                  onChange={(e) => setMsIsActive(e.target.checked)}
                  className="accent-[#78555e]"
                />
                Kích hoạt mẫu cột mốc
              </label>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setMsModalOpen(false)}
                  className="rounded-lg px-3.5 py-2 font-semibold text-stone-600 hover:bg-stone-100 cursor-pointer"
                >
                  Hủy
                </button>
                <button
                  type="submit"
                  disabled={isSaving}
                  className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] text-white px-4 py-2 font-bold cursor-pointer"
                >
                  {isSaving && <Loader2 className="w-3.5 h-3.5 animate-spin" />} Lưu
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
