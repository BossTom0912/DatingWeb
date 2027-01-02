import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
  Eye,
  EyeOff,
  Flag,
  Loader2,
  Lock,
  MessageSquarePlus,
  RefreshCw,
  RotateCcw,
  Search,
  ShieldAlert,
  UserCheck,
  X,
} from 'lucide-react';
import { managerApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { realtimeClient } from '../../api/realtimeClient';
import {
  ApiRequestError,
  CurrentUserResponse,
  ManagerReportDetailResponse,
  ManagerReportSummaryResponse,
} from '../../api/types';
import { hasPermission, PERMISSIONS } from '../../utils/permissions';
import { formatUtcDateTime } from '../../utils/dateTime';
import AuthImage from '../AuthImage';

interface ManagerReportsQueueViewProps {
  currentAuthUser: CurrentUserResponse;
  contextKey: string;
  initialSelectedId?: string | null;
}

const STATUS_BADGE: Record<string, string> = {
  Pending: 'bg-amber-50 text-amber-700 border-amber-200',
  Reviewing: 'bg-sky-50 text-sky-700 border-sky-200',
  Resolved: 'bg-emerald-50 text-emerald-700 border-emerald-200',
  Rejected: 'bg-stone-100 text-stone-600 border-stone-200',
};

export default function ManagerReportsQueueView({
  currentAuthUser,
  contextKey,
  initialSelectedId,
}: ManagerReportsQueueViewProps) {
  const [reports, setReports] = useState<ManagerReportSummaryResponse[]>([]);
  const [pageNumber, setPageNumber] = useState(1);
  const [totalItems, setTotalItems] = useState(0);
  const [totalPages, setTotalPages] = useState(0);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(initialSelectedId ?? null);
  const [detail, setDetail] = useState<ManagerReportDetailResponse | null>(null);
  const [statusFilter, setStatusFilter] = useState<string>('');
  const [assignmentFilter, setAssignmentFilter] = useState<'all' | 'mine' | 'unassigned'>('all');
  const [search, setSearch] = useState('');
  const [isLoadingList, setIsLoadingList] = useState(false);
  const [isLoadingDetail, setIsLoadingDetail] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [conflictWarning, setConflictWarning] = useState<string | null>(null);

  // Evidence reveal toggle (blurred by default for moderation safety)
  const [revealMedia, setRevealMedia] = useState(false);

  // Forms
  const [noteInput, setNoteInput] = useState('');
  const [nextStatus, setNextStatus] = useState('Resolved');
  const [resolutionNote, setResolutionNote] = useState('');
  const [moderationReason, setModerationReason] = useState('');
  const [isMutating, setIsMutating] = useState(false);

  const canModerate = hasPermission(currentAuthUser, PERMISSIONS.CanModerateUserContent);

  const loadSeqRef = useRef(0);
  const detailAbortRef = useRef<AbortController | null>(null);
  const listSeqRef = useRef(0);
  const listAbortRef = useRef<AbortController | null>(null);
  const pageNumberRef = useRef(pageNumber);
  pageNumberRef.current = pageNumber;
  const selectedIdRef = useRef(selectedId);
  selectedIdRef.current = selectedId;

  useEffect(() => {
    return () => {
      listAbortRef.current?.abort();
      listSeqRef.current += 1;
      detailAbortRef.current?.abort();
      loadSeqRef.current += 1;
    };
  }, []);

  const loadList = useCallback(
    async (page = pageNumberRef.current) => {
      listAbortRef.current?.abort();
      const controller = new AbortController();
      listAbortRef.current = controller;
      const seq = ++listSeqRef.current;

      setIsLoadingList(true);
      setError(null);
      try {
        let targetPage = page;
        for (let attempt = 0; attempt < 2; attempt += 1) {
          const res = await managerApi.listReports(
            {
              pageNumber: targetPage,
              pageSize: 40,
              status: statusFilter || undefined,
              assignedToMe: assignmentFilter === 'mine' ? true : undefined,
              unassignedOnly: assignmentFilter === 'unassigned' ? true : undefined,
              search: search.trim() || undefined,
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
          setReports(res.items);
          setTotalItems(res.totalItems);
          setPageNumber(res.pageNumber);
          setTotalPages(res.totalPages);
          setHasNextPage(res.hasNextPage);
          if (res.items.length > 0 && !selectedIdRef.current) {
            setSelectedId(res.items[0].id);
          }
          break;
        }
      } catch (err) {
        if (controller.signal.aborted || isAbortError(err) || seq !== listSeqRef.current) return;
        setError(formatApiErrorMessage(err, 'Không thể tải hàng đợi báo cáo.'));
      } finally {
        if (seq === listSeqRef.current) {
          setIsLoadingList(false);
        }
      }
    },
    [statusFilter, assignmentFilter, search],
  );

  const latestLoadListRef = useRef(loadList);
  latestLoadListRef.current = loadList;

  const loadDetail = useCallback(async (id: string, options?: { silent?: boolean }) => {
    detailAbortRef.current?.abort();
    const controller = new AbortController();
    detailAbortRef.current = controller;
    const seq = ++loadSeqRef.current;

    if (!options?.silent) {
      setIsLoadingDetail(true);
      setRevealMedia(false);
      setConflictWarning(null);
    }
    setError(null);
    try {
      const d = await managerApi.getReportDetail(id, controller.signal);
      if (controller.signal.aborted || seq !== loadSeqRef.current || selectedIdRef.current !== id) return;
      setDetail(d);
      if (!options?.silent) {
        setResolutionNote(d.resolutionNote ?? '');
        setNextStatus(d.status === 'Pending' || d.status === 'Reviewing' ? 'Resolved' : d.status);
      }
    } catch (err) {
      if (controller.signal.aborted || isAbortError(err) || seq !== loadSeqRef.current || selectedIdRef.current !== id) return;
      setError(formatApiErrorMessage(err, 'Không thể tải chi tiết báo cáo.'));
    } finally {
      if (seq === loadSeqRef.current) {
        setIsLoadingDetail(false);
      }
    }
  }, []);

  const latestLoadDetailRef = useRef(loadDetail);
  latestLoadDetailRef.current = loadDetail;

  useEffect(() => {
    void latestLoadListRef.current(1);
  }, [statusFilter, assignmentFilter]);

  useEffect(() => {
    if (initialSelectedId) setSelectedId(initialSelectedId);
  }, [initialSelectedId]);

  useEffect(() => {
    if (selectedId) {
      void loadDetail(selectedId);
    } else {
      detailAbortRef.current?.abort();
      loadSeqRef.current += 1;
      setDetail(null);
      setConflictWarning(null);
      setIsLoadingDetail(false);
    }
  }, [selectedId, loadDetail]);

  useEffect(() => {
    return realtimeClient.subscribe((event) => {
      if (event.eventType === 'ReportUpdated') {
        void latestLoadListRef.current(pageNumberRef.current);
        const payload = event.payload as { reportId?: string } | undefined;
        if (selectedIdRef.current && (!payload?.reportId || payload.reportId === selectedIdRef.current)) {
          void latestLoadDetailRef.current(selectedIdRef.current, { silent: true });
        }
      }
    });
  }, []);

  // J/K keyboard triage navigation
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.ctrlKey || e.metaKey || e.altKey) return;
      const tag = (e.target as HTMLElement | null)?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
      if (reports.length === 0) return;
      const idx = reports.findIndex((r) => r.id === selectedId);
      if (e.key === 'j' || e.key === 'J') {
        const next = reports[Math.min(reports.length - 1, idx < 0 ? 0 : idx + 1)];
        if (next) setSelectedId(next.id);
      } else if (e.key === 'k' || e.key === 'K') {
        const prev = reports[Math.max(0, idx <= 0 ? 0 : idx - 1)];
        if (prev) setSelectedId(prev.id);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [reports, selectedId]);

  const handleMutationError = async (err: unknown, fallback: string, targetId: string) => {
    if (err instanceof ApiRequestError && err.status === 409) {
      if (selectedIdRef.current === targetId) {
        setConflictWarning(
          'Báo cáo này vừa được cập nhật ở nơi khác (409 Conflict). Dữ liệu và rowVersion mới nhất đã được tải lại — vui lòng kiểm tra lại trước khi thao tác tiếp.',
        );
        await Promise.all([loadDetail(targetId, { silent: true }), loadList(pageNumberRef.current)]);
      } else {
        await loadList(pageNumberRef.current);
      }
      return;
    }
    if (selectedIdRef.current === targetId) {
      setError(formatApiErrorMessage(err, fallback));
    }
  };

  const handleAssignSelf = async (unassign = false) => {
    if (!detail) return;
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    setConflictWarning(null);
    try {
      const updated = await managerApi.assignReport(targetId, {
        assignedManagerId: unassign ? null : currentAuthUser.id,
        expectedRowVersion: detail.rowVersion,
      });
      if (selectedIdRef.current === targetId) {
        setDetail(updated);
        setNotice(unassign ? 'Đã bỏ nhận xử lý báo cáo.' : 'Đã nhận xử lý báo cáo.');
      }
      void loadList(pageNumberRef.current);
    } catch (err) {
      await handleMutationError(err, 'Không thể phân công báo cáo.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  const handleAddNote = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!detail || !noteInput.trim()) return;
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setConflictWarning(null);
    try {
      const created = await managerApi.addReportNote(targetId, noteInput.trim());
      if (selectedIdRef.current === targetId) {
        setDetail((prev) => (prev && prev.id === targetId ? { ...prev, notes: [...prev.notes, created] } : prev));
        setNoteInput('');
        setNotice('Đã thêm ghi chú nội bộ.');
      }
    } catch (err) {
      await handleMutationError(err, 'Không thể thêm ghi chú nội bộ.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  const handleUpdateStatus = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!detail) return;
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    setConflictWarning(null);
    try {
      const updated = await managerApi.updateReportStatus(targetId, {
        status: nextStatus,
        resolutionNote: resolutionNote.trim() || null,
        expectedRowVersion: detail.rowVersion,
      });
      if (selectedIdRef.current === targetId) {
        setDetail(updated);
        setNotice(`Đã chuyển trạng thái báo cáo sang ${updated.status}.`);
      }
      void loadList(pageNumberRef.current);
    } catch (err) {
      await handleMutationError(err, 'Không thể cập nhật trạng thái báo cáo.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  const handleModerate = async (action: 'Hide' | 'Restore') => {
    if (!detail) return;
    if (moderationReason.trim().length < 5) {
      setError('Vui lòng nhập lý do kiểm duyệt tối thiểu 5 ký tự.');
      return;
    }
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    setConflictWarning(null);
    try {
      const updated = await managerApi.moderateReportTarget(targetId, {
        action,
        reason: moderationReason.trim(),
        expectedRowVersion: detail.rowVersion,
      });
      if (selectedIdRef.current === targetId) {
        setDetail(updated);
        setModerationReason('');
        setNotice(action === 'Hide' ? 'Đã ẩn nội dung vi phạm khỏi giao diện người dùng.' : 'Đã khôi phục nội dung hiển thị.');
      }
      void loadList(pageNumberRef.current);
    } catch (err) {
      await handleMutationError(err, 'Không thể thực thi hành động kiểm duyệt.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  return (
    <div className="space-y-4 h-full flex flex-col">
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
                if (e.key === 'Enter') void loadList(1);
              }}
              placeholder="Tìm mã lý do, email..."
              className="pl-8 pr-3 py-1.5 text-xs rounded-lg border border-[#e7e2df] bg-[#faf9f7] outline-none focus:border-[#78555e] w-52"
            />
          </div>
          <select
            value={statusFilter}
            onChange={(e) => {
              setStatusFilter(e.target.value);
              setPageNumber(1);
              setSelectedId(null);
            }}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="">Tất cả trạng thái</option>
            <option value="Pending">Pending</option>
            <option value="Reviewing">Reviewing</option>
            <option value="Resolved">Resolved</option>
            <option value="Rejected">Rejected</option>
          </select>
          <select
            value={assignmentFilter}
            onChange={(e) => {
              setAssignmentFilter(e.target.value as 'all' | 'mine' | 'unassigned');
              setPageNumber(1);
              setSelectedId(null);
            }}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="all">Tất cả phân công</option>
            <option value="unassigned">Chưa có người nhận</option>
            <option value="mine">Của tôi</option>
          </select>
        </div>

        <div className="flex items-center gap-2 text-[11px] text-stone-400">
          <span className="hidden md:inline font-mono">Phím tắt: J / K chuyển nhanh</span>
          <button
            type="button"
            onClick={() => void loadList(pageNumber)}
            className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoadingList ? 'animate-spin' : ''}`} />
            Tải lại
          </button>
        </div>
      </div>

      {conflictWarning && (
        <div className="flex items-start justify-between gap-2 rounded-xl bg-amber-50 border border-amber-300 px-3.5 py-2.5 text-xs text-amber-900">
          <div className="flex items-start gap-2">
            <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5 text-amber-600" />
            <span>{conflictWarning}</span>
          </div>
          <button
            type="button"
            onClick={() => setConflictWarning(null)}
            className="text-amber-700 hover:text-amber-950 cursor-pointer shrink-0"
          >
            <X className="w-3.5 h-3.5" />
          </button>
        </div>
      )}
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

      {/* Tri-Pane Workbench */}
      <div className="grid grid-cols-1 xl:grid-cols-12 gap-4 flex-1 min-h-[560px]">
        {/* Pane 1: Queue List */}
        <div className="xl:col-span-3 rounded-xl bg-white border border-[#e7e2df] flex flex-col overflow-hidden">
          <div className="px-3.5 py-2.5 border-b border-[#e7e2df] bg-[#faf9f7]/70 text-[11px] font-bold uppercase tracking-wider text-stone-500">
            Hàng đợi ({totalItems})
          </div>
          <div className="flex-1 overflow-y-auto divide-y divide-[#e7e2df]">
            {reports.length === 0 ? (
              <div className="p-8 text-center text-xs text-stone-400">
                <Flag className="w-6 h-6 mx-auto mb-2 opacity-40" />
                Không có báo cáo phù hợp.
              </div>
            ) : (
              reports.map((r) => (
                <button
                  key={r.id}
                  type="button"
                  onClick={() => setSelectedId(r.id)}
                  className={`w-full text-left p-3 transition cursor-pointer ${
                    r.id === selectedId ? 'bg-[#78555e]/8 border-l-3 border-l-[#78555e]' : 'hover:bg-[#faf9f7]'
                  }`}
                >
                  <div className="flex items-center justify-between gap-1.5">
                    <span className="font-mono text-[10px] font-bold bg-stone-100 text-stone-700 px-1.5 py-0.5 rounded">
                      {r.targetType}
                    </span>
                    <span
                      className={`rounded-full border px-2 py-0.5 text-[10px] font-bold ${
                        STATUS_BADGE[r.status] ?? 'bg-stone-100 text-stone-700 border-stone-200'
                      }`}
                    >
                      {r.status}
                    </span>
                  </div>
                  <p className="text-xs font-bold text-stone-900 mt-1.5 truncate">{r.reasonCode}</p>
                  {r.targetSummary && (
                    <p className="text-[11px] text-stone-500 truncate">{r.targetSummary}</p>
                  )}
                  <p className="text-[10px] text-stone-400 mt-1 font-mono">
                    {r.reporterDisplayName} • {formatUtcDateTime(r.createdAt)}
                  </p>
                </button>
              ))
            )}
          </div>
          {(totalPages > 1 || hasNextPage || pageNumber > 1) && (
            <div className="px-3 py-2 border-t border-[#e7e2df] bg-[#faf9f7]/70 flex items-center justify-between gap-2 text-[11px] text-stone-500">
              <span className="tabular-nums">
                Trang {pageNumber}/{Math.max(1, totalPages)} ({totalItems})
              </span>
              <div className="flex gap-1.5">
                <button
                  type="button"
                  disabled={pageNumber <= 1 || isLoadingList}
                  onClick={() => void loadList(pageNumber - 1)}
                  className="rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1 font-semibold disabled:opacity-40 cursor-pointer"
                >
                  Trước
                </button>
                <button
                  type="button"
                  disabled={!hasNextPage || isLoadingList}
                  onClick={() => void loadList(pageNumber + 1)}
                  className="rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1 font-semibold disabled:opacity-40 cursor-pointer"
                >
                  Sau
                </button>
              </div>
            </div>
          )}
        </div>

        {/* Pane 2: Evidence Inspector & Content Moderation */}
        <div className="xl:col-span-5 rounded-xl bg-white border border-[#e7e2df] flex flex-col overflow-hidden">
          <div className="px-4 py-2.5 border-b border-[#e7e2df] bg-[#faf9f7]/70 flex items-center justify-between">
            <span className="text-[11px] font-bold uppercase tracking-wider text-stone-500">
              Bằng chứng nội dung bị báo cáo
            </span>
            {detail && (
              <span className="font-mono text-[10px] text-stone-400">ID: {detail.id.slice(0, 8)}</span>
            )}
          </div>

          {isLoadingDetail ? (
            <div className="flex-1 flex items-center justify-center p-10 text-xs text-stone-400">
              <Loader2 className="w-5 h-5 animate-spin mr-2 text-[#78555e]" />
              Đang tải bằng chứng...
            </div>
          ) : !detail ? (
            <div className="flex-1 flex items-center justify-center p-10 text-xs text-stone-400">
              Chọn một báo cáo ở cột trái để kiểm duyệt.
            </div>
          ) : (
            <div className="flex-1 overflow-y-auto p-4 space-y-4">
              {/* Report metadata */}
              <div className="rounded-xl bg-[#faf9f7] border border-[#e7e2df] p-3.5 space-y-1.5 text-xs">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-stone-900">Lý do: {detail.reasonCode}</span>
                  <span className="font-mono text-[10px] text-stone-500">{formatUtcDateTime(detail.createdAt)}</span>
                </div>
                <p className="text-stone-600">
                  Người gửi: <strong>{detail.reporterDisplayName}</strong> ({detail.reporterEmail})
                </p>
                {detail.description && (
                  <p className="text-stone-700 bg-white border border-[#e7e2df] rounded-lg p-2.5 mt-1">
                    {detail.description}
                  </p>
                )}
              </div>

              {/* Target Evidence */}
              <div className="rounded-xl border border-[#e7e2df] p-4 space-y-3">
                <div className="flex items-center justify-between gap-2">
                  <div>
                    <p className="text-xs font-bold text-stone-900">
                      {detail.evidence.title ?? 'Không có tiêu đề'}
                    </p>
                    <p className="text-[11px] text-stone-500">
                      Loại: <span className="font-mono">{detail.evidence.targetType}</span>
                      {detail.evidence.authorDisplayName && ` • Tác giả: ${detail.evidence.authorDisplayName}`}
                    </p>
                  </div>
                  <span
                    className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                      detail.evidence.targetIsDeleted
                        ? 'bg-stone-200 text-stone-700'
                        : detail.evidence.moderationStatus === 'Hidden'
                          ? 'bg-rose-100 text-rose-700'
                          : 'bg-emerald-50 text-emerald-700'
                    }`}
                  >
                    {detail.evidence.targetIsDeleted
                      ? 'Đã xóa bởi user'
                      : detail.evidence.moderationStatus ?? 'Active'}
                  </span>
                </div>

                {detail.evidence.body && (
                  <div className="rounded-lg bg-stone-50 border border-stone-200/80 p-3 text-xs text-stone-800 whitespace-pre-wrap leading-relaxed">
                    {detail.evidence.body}
                  </div>
                )}

                {/* Blurred Evidence Media with Reveal Toggle */}
                {detail.evidence.images.length > 0 && (
                  <div className="space-y-2">
                    <div className="flex items-center justify-between">
                      <span className="text-[11px] font-bold text-stone-600">
                        Hình ảnh bằng chứng ({detail.evidence.images.length})
                      </span>
                      <button
                        type="button"
                        onClick={() => setRevealMedia((v) => !v)}
                        className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1 text-[11px] font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
                      >
                        {revealMedia ? <EyeOff className="w-3.5 h-3.5" /> : <Eye className="w-3.5 h-3.5" />}
                        {revealMedia ? 'Làm mờ ảnh' : 'Hiện rõ ảnh kiểm duyệt'}
                      </button>
                    </div>
                    <div className="grid grid-cols-2 gap-2">
                      {detail.evidence.images.map((img) => (
                        <div
                          key={img.fileId}
                          className="relative rounded-lg overflow-hidden border border-[#e7e2df] bg-stone-100"
                        >
                          <AuthImage
                            src={img.contentUrl}
                            alt={img.caption ?? 'Evidence'}
                            contextKey={contextKey}
                            className={`w-full h-36 object-cover transition duration-200 ${
                              revealMedia ? '' : 'blur-xl scale-105'
                            }`}
                          />
                          {!revealMedia && (
                            <div className="absolute inset-0 flex items-center justify-center bg-black/20 text-[10px] font-bold text-white">
                              Nội dung nhạy cảm (Đang làm mờ)
                            </div>
                          )}
                        </div>
                      ))}
                    </div>
                  </div>
                )}

                {/* Moderation Action (Hide / Restore) */}
                {canModerate &&
                  (detail.targetType === 'Memory' || detail.targetType === 'Diary') &&
                  !detail.evidence.targetIsDeleted && (
                    <div className="pt-3 border-t border-[#e7e2df] space-y-2">
                      <p className="text-[11px] font-bold text-stone-700 flex items-center gap-1.5">
                        <ShieldAlert className="w-3.5 h-3.5 text-rose-600" />
                        Hành động kiểm duyệt nội dung
                      </p>
                      <input
                        type="text"
                        value={moderationReason}
                        onChange={(e) => setModerationReason(e.target.value)}
                        placeholder="Lý do ẩn / khôi phục (tối thiểu 5 ký tự)..."
                        className="w-full rounded-lg border border-[#e7e2df] px-3 py-1.5 text-xs outline-none focus:border-[#78555e]"
                      />
                      <div className="flex items-center gap-2">
                        {detail.evidence.moderationStatus !== 'Hidden' ? (
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => void handleModerate('Hide')}
                            className="inline-flex items-center gap-1.5 rounded-lg bg-rose-600 hover:bg-rose-700 disabled:opacity-50 text-white px-3 py-1.5 text-xs font-bold cursor-pointer"
                          >
                            <EyeOff className="w-3.5 h-3.5" /> Ẩn nội dung này
                          </button>
                        ) : (
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => void handleModerate('Restore')}
                            className="inline-flex items-center gap-1.5 rounded-lg bg-emerald-600 hover:bg-emerald-700 disabled:opacity-50 text-white px-3 py-1.5 text-xs font-bold cursor-pointer"
                          >
                            <RotateCcw className="w-3.5 h-3.5" /> Khôi phục hiển thị
                          </button>
                        )}
                      </div>
                    </div>
                  )}
              </div>
            </div>
          )}
        </div>

        {/* Pane 3: Workflow Decision + Internal Notes */}
        <div className="xl:col-span-4 rounded-xl bg-white border border-[#e7e2df] flex flex-col overflow-hidden">
          <div className="px-4 py-2.5 border-b border-[#e7e2df] bg-[#faf9f7]/70 text-[11px] font-bold uppercase tracking-wider text-stone-500">
            Xử lý & Ghi chú nội bộ
          </div>

          {!detail ? (
            <div className="flex-1 flex items-center justify-center p-8 text-xs text-stone-400">
              Chưa chọn báo cáo.
            </div>
          ) : (
            <div className="flex-1 overflow-y-auto p-4 space-y-5">
              {/* Assignment */}
              <div className="flex items-center justify-between gap-2 rounded-xl bg-[#faf9f7] border border-[#e7e2df] p-3">
                <div className="text-xs">
                  <p className="text-stone-500 text-[10px] uppercase font-bold">Người phụ trách</p>
                  <p className="font-bold text-stone-900 mt-0.5">{detail.assignedManagerName ?? 'Chưa có'}</p>
                </div>
                {detail.assignedManagerId === currentAuthUser.id ? (
                  <button
                    type="button"
                    disabled={isMutating}
                    onClick={() => void handleAssignSelf(true)}
                    className="rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 text-[11px] font-semibold text-stone-600 hover:text-rose-700 cursor-pointer"
                  >
                    Bỏ nhận
                  </button>
                ) : (
                  <button
                    type="button"
                    disabled={isMutating}
                    onClick={() => void handleAssignSelf(false)}
                    className="inline-flex items-center gap-1 rounded-lg bg-[#78555e] text-white px-3 py-1.5 text-[11px] font-bold hover:opacity-95 cursor-pointer"
                  >
                    <UserCheck className="w-3.5 h-3.5" /> Nhận xử lý
                  </button>
                )}
              </div>

              {/* Status Decision */}
              <form onSubmit={(e) => void handleUpdateStatus(e)} className="space-y-2.5">
                <label className="text-[11px] font-bold uppercase tracking-wider text-stone-500">
                  Cập nhật kết quả báo cáo
                </label>
                <select
                  value={nextStatus}
                  onChange={(e) => setNextStatus(e.target.value)}
                  className="w-full rounded-lg border border-[#e7e2df] bg-white px-3 py-2 text-xs font-semibold outline-none"
                >
                  <option value="Reviewing">Reviewing (Đang xem xét)</option>
                  <option value="Resolved">Resolved (Đã xử lý — Gửi thông báo user)</option>
                  <option value="Rejected">Rejected (Từ chối — Gửi thông báo user)</option>
                </select>
                <textarea
                  rows={2}
                  maxLength={1000}
                  value={resolutionNote}
                  onChange={(e) => setResolutionNote(e.target.value)}
                  placeholder="Ghi chú kết quả (hiển thị cho người gửi báo cáo khi Resolved/Rejected)..."
                  className="w-full rounded-lg border border-[#e7e2df] px-3 py-2 text-xs outline-none focus:border-[#78555e] resize-none"
                />
                <button
                  type="submit"
                  disabled={isMutating}
                  className="w-full rounded-lg bg-[#78555e] hover:opacity-95 disabled:opacity-50 text-white py-2 text-xs font-bold cursor-pointer"
                >
                  Lưu trạng thái báo cáo
                </button>
              </form>

              {/* Internal Notes (strictly staff-only) */}
              <div className="pt-4 border-t border-[#e7e2df] space-y-3">
                <div className="flex items-center justify-between">
                  <span className="text-[11px] font-bold uppercase tracking-wider text-amber-800 flex items-center gap-1">
                    <Lock className="w-3 h-3" /> Ghi chú nội bộ ({detail.notes.length})
                  </span>
                  <span className="rounded bg-amber-100 text-amber-800 px-1.5 py-0.5 text-[9px] font-bold">
                    KHÔNG HIỂN THỊ CHO USER
                  </span>
                </div>

                <div className="space-y-2 max-h-48 overflow-y-auto">
                  {detail.notes.length === 0 ? (
                    <p className="text-[11px] text-stone-400 italic">Chưa có ghi chú nội bộ nào.</p>
                  ) : (
                    detail.notes.map((n) => (
                      <div key={n.id} className="rounded-lg bg-amber-50/70 border border-amber-200/80 p-2.5 text-xs">
                        <div className="flex items-center justify-between text-[10px] text-amber-900/75 font-semibold">
                          <span>{n.managerDisplayName}</span>
                          <span className="font-mono">{formatUtcDateTime(n.createdAt)}</span>
                        </div>
                        <p className="text-stone-800 mt-1 whitespace-pre-wrap">{n.note}</p>
                      </div>
                    ))
                  )}
                </div>

                <form onSubmit={(e) => void handleAddNote(e)} className="flex gap-1.5">
                  <input
                    type="text"
                    maxLength={1000}
                    value={noteInput}
                    onChange={(e) => setNoteInput(e.target.value)}
                    placeholder="Viết ghi chú nội bộ cho team..."
                    className="flex-1 rounded-lg border border-amber-300/80 bg-amber-50/30 px-2.5 py-1.5 text-xs outline-none focus:border-amber-500"
                  />
                  <button
                    type="submit"
                    disabled={isMutating || !noteInput.trim()}
                    className="inline-flex items-center gap-1 rounded-lg bg-amber-600 hover:bg-amber-700 disabled:opacity-50 text-white px-3 py-1.5 text-xs font-bold cursor-pointer"
                  >
                    <MessageSquarePlus className="w-3.5 h-3.5" />
                  </button>
                </form>
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
