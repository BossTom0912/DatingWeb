import React, { useCallback, useEffect, useState } from 'react';
import {
  AlertCircle,
  Clock,
  Download,
  FileJson,
  List,
  Loader2,
  RefreshCw,
  Search,
  X,
} from 'lucide-react';
import { adminApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { AdminAuditLogItemResponse } from '../../api/types';
import { formatUtcDateTime } from '../../utils/dateTime';

function parseJsonObject(raw?: string | null): Record<string, unknown> | null {
  if (!raw) return null;
  try {
    const parsed = JSON.parse(raw);
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      return parsed as Record<string, unknown>;
    }
    return { value: parsed };
  } catch {
    return { raw };
  }
}

function formatDiffValue(v: unknown): string {
  if (v === undefined) return '—';
  if (v === null) return 'null';
  if (typeof v === 'string') return v;
  return JSON.stringify(v);
}

export default function AdminAuditLogsView() {
  const [items, setItems] = useState<AdminAuditLogItemResponse[]>([]);
  const [totalItems, setTotalItems] = useState(0);
  const [pageNumber, setPageNumber] = useState(1);
  const [viewMode, setViewMode] = useState<'table' | 'timeline'>('table');

  const [actionFilter, setActionFilter] = useState('');
  const [entityFilter, setEntityFilter] = useState('');
  const [search, setSearch] = useState('');
  const [isLoading, setIsLoading] = useState(false);
  const [isExporting, setIsExporting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [selectedLog, setSelectedLog] = useState<AdminAuditLogItemResponse | null>(null);

  const load = useCallback(
    async (page = pageNumber) => {
      setIsLoading(true);
      setError(null);
      try {
        const res = await adminApi.listAuditLogs({
          pageNumber: page,
          pageSize: 25,
          action: actionFilter.trim() || undefined,
          entityName: entityFilter || undefined,
          search: search.trim() || undefined,
        });
        setItems(res.items);
        setTotalItems(res.totalItems);
        setPageNumber(res.pageNumber);
      } catch (err) {
        if (!isAbortError(err)) {
          setError(formatApiErrorMessage(err, 'Không thể tải nhật ký kiểm toán.'));
        }
      } finally {
        setIsLoading(false);
      }
    },
    [pageNumber, actionFilter, entityFilter, search],
  );

  useEffect(() => {
    void load(1);
  }, [entityFilter]);

  const handleExport = async (format: 'csv' | 'json') => {
    setIsExporting(true);
    setError(null);
    try {
      const blob = await adminApi.exportAuditLogs({
        format,
        action: actionFilter.trim() || undefined,
        entityName: entityFilter || undefined,
        search: search.trim() || undefined,
      });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `audit-logs-${new Date().toISOString().slice(0, 10)}.${format}`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể xuất nhật ký kiểm toán.'));
    } finally {
      setIsExporting(false);
    }
  };

  const diffRows = (() => {
    if (!selectedLog) return [];
    const oldObj = parseJsonObject(selectedLog.oldValueJson) ?? {};
    const newObj = parseJsonObject(selectedLog.newValueJson) ?? {};
    const keys = Array.from(new Set([...Object.keys(oldObj), ...Object.keys(newObj)])).sort();
    return keys.map((key) => {
      const oldVal = formatDiffValue(oldObj[key]);
      const newVal = formatDiffValue(newObj[key]);
      return { key, oldVal, newVal, changed: oldVal !== newVal };
    });
  })();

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
                if (e.key === 'Enter') void load(1);
              }}
              placeholder="Tìm path, IP, action..."
              className="pl-8 pr-3 py-1.5 text-xs rounded-lg border border-[#e7e2df] bg-[#faf9f7] outline-none focus:border-[#78555e] w-52"
            />
          </div>
          <input
            type="text"
            value={actionFilter}
            onChange={(e) => setActionFilter(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') void load(1);
            }}
            placeholder="Lọc Action (vd: Admin.User)"
            className="px-3 py-1.5 text-xs rounded-lg border border-[#e7e2df] bg-white outline-none focus:border-[#78555e] w-44 font-mono"
          />
          <select
            value={entityFilter}
            onChange={(e) => setEntityFilter(e.target.value)}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="">Tất cả Entity</option>
            <option value="User">User</option>
            <option value="Role">Role</option>
            <option value="AppSetting">AppSetting</option>
            <option value="Report">Report</option>
            <option value="SupportTicket">SupportTicket</option>
            <option value="Memory">Memory</option>
            <option value="DatePlanDiaryNote">DatePlanDiaryNote</option>
            <option value="CoupleDisconnectionRequest">CoupleDisconnectionRequest</option>
          </select>
        </div>

        <div className="flex items-center gap-2">
          <div className="inline-flex rounded-lg bg-[#faf9f7] border border-[#e7e2df] p-0.5 text-[11px] font-bold">
            <button
              type="button"
              onClick={() => setViewMode('table')}
              className={`inline-flex items-center gap-1 rounded-md px-2 py-1 cursor-pointer ${
                viewMode === 'table' ? 'bg-[#78555e] text-white' : 'text-stone-600'
              }`}
            >
              <List className="w-3 h-3" /> Table
            </button>
            <button
              type="button"
              onClick={() => setViewMode('timeline')}
              className={`inline-flex items-center gap-1 rounded-md px-2 py-1 cursor-pointer ${
                viewMode === 'timeline' ? 'bg-[#78555e] text-white' : 'text-stone-600'
              }`}
            >
              <Clock className="w-3 h-3" /> Timeline
            </button>
          </div>

          <button
            type="button"
            disabled={isExporting}
            onClick={() => void handleExport('csv')}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <Download className="w-3.5 h-3.5" /> CSV
          </button>
          <button
            type="button"
            disabled={isExporting}
            onClick={() => void handleExport('json')}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <FileJson className="w-3.5 h-3.5" /> JSON
          </button>
          <button
            type="button"
            onClick={() => void load(pageNumber)}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
          </button>
        </div>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs text-rose-700">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{error}</span>
        </div>
      )}

      {viewMode === 'table' ? (
        <div className="rounded-xl bg-white border border-[#e7e2df] overflow-x-auto">
          <table className="w-full text-left text-xs">
            <thead className="bg-[#faf9f7] border-b border-[#e7e2df] text-[11px] uppercase text-stone-500">
              <tr>
                <th className="px-3.5 py-2.5">Thời gian</th>
                <th className="px-3.5 py-2.5">Actor</th>
                <th className="px-3.5 py-2.5">Action</th>
                <th className="px-3.5 py-2.5">Entity</th>
                <th className="px-3.5 py-2.5">HTTP / IP</th>
                <th className="px-3.5 py-2.5 text-right">Diff</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-[#e7e2df]">
              {items.map((log) => (
                <tr
                  key={log.id}
                  onClick={() => setSelectedLog(log)}
                  className="hover:bg-[#faf9f7] cursor-pointer"
                >
                  <td className="px-3.5 py-2 font-mono text-[11px] text-stone-600 whitespace-nowrap">
                    {formatUtcDateTime(log.createdAt)}
                  </td>
                  <td className="px-3.5 py-2">
                    <span className="font-semibold text-stone-800">{log.actorDisplayName ?? 'System'}</span>
                    {log.actorEmail && <span className="block font-mono text-[10px] text-stone-400">{log.actorEmail}</span>}
                  </td>
                  <td className="px-3.5 py-2 font-mono font-bold text-[#78555e]">{log.action}</td>
                  <td className="px-3.5 py-2 font-mono text-[11px] text-stone-700">
                    {log.entityName}
                    {log.entityId && <span className="text-stone-400"> #{log.entityId.slice(0, 8)}</span>}
                  </td>
                  <td className="px-3.5 py-2 font-mono text-[10px] text-stone-500">
                    {log.httpMethod ?? '—'} {log.requestPath ?? ''}
                    {log.ipAddress && <span className="block text-stone-400">{log.ipAddress}</span>}
                  </td>
                  <td className="px-3.5 py-2 text-right font-semibold text-[#78555e]">Xem Diff →</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div className="space-y-2.5">
          {items.map((log) => (
            <div
              key={log.id}
              onClick={() => setSelectedLog(log)}
              className="rounded-xl bg-white border border-[#e7e2df] p-3.5 hover:border-[#78555e]/50 cursor-pointer flex items-start justify-between gap-3 text-xs"
            >
              <div className="space-y-1">
                <div className="flex items-center gap-2 flex-wrap">
                  <span className="font-mono font-bold text-[#78555e]">{log.action}</span>
                  <span className="rounded bg-stone-100 px-1.5 py-0.5 font-mono text-[10px] text-stone-600">
                    {log.entityName}
                  </span>
                  <span className="text-stone-500">bởi {log.actorDisplayName ?? 'System'}</span>
                </div>
                <p className="font-mono text-[10px] text-stone-400">
                  {log.httpMethod} {log.requestPath} • IP: {log.ipAddress ?? '—'}
                </p>
              </div>
              <span className="font-mono text-[10px] text-stone-500 shrink-0">
                {formatUtcDateTime(log.createdAt)}
              </span>
            </div>
          ))}
        </div>
      )}

      {totalItems > 25 && (
        <div className="flex items-center justify-between text-xs text-stone-500">
          <span>
            Trang {pageNumber} / {Math.ceil(totalItems / 25)} ({totalItems} sự kiện)
          </span>
          <div className="flex gap-2">
            <button
              type="button"
              disabled={pageNumber <= 1}
              onClick={() => void load(pageNumber - 1)}
              className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
            >
              Trang trước
            </button>
            <button
              type="button"
              disabled={pageNumber * 25 >= totalItems}
              onClick={() => void load(pageNumber + 1)}
              className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
            >
              Trang sau
            </button>
          </div>
        </div>
      )}

      {/* Visual JSON Before / After Diff Drawer */}
      {selectedLog && (
        <div
          className="fixed inset-0 z-50 flex justify-end bg-black/35 backdrop-blur-xs"
          onClick={() => setSelectedLog(null)}
        >
          <div
            className="w-full max-w-xl bg-white h-full border-l border-[#e7e2df] shadow-2xl flex flex-col overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-5 py-4 border-b border-[#e7e2df] bg-[#faf9f7] flex items-center justify-between">
              <div>
                <h3 className="text-sm font-bold font-mono text-[#78555e]">{selectedLog.action}</h3>
                <p className="text-[11px] text-stone-500 font-mono">
                  {formatUtcDateTime(selectedLog.createdAt)} • {selectedLog.entityName}
                </p>
              </div>
              <button
                type="button"
                onClick={() => setSelectedLog(null)}
                className="p-1.5 rounded-lg text-stone-500 hover:bg-stone-200/60 cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="flex-1 overflow-y-auto p-5 space-y-4 text-xs">
              <div className="grid grid-cols-2 gap-2 rounded-xl bg-[#faf9f7] border border-[#e7e2df] p-3 font-mono text-[11px]">
                <div>
                  <span className="text-stone-400 block">Actor</span>
                  <strong>{selectedLog.actorDisplayName ?? 'System'}</strong>
                </div>
                <div>
                  <span className="text-stone-400 block">IP Address</span>
                  <strong>{selectedLog.ipAddress ?? '—'}</strong>
                </div>
                <div>
                  <span className="text-stone-400 block">Entity ID</span>
                  <strong className="break-all">{selectedLog.entityId ?? '—'}</strong>
                </div>
                <div>
                  <span className="text-stone-400 block">Correlation ID</span>
                  <strong className="break-all">{selectedLog.correlationId ?? '—'}</strong>
                </div>
              </div>

              {/* Field-by-field Before / After Diff */}
              <div className="space-y-2">
                <p className="text-[11px] font-bold uppercase tracking-wider text-stone-500">
                  So sánh Thay đổi (Before → After)
                </p>
                {diffRows.length === 0 ? (
                  <p className="text-stone-400 italic">Sự kiện này không có payload Before/After.</p>
                ) : (
                  <div className="rounded-xl border border-[#e7e2df] overflow-hidden">
                    <table className="w-full text-left font-mono text-[11px]">
                      <thead className="bg-[#faf9f7] border-b border-[#e7e2df] text-stone-500">
                        <tr>
                          <th className="px-3 py-2">Trường</th>
                          <th className="px-3 py-2">Trước (Old)</th>
                          <th className="px-3 py-2">Sau (New)</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[#e7e2df]">
                        {diffRows.map((row) => (
                          <tr key={row.key} className={row.changed ? 'bg-amber-50/40' : ''}>
                            <td className="px-3 py-2 font-bold text-stone-800">{row.key}</td>
                            <td className="px-3 py-2 text-rose-700 bg-rose-50/40 break-all">{row.oldVal}</td>
                            <td className="px-3 py-2 text-emerald-800 bg-emerald-50/40 break-all">{row.newVal}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
