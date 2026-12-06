import React, { useCallback, useEffect, useState } from 'react';
import {
  AlertCircle,
  ArrowRight,
  Flag,
  Layers,
  LifeBuoy,
  Loader2,
  RefreshCw,
  Utensils,
} from 'lucide-react';
import { managerApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { ManagerDashboardResponse } from '../../api/types';
import { formatUtcDateTime } from '../../utils/dateTime';

interface ManagerDashboardViewProps {
  onNavigateTab: (tab: 'reports' | 'tickets' | 'templates', preselectId?: string) => void;
}

export default function ManagerDashboardView({ onNavigateTab }: ManagerDashboardViewProps) {
  const [data, setData] = useState<ManagerDashboardResponse | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setIsLoading(true);
    setError(null);
    try {
      const res = await managerApi.getDashboard();
      setData(res);
    } catch (err) {
      if (!isAbortError(err)) {
        setError(formatApiErrorMessage(err, 'Không thể tải tổng quan vận hành Manager.'));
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
        Đang tải số liệu vận hành...
      </div>
    );
  }

  return (
    <div className="space-y-6 max-w-7xl mx-auto">
      <div className="flex items-center justify-between gap-3">
        <div>
          <h1 className="text-xl font-bold text-stone-900">Tổng quan Vận hành & Kiểm duyệt</h1>
          <p className="text-xs text-stone-500 mt-0.5">
            Theo dõi hàng đợi báo cáo vi phạm, yêu cầu hỗ trợ người dùng và danh mục nội dung.
          </p>
        </div>
        <button
          type="button"
          onClick={() => void load()}
          className="inline-flex items-center gap-1.5 rounded-xl bg-white border border-[#e7e2df] px-3 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
          Làm mới
        </button>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-xl bg-rose-50 border border-rose-200 px-4 py-3 text-xs text-rose-700">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{error}</span>
        </div>
      )}

      {data && (
        <>
          {/* KPI Grid */}
          <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
            <div className="rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2">
              <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
                <span>Báo cáo chờ xử lý</span>
                <Flag className="w-4 h-4 text-rose-600" />
              </div>
              <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.pendingReportsCount}</p>
              <p className="text-[11px] text-stone-500 tabular-nums">
                {data.reviewingReportsCount} đang xem xét •{' '}
                <span className="font-semibold text-amber-700">{data.unassignedReportsCount} chưa nhận</span>
              </p>
            </div>

            <div className="rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2">
              <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
                <span>Yêu cầu hỗ trợ đang mở</span>
                <LifeBuoy className="w-4 h-4 text-sky-600" />
              </div>
              <p className="text-2xl font-bold text-stone-900 tabular-nums">
                {data.openTicketsCount + data.inProgressTicketsCount}
              </p>
              <p className="text-[11px] text-stone-500 tabular-nums">
                <span className="font-semibold text-rose-700">{data.highPriorityOpenTicketsCount} ưu tiên cao</span> •{' '}
                {data.unassignedTicketsCount} chưa phân công
              </p>
            </div>

            <div className="rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2">
              <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
                <span>Danh mục món ăn active</span>
                <Utensils className="w-4 h-4 text-[#78555e]" />
              </div>
              <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.activeFoodCategoriesCount}</p>
              <button
                type="button"
                onClick={() => onNavigateTab('templates')}
                className="text-[11px] font-semibold text-[#78555e] hover:underline cursor-pointer"
              >
                Quản lý danh mục →
              </button>
            </div>

            <div className="rounded-xl bg-white border border-[#e7e2df] p-4 space-y-2">
              <div className="flex items-center justify-between text-xs font-semibold text-stone-500">
                <span>Mẫu cột mốc active</span>
                <Layers className="w-4 h-4 text-emerald-600" />
              </div>
              <p className="text-2xl font-bold text-stone-900 tabular-nums">{data.activeMilestoneTemplatesCount}</p>
              <button
                type="button"
                onClick={() => onNavigateTab('templates')}
                className="text-[11px] font-semibold text-[#78555e] hover:underline cursor-pointer"
              >
                Quản lý mẫu cột mốc →
              </button>
            </div>
          </div>

          {/* Urgent Queues */}
          <div className="grid grid-cols-1 lg:grid-cols-2 gap-5">
            {/* Urgent Reports */}
            <div className="rounded-xl bg-white border border-[#e7e2df] overflow-hidden">
              <div className="px-4 py-3 border-b border-[#e7e2df] flex items-center justify-between bg-[#faf9f7]/60">
                <h2 className="text-xs font-bold uppercase tracking-wider text-stone-700">
                  Báo cáo cần ưu tiên ({data.urgentReports.length})
                </h2>
                <button
                  type="button"
                  onClick={() => onNavigateTab('reports')}
                  className="inline-flex items-center gap-1 text-xs font-semibold text-[#78555e] hover:underline cursor-pointer"
                >
                  Mở hàng đợi <ArrowRight className="w-3.5 h-3.5" />
                </button>
              </div>
              <div className="divide-y divide-[#e7e2df]">
                {data.urgentReports.length === 0 ? (
                  <p className="p-6 text-center text-xs text-stone-500">Không có báo cáo tồn đọng.</p>
                ) : (
                  data.urgentReports.map((r) => (
                    <button
                      key={r.id}
                      type="button"
                      onClick={() => onNavigateTab('reports', r.id)}
                      className="w-full text-left px-4 py-3 hover:bg-[#faf9f7] flex items-center justify-between gap-3 cursor-pointer"
                    >
                      <div className="min-w-0">
                        <div className="flex items-center gap-2">
                          <span className="rounded bg-stone-100 px-1.5 py-0.5 font-mono text-[10px] font-bold text-stone-700">
                            {r.targetType}
                          </span>
                          <span className="text-xs font-bold text-stone-900 truncate">{r.reasonCode}</span>
                        </div>
                        <p className="text-[11px] text-stone-500 truncate mt-0.5">
                          Người báo cáo: {r.reporterDisplayName} • {formatUtcDateTime(r.createdAt)}
                        </p>
                      </div>
                      <span
                        className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                          r.assignedManagerId ? 'bg-sky-50 text-sky-700' : 'bg-amber-50 text-amber-700'
                        }`}
                      >
                        {r.assignedManagerName ?? 'Chưa nhận'}
                      </span>
                    </button>
                  ))
                )}
              </div>
            </div>

            {/* Urgent Tickets */}
            <div className="rounded-xl bg-white border border-[#e7e2df] overflow-hidden">
              <div className="px-4 py-3 border-b border-[#e7e2df] flex items-center justify-between bg-[#faf9f7]/60">
                <h2 className="text-xs font-bold uppercase tracking-wider text-stone-700">
                  Support Tickets cần phản hồi ({data.urgentTickets.length})
                </h2>
                <button
                  type="button"
                  onClick={() => onNavigateTab('tickets')}
                  className="inline-flex items-center gap-1 text-xs font-semibold text-[#78555e] hover:underline cursor-pointer"
                >
                  Mở hộp thư <ArrowRight className="w-3.5 h-3.5" />
                </button>
              </div>
              <div className="divide-y divide-[#e7e2df]">
                {data.urgentTickets.length === 0 ? (
                  <p className="p-6 text-center text-xs text-stone-500">Không có ticket đang chờ.</p>
                ) : (
                  data.urgentTickets.map((t) => (
                    <button
                      key={t.id}
                      type="button"
                      onClick={() => onNavigateTab('tickets', t.id)}
                      className="w-full text-left px-4 py-3 hover:bg-[#faf9f7] flex items-center justify-between gap-3 cursor-pointer"
                    >
                      <div className="min-w-0">
                        <div className="flex items-center gap-2">
                          <span
                            className={`rounded px-1.5 py-0.5 text-[10px] font-bold ${
                              t.priority === 'High'
                                ? 'bg-rose-100 text-rose-700'
                                : t.priority === 'Normal'
                                  ? 'bg-sky-50 text-sky-700'
                                  : 'bg-stone-100 text-stone-600'
                            }`}
                          >
                            {t.priority}
                          </span>
                          <span className="text-xs font-bold text-stone-900 truncate">{t.subject}</span>
                        </div>
                        <p className="text-[11px] text-stone-500 truncate mt-0.5">
                          {t.userDisplayName} ({t.userEmail}) • {t.messageCount} tin nhắn
                        </p>
                      </div>
                      <span className="shrink-0 font-mono text-[10px] text-stone-400">
                        {formatUtcDateTime(t.createdAt)}
                      </span>
                    </button>
                  ))
                )}
              </div>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
