import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  CheckCircle2,
  HeartHandshake,
  Loader2,
  RefreshCw,
  ShieldCheck,
  XCircle,
} from 'lucide-react';
import { adminApi } from '../../api/endpoints';
import { DISCONNECTION_STATUS_LABELS, formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { realtimeClient } from '../../api/realtimeClient';
import { AdminDisconnectionRequestItemResponse } from '../../api/types';
import { formatUtcDateTime } from '../../utils/dateTime';

export default function AdminDisconnectionQueueView() {
  const [items, setItems] = useState<AdminDisconnectionRequestItemResponse[]>([]);
  const [pageNumber, setPageNumber] = useState(1);
  const [totalItems, setTotalItems] = useState(0);
  const [totalPages, setTotalPages] = useState(0);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [statusFilter, setStatusFilter] = useState<string>('PendingAdminReview');
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [decisionReasons, setDecisionReasons] = useState<Record<string, string>>({});
  const [submittingId, setSubmittingId] = useState<string | null>(null);

  const pageNumberRef = useRef(pageNumber);
  pageNumberRef.current = pageNumber;
  const listAbortRef = useRef<AbortController | null>(null);
  const listSeqRef = useRef(0);

  useEffect(() => {
    return () => {
      listAbortRef.current?.abort();
      listSeqRef.current += 1;
    };
  }, []);

  const load = useCallback(
    async (page = pageNumberRef.current) => {
      listAbortRef.current?.abort();
      const controller = new AbortController();
      listAbortRef.current = controller;
      const seq = ++listSeqRef.current;

      setIsLoading(true);
      setError(null);
      try {
        let targetPage = page;
        for (let attempt = 0; attempt < 2; attempt += 1) {
          const res = await adminApi.listDisconnectionRequests(
            {
              pageNumber: targetPage,
              pageSize: 30,
              status: statusFilter || undefined,
            },
            controller.signal,
          );
          if (controller.signal.aborted || seq !== listSeqRef.current) return;
          if (attempt === 0 && res.items.length === 0 && res.pageNumber > 1 && res.totalPages > 0) {
            const fallbackPage = Math.max(1, Math.min(targetPage, res.totalPages));
            if (fallbackPage < targetPage) {
              targetPage = fallbackPage;
              continue;
            }
          }
          setItems(res.items);
          setTotalItems(res.totalItems);
          setPageNumber(res.pageNumber);
          setTotalPages(res.totalPages);
          setHasNextPage(res.hasNextPage);
          break;
        }
      } catch (err) {
        if (controller.signal.aborted || isAbortError(err) || seq !== listSeqRef.current) return;
        setError(formatApiErrorMessage(err, 'Không thể tải danh sách yêu cầu ngắt kết nối.'));
      } finally {
        if (seq === listSeqRef.current) {
          setIsLoading(false);
        }
      }
    },
    [statusFilter],
  );

  const latestLoadRef = useRef(load);
  latestLoadRef.current = load;

  useEffect(() => {
    void load(1);
  }, [load]);

  useEffect(() => {
    return realtimeClient.subscribe((event) => {
      if (event.eventType === 'AdminQueueChanged') {
        void latestLoadRef.current(pageNumberRef.current);
      }
    });
  }, []);

  const handleDecision = async (requestId: string, approve: boolean) => {
    const reason = (decisionReasons[requestId] ?? '').trim();
    if (reason.length < 10 || reason.length > 1000) {
      setError('Lý do phán quyết của Admin phải từ 10 đến 1000 ký tự.');
      return;
    }

    setSubmittingId(requestId);
    setError(null);
    setNotice(null);
    try {
      await adminApi.decideDisconnectionRequest(requestId, { approve, reason });
      setNotice(
        approve
          ? 'Đã phê duyệt ngắt kết nối cặp đôi và thông báo cho cả hai thành viên.'
          : 'Đã từ chối yêu cầu ngắt kết nối (áp dụng thời gian chờ 7 ngày).',
      );
      setDecisionReasons((prev) => {
        const next = { ...prev };
        delete next[requestId];
        return next;
      });
      await load(pageNumberRef.current);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể gửi phán quyết.'));
    } finally {
      setSubmittingId(null);
    }
  };

  return (
    <div className="space-y-4 max-w-6xl mx-auto">
      <div className="flex flex-wrap items-center justify-between gap-2 bg-white border border-[#e7e2df] rounded-xl p-3">
        <div className="flex items-center gap-2">
          <HeartHandshake className="w-4 h-4 text-[#78555e]" />
          <span className="text-xs font-bold text-stone-900">Hàng đợi Phân xử Ngắt kết nối Cặp đôi</span>
        </div>

        <div className="flex items-center gap-2">
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="PendingAdminReview">Đang chờ Admin xử lý</option>
            <option value="">Tất cả trạng thái</option>
            <option value="AdminApproved">Admin đã duyệt</option>
            <option value="AdminRejected">Admin đã từ chối</option>
            <option value="PendingPartnerApproval">Đang chờ đối tác</option>
            <option value="PartnerRejected">Đối tác đã từ chối</option>
          </select>
          <button
            type="button"
            onClick={() => void load(pageNumber)}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} /> Tải lại ({totalItems})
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

      {items.length === 0 ? (
        <div className="rounded-xl bg-white border border-[#e7e2df] p-12 text-center text-xs text-stone-400">
          Không có yêu cầu ngắt kết nối nào trong bộ lọc hiện tại.
        </div>
      ) : (
        <div className="space-y-4">
          {items.map((item) => {
            const isPendingAdmin = item.status === 'PendingAdminReview';
            return (
              <div key={item.id} className="rounded-xl bg-white border border-[#e7e2df] overflow-hidden">
                <div className="px-4 py-3 border-b border-[#e7e2df] bg-[#faf9f7] flex flex-wrap items-center justify-between gap-2 text-xs">
                  <div className="flex items-center gap-2">
                    <span className="font-mono font-bold text-stone-600">#{item.id.slice(0, 8)}</span>
                    <span className="font-bold text-stone-900">
                      Couple: {item.coupleDisplayName ?? `${item.requestedByDisplayName} & ${item.partnerDisplayName ?? 'Partner'}`}
                    </span>
                  </div>
                  <div className="flex items-center gap-2">
                    <span
                      className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                        isPendingAdmin
                          ? 'bg-amber-100 text-amber-800'
                          : item.status === 'AdminApproved'
                            ? 'bg-emerald-50 text-emerald-700'
                            : 'bg-stone-100 text-stone-600'
                      }`}
                    >
                      {DISCONNECTION_STATUS_LABELS[item.status] ?? item.status}
                    </span>
                    <span className="font-mono text-[10px] text-stone-400">{formatUtcDateTime(item.createdAt)}</span>
                  </div>
                </div>

                {/* 2-Column Side-by-Side Comparison */}
                <div className="grid grid-cols-1 md:grid-cols-2 divide-y md:divide-y-0 md:divide-x divide-[#e7e2df] text-xs">
                  <div className="p-4 space-y-1.5">
                    <p className="text-[10px] font-bold uppercase tracking-wider text-[#78555e]">
                      Bên yêu cầu (Requester)
                    </p>
                    <p className="font-bold text-stone-900">
                      {item.requestedByDisplayName}{' '}
                      <span className="font-mono font-normal text-stone-500">({item.requestedByEmail})</span>
                    </p>
                    <div className="rounded-lg bg-[#faf9f7] border border-[#e7e2df] p-3 text-stone-800 whitespace-pre-wrap">
                      {item.requestReason}
                    </div>
                  </div>

                  <div className="p-4 space-y-1.5">
                    <p className="text-[10px] font-bold uppercase tracking-wider text-stone-500">
                      Phản hồi từ Đối tác (Partner)
                    </p>
                    <p className="font-bold text-stone-900">
                      {item.partnerDisplayName ?? 'Không rõ'}{' '}
                      {item.partnerEmail && (
                        <span className="font-mono font-normal text-stone-500">({item.partnerEmail})</span>
                      )}
                    </p>
                    <div className="rounded-lg bg-[#faf9f7] border border-[#e7e2df] p-3 text-stone-700 whitespace-pre-wrap">
                      {item.partnerReason ?? (
                        <span className="italic text-stone-400">
                          Đối tác chưa phản hồi (hết hạn 72h hoặc đang chờ phản hồi).
                        </span>
                      )}
                    </div>
                  </div>
                </div>

                {/* Admin Decision Box */}
                {isPendingAdmin ? (
                  <div className="p-4 border-t border-[#e7e2df] bg-[#faf9f7]/50 space-y-2.5 text-xs">
                    <label className="font-bold text-stone-700 block">
                      Phán quyết & Lý do của Admin (10 – 1000 ký tự) *
                    </label>
                    <textarea
                      rows={2}
                      value={decisionReasons[item.id] ?? ''}
                      onChange={(e) =>
                        setDecisionReasons((prev) => ({ ...prev, [item.id]: e.target.value }))
                      }
                      placeholder="Nhập lý do phê duyệt ngắt kết nối hoặc từ chối (nếu từ chối sẽ kích hoạt cooldown 7 ngày)..."
                      className="w-full rounded-lg border border-[#e7e2df] bg-white px-3 py-2 outline-none focus:border-[#78555e] resize-none"
                    />
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <span className="text-[11px] text-stone-500">
                        Phê duyệt sẽ chuyển không gian Couple sang chế độ lịch sử chỉ đọc ngay lập tức.
                      </span>
                      <div className="flex items-center gap-2">
                        <button
                          type="button"
                          disabled={submittingId === item.id}
                          onClick={() => void handleDecision(item.id, false)}
                          className="inline-flex items-center gap-1.5 rounded-lg border border-rose-300 bg-white hover:bg-rose-50 text-rose-700 px-3.5 py-1.5 font-bold cursor-pointer"
                        >
                          {submittingId === item.id ? (
                            <Loader2 className="w-3.5 h-3.5 animate-spin" />
                          ) : (
                            <XCircle className="w-3.5 h-3.5" />
                          )}
                          Từ chối (Cooldown 7 ngày)
                        </button>
                        <button
                          type="button"
                          disabled={submittingId === item.id}
                          onClick={() => void handleDecision(item.id, true)}
                          className="inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] hover:opacity-95 text-white px-4 py-1.5 font-bold cursor-pointer"
                        >
                          {submittingId === item.id ? (
                            <Loader2 className="w-3.5 h-3.5 animate-spin" />
                          ) : (
                            <ShieldCheck className="w-3.5 h-3.5" />
                          )}
                          Duyệt ngắt kết nối
                        </button>
                      </div>
                    </div>
                  </div>
                ) : (
                  item.adminDecisionReason && (
                    <div className="px-4 py-3 border-t border-[#e7e2df] bg-stone-50 text-xs text-stone-700">
                      <strong>Quyết định của Admin ({item.adminReviewedByName ?? 'Admin'}):</strong>{' '}
                      {item.adminDecisionReason}
                    </div>
                  )
                )}
              </div>
            );
          })}
        </div>
      )}

      {(totalPages > 1 || hasNextPage || pageNumber > 1) && (
        <div className="flex items-center justify-between text-xs text-stone-500">
          <span>
            Trang {pageNumber} / {Math.max(1, totalPages)} ({totalItems} yêu cầu)
          </span>
          <div className="flex gap-2">
            <button
              type="button"
              disabled={pageNumber <= 1 || isLoading}
              onClick={() => void load(pageNumber - 1)}
              className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
            >
              Trang trước
            </button>
            <button
              type="button"
              disabled={!hasNextPage || isLoading}
              onClick={() => void load(pageNumber + 1)}
              className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
            >
              Trang sau
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
