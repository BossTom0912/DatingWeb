import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
  ImagePlus,
  LifeBuoy,
  Loader2,
  Lock,
  RefreshCw,
  Search,
  Send,
  UserCheck,
  X,
} from 'lucide-react';
import { filesApi, managerApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { realtimeClient } from '../../api/realtimeClient';
import {
  ApiRequestError,
  CurrentUserResponse,
  SupportTicketDetailResponse,
  SupportTicketSummaryResponse,
} from '../../api/types';
import { formatUtcDateTime } from '../../utils/dateTime';
import AuthImage from '../AuthImage';

interface ManagerSupportTicketsViewProps {
  currentAuthUser: CurrentUserResponse;
  contextKey: string;
  initialSelectedId?: string | null;
}

export default function ManagerSupportTicketsView({
  currentAuthUser,
  contextKey,
  initialSelectedId,
}: ManagerSupportTicketsViewProps) {
  const [tickets, setTickets] = useState<SupportTicketSummaryResponse[]>([]);
  const [pageNumber, setPageNumber] = useState(1);
  const [totalItems, setTotalItems] = useState(0);
  const [totalPages, setTotalPages] = useState(0);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(initialSelectedId ?? null);
  const [detail, setDetail] = useState<SupportTicketDetailResponse | null>(null);
  const [statusFilter, setStatusFilter] = useState('');
  const [priorityFilter, setPriorityFilter] = useState('');
  const [assignmentFilter, setAssignmentFilter] = useState<'all' | 'mine' | 'unassigned'>('all');
  const [search, setSearch] = useState('');

  const [isLoadingList, setIsLoadingList] = useState(false);
  const [isLoadingDetail, setIsLoadingDetail] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [conflictWarning, setConflictWarning] = useState<string | null>(null);

  const [replyText, setReplyText] = useState('');
  const [attId, setAttId] = useState<string | null>(null);
  const [attName, setAttName] = useState<string | null>(null);
  const [isUploading, setIsUploading] = useState(false);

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
          const res = await managerApi.listSupportTickets(
            {
              pageNumber: targetPage,
              pageSize: 40,
              status: statusFilter || undefined,
              priority: priorityFilter || undefined,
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
          setTickets(res.items);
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
        setError(formatApiErrorMessage(err, 'Không thể tải danh sách support tickets.'));
      } finally {
        if (seq === listSeqRef.current) {
          setIsLoadingList(false);
        }
      }
    },
    [statusFilter, priorityFilter, assignmentFilter, search],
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
      setConflictWarning(null);
    }
    setError(null);
    try {
      const d = await managerApi.getSupportTicketDetail(id, controller.signal);
      if (controller.signal.aborted || seq !== loadSeqRef.current || selectedIdRef.current !== id) return;
      setDetail(d);
    } catch (err) {
      if (controller.signal.aborted || isAbortError(err) || seq !== loadSeqRef.current || selectedIdRef.current !== id) return;
      setError(formatApiErrorMessage(err, 'Không thể tải hội thoại ticket.'));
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
  }, [statusFilter, priorityFilter, assignmentFilter]);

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
      if (event.eventType === 'SupportTicketUpdated') {
        void latestLoadListRef.current(pageNumberRef.current);
        const payload = event.payload as { ticketId?: string } | undefined;
        if (selectedIdRef.current && (!payload?.ticketId || payload.ticketId === selectedIdRef.current)) {
          void latestLoadDetailRef.current(selectedIdRef.current, { silent: true });
        }
      }
    });
  }, []);

  const handleSelectTicket = (nextId: string) => {
    if (nextId === selectedId) return;
    if (replyText.trim() && !window.confirm('Bạn đang có nội dung trả lời chưa gửi. Bỏ nháp và chuyển ticket?')) {
      return;
    }
    setReplyText('');
    setAttId(null);
    setAttName(null);
    setNotice(null);
    setConflictWarning(null);
    setSelectedId(nextId);
  };

  const handleMutationError = async (err: unknown, fallback: string, targetId: string) => {
    if (err instanceof ApiRequestError && err.status === 409) {
      if (selectedIdRef.current === targetId) {
        setConflictWarning(
          'Ticket này vừa được cập nhật ở nơi khác (409 Conflict). Dữ liệu và rowVersion mới nhất đã được tải lại — vui lòng kiểm tra lại trước khi thao tác tiếp.',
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

  const handleAssign = async (unassign = false) => {
    if (!detail) return;
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    setConflictWarning(null);
    try {
      const updated = await managerApi.assignSupportTicket(targetId, {
        assignedManagerId: unassign ? null : currentAuthUser.id,
        expectedRowVersion: detail.rowVersion,
      });
      if (selectedIdRef.current === targetId) {
        setDetail(updated);
        setNotice(unassign ? 'Đã bỏ nhận ticket.' : 'Đã nhận xử lý ticket.');
      }
      void loadList(pageNumberRef.current);
    } catch (err) {
      await handleMutationError(err, 'Không thể phân công ticket.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  const handleUpdateTicket = async (patch: { status?: string; priority?: string }) => {
    if (!detail) return;
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setNotice(null);
    setConflictWarning(null);
    try {
      const updated = await managerApi.updateSupportTicket(targetId, {
        ...patch,
        expectedRowVersion: detail.rowVersion,
      });
      if (selectedIdRef.current === targetId) {
        setDetail(updated);
        setNotice('Đã cập nhật thông tin ticket.');
      }
      void loadList(pageNumberRef.current);
    } catch (err) {
      await handleMutationError(err, 'Không thể cập nhật ticket.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  const handleReply = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!detail || !replyText.trim()) return;
    const targetId = detail.id;
    setIsMutating(true);
    setError(null);
    setConflictWarning(null);
    try {
      await managerApi.replySupportTicket(targetId, {
        message: replyText.trim(),
        attachmentFileId: attId,
      });
      if (selectedIdRef.current === targetId) {
        setReplyText('');
        setAttId(null);
        setAttName(null);
        setNotice('Đã gửi phản hồi cho người dùng.');
        await Promise.all([loadDetail(targetId, { silent: true }), loadList(pageNumberRef.current)]);
      } else {
        await loadList(pageNumberRef.current);
      }
    } catch (err) {
      await handleMutationError(err, 'Không thể gửi phản hồi.', targetId);
    } finally {
      setIsMutating(false);
    }
  };

  return (
    <div className="space-y-4 h-full flex flex-col">
      {/* Filters */}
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
              placeholder="Tìm tiêu đề, email..."
              className="pl-8 pr-3 py-1.5 text-xs rounded-lg border border-[#e7e2df] bg-[#faf9f7] outline-none focus:border-[#78555e] w-52"
            />
          </div>
          <select
            value={statusFilter}
            onChange={(e) => {
              setStatusFilter(e.target.value);
              setPageNumber(1);
              if (!replyText.trim()) {
                setSelectedId(null);
              } else {
                detailAbortRef.current?.abort();
                loadSeqRef.current += 1;
              }
            }}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="">Tất cả trạng thái</option>
            <option value="Open">Open</option>
            <option value="InProgress">InProgress</option>
            <option value="Resolved">Resolved</option>
            <option value="Closed">Closed</option>
          </select>
          <select
            value={priorityFilter}
            onChange={(e) => {
              setPriorityFilter(e.target.value);
              setPageNumber(1);
              if (!replyText.trim()) {
                setSelectedId(null);
              } else {
                detailAbortRef.current?.abort();
                loadSeqRef.current += 1;
              }
            }}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="">Tất cả ưu tiên</option>
            <option value="High">High</option>
            <option value="Normal">Normal</option>
            <option value="Low">Low</option>
          </select>
          <select
            value={assignmentFilter}
            onChange={(e) => {
              setAssignmentFilter(e.target.value as 'all' | 'mine' | 'unassigned');
              setPageNumber(1);
              if (!replyText.trim()) {
                setSelectedId(null);
              } else {
                detailAbortRef.current?.abort();
                loadSeqRef.current += 1;
              }
            }}
            className="text-xs rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1.5 outline-none"
          >
            <option value="all">Tất cả phân công</option>
            <option value="unassigned">Chưa phân công</option>
            <option value="mine">Của tôi</option>
          </select>
        </div>

        <button
          type="button"
          onClick={() => void loadList(pageNumber)}
          className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoadingList ? 'animate-spin' : ''}`} />
          Tải lại
        </button>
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

      {/* Master-Detail */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-4 flex-1 min-h-[560px]">
        <div className="lg:col-span-4 rounded-xl bg-white border border-[#e7e2df] flex flex-col overflow-hidden">
          <div className="px-3.5 py-2.5 border-b border-[#e7e2df] bg-[#faf9f7]/70 text-[11px] font-bold uppercase tracking-wider text-stone-500">
            Hộp thư hỗ trợ ({totalItems})
          </div>
          <div className="flex-1 overflow-y-auto divide-y divide-[#e7e2df]">
            {tickets.length === 0 ? (
              <div className="p-8 text-center text-xs text-stone-400">
                <LifeBuoy className="w-6 h-6 mx-auto mb-2 opacity-40" />
                Không có ticket phù hợp.
              </div>
            ) : (
              tickets.map((t) => (
                <button
                  key={t.id}
                  type="button"
                  onClick={() => handleSelectTicket(t.id)}
                  className={`w-full text-left p-3.5 transition cursor-pointer ${
                    t.id === selectedId ? 'bg-[#78555e]/8 border-l-3 border-l-[#78555e]' : 'hover:bg-[#faf9f7]'
                  }`}
                >
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-xs font-bold text-stone-900 truncate">{t.subject}</span>
                    <span
                      className={`shrink-0 rounded px-1.5 py-0.5 text-[10px] font-bold ${
                        t.priority === 'High'
                          ? 'bg-rose-100 text-rose-700'
                          : t.priority === 'Normal'
                            ? 'bg-sky-50 text-sky-700'
                            : 'bg-stone-100 text-stone-600'
                      }`}
                    >
                      {t.priority}
                    </span>
                  </div>
                  <p className="text-[11px] text-stone-500 truncate mt-1">
                    {t.userDisplayName} • {t.userEmail}
                  </p>
                  <div className="mt-1.5 flex items-center justify-between text-[10px] text-stone-400">
                    <span className="font-semibold text-stone-600">
                      {t.status} • {t.assignedManagerName ?? 'Chưa nhận'}
                    </span>
                    <span className="font-mono">{formatUtcDateTime(t.lastRepliedAt ?? t.createdAt)}</span>
                  </div>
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

        <div className="lg:col-span-8 rounded-xl bg-white border border-[#e7e2df] flex flex-col overflow-hidden">
          {isLoadingDetail ? (
            <div className="flex-1 flex items-center justify-center p-10 text-xs text-stone-400">
              <Loader2 className="w-5 h-5 animate-spin mr-2 text-[#78555e]" />
              Đang tải hội thoại...
            </div>
          ) : !detail ? (
            <div className="flex-1 flex items-center justify-center p-10 text-xs text-stone-400">
              Chọn một ticket ở cột trái để hỗ trợ.
            </div>
          ) : (
            <>
              {/* Detail Header & Quick Controls */}
              <div className="p-4 border-b border-[#e7e2df] bg-[#faf9f7]/60 flex flex-wrap items-center justify-between gap-3">
                <div className="min-w-0">
                  <h3 className="text-sm font-bold text-stone-900 truncate">{detail.subject}</h3>
                  <p className="text-[11px] text-stone-500 mt-0.5">
                    {detail.userDisplayName} ({detail.userEmail}) •{' '}
                    <span className="font-mono">{detail.id.slice(0, 8)}</span>
                  </p>
                </div>

                <div className="flex flex-wrap items-center gap-2">
                  <select
                    disabled={isMutating || detail.status === 'Closed'}
                    value={detail.priority}
                    onChange={(e) => void handleUpdateTicket({ priority: e.target.value })}
                    className="rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1 text-xs font-semibold outline-none disabled:opacity-50"
                  >
                    <option value="Low">Low</option>
                    <option value="Normal">Normal</option>
                    <option value="High">High</option>
                  </select>

                  <select
                    disabled={isMutating || detail.status === 'Closed'}
                    value={detail.status}
                    onChange={(e) => void handleUpdateTicket({ status: e.target.value })}
                    className="rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1 text-xs font-semibold outline-none disabled:opacity-50"
                  >
                    <option value="Open">Open</option>
                    <option value="InProgress">InProgress</option>
                    <option value="Resolved">Resolved</option>
                    <option value="Closed">Closed</option>
                  </select>

                  {detail.assignedManagerId === currentAuthUser.id ? (
                    <button
                      type="button"
                      disabled={isMutating}
                      onClick={() => void handleAssign(true)}
                      className="rounded-lg border border-[#e7e2df] bg-white px-2.5 py-1 text-xs font-semibold text-stone-600 cursor-pointer"
                    >
                      Bỏ nhận
                    </button>
                  ) : (
                    <button
                      type="button"
                      disabled={isMutating}
                      onClick={() => void handleAssign(false)}
                      className="inline-flex items-center gap-1 rounded-lg bg-[#78555e] text-white px-2.5 py-1 text-xs font-bold cursor-pointer"
                    >
                      <UserCheck className="w-3.5 h-3.5" /> Nhận xử lý
                    </button>
                  )}
                </div>
              </div>

              {/* Conversation Thread */}
              <div className="flex-1 overflow-y-auto p-4 space-y-3 max-h-[420px]">
                {detail.messages.map((m) => (
                  <div key={m.id} className={`flex flex-col ${m.isStaff ? 'items-end' : 'items-start'}`}>
                    <div
                      className={`max-w-[82%] rounded-xl px-3.5 py-2.5 text-xs space-y-1.5 ${
                        m.isStaff
                          ? 'bg-[#78555e] text-white'
                          : 'bg-[#faf9f7] text-stone-900 border border-[#e7e2df]'
                      }`}
                    >
                      <div className="flex items-center justify-between gap-4 text-[10px] opacity-80">
                        <span className="font-bold">
                          {m.senderDisplayName} {m.isStaff ? '• Staff' : '• User'}
                        </span>
                        <span className="font-mono">{formatUtcDateTime(m.createdAt)}</span>
                      </div>
                      <p className="whitespace-pre-wrap leading-relaxed">{m.message}</p>
                      {m.attachmentUrl && (
                        <AuthImage
                          src={m.attachmentUrl}
                          alt="Đính kèm"
                          contextKey={contextKey}
                          className="max-h-48 rounded-lg border border-black/10 object-contain bg-black/5"
                        />
                      )}
                    </div>
                  </div>
                ))}
              </div>

              {/* Reply composer */}
              {detail.status === 'Closed' ? (
                <div className="px-4 py-3 border-t border-[#e7e2df] bg-stone-50 flex items-center gap-2 text-xs text-stone-600">
                  <Lock className="w-4 h-4 shrink-0" />
                  <span>Ticket đã đóng vĩnh viễn. Không thể gửi thêm tin nhắn.</span>
                </div>
              ) : (
                <form onSubmit={(e) => void handleReply(e)} className="p-3.5 border-t border-[#e7e2df] space-y-2">
                  {attName && (
                    <div className="inline-flex items-center gap-2 rounded-lg bg-stone-100 px-2.5 py-1 text-[11px] font-semibold text-stone-700">
                      <span>Ảnh: {attName}</span>
                      <button
                        type="button"
                        onClick={() => {
                          setAttId(null);
                          setAttName(null);
                        }}
                        className="cursor-pointer"
                      >
                        <X className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  )}
                  <div className="flex items-end gap-2">
                    <label className="shrink-0 p-2 rounded-lg border border-[#e7e2df] text-stone-600 hover:bg-stone-50 cursor-pointer">
                      {isUploading ? <Loader2 className="w-4 h-4 animate-spin" /> : <ImagePlus className="w-4 h-4" />}
                      <input
                        type="file"
                        accept="image/jpeg,image/png,image/webp"
                        className="hidden"
                        onChange={async (e) => {
                          const f = e.target.files?.[0];
                          e.target.value = '';
                          if (!f) return;
                          setIsUploading(true);
                          try {
                            const up = await filesApi.upload(f, 'SupportAttachment');
                            setAttId(up.id);
                            setAttName(up.originalFileName);
                          } catch (err) {
                            setError(formatApiErrorMessage(err, 'Không thể tải ảnh đính kèm.'));
                          } finally {
                            setIsUploading(false);
                          }
                        }}
                      />
                    </label>
                    <textarea
                      rows={2}
                      maxLength={3000}
                      value={replyText}
                      onChange={(e) => setReplyText(e.target.value)}
                      placeholder="Nhập phản hồi gửi tới người dùng..."
                      className="flex-1 rounded-lg border border-[#e7e2df] bg-[#faf9f7] px-3 py-2 text-xs outline-none focus:border-[#78555e] resize-none"
                    />
                    <button
                      type="submit"
                      disabled={isMutating || !replyText.trim()}
                      className="shrink-0 inline-flex items-center gap-1.5 rounded-lg bg-[#78555e] hover:opacity-95 disabled:opacity-50 text-white px-4 py-2 text-xs font-bold cursor-pointer"
                    >
                      <Send className="w-3.5 h-3.5" /> Gửi
                    </button>
                  </div>
                </form>
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
}
