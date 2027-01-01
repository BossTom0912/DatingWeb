import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  CheckCircle2,
  Flag,
  ImagePlus,
  LifeBuoy,
  Loader2,
  Lock,
  MessageSquare,
  Plus,
  RefreshCw,
  Send,
  X,
} from 'lucide-react';
import { filesApi, reportsApi, supportTicketsApi } from '../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../api/adapters';
import { realtimeClient } from '../api/realtimeClient';
import {
  SupportTicketDetailResponse,
  SupportTicketPriority,
  SupportTicketSummaryResponse,
  UserReportSummaryResponse,
} from '../api/types';
import { formatUtcDateTime } from '../utils/dateTime';
import AuthImage from './AuthImage';

interface SupportCenterScreenProps {
  isDemoMode: boolean;
  contextKey: string;
}

const TICKET_STATUS_BADGES: Record<string, { label: string; cls: string }> = {
  Open: { label: 'Đang mở', cls: 'bg-amber-50 text-amber-700 border-amber-200' },
  InProgress: { label: 'Đang xử lý', cls: 'bg-sky-50 text-sky-700 border-sky-200' },
  Resolved: { label: 'Đã giải quyết', cls: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  Closed: { label: 'Đã đóng', cls: 'bg-stone-100 text-stone-600 border-stone-200' },
};

const PRIORITY_BADGES: Record<string, { label: string; cls: string }> = {
  Low: { label: 'Thấp', cls: 'bg-stone-100 text-stone-600' },
  Normal: { label: 'Bình thường', cls: 'bg-sky-50 text-sky-700' },
  High: { label: 'Cao', cls: 'bg-rose-50 text-rose-700' },
};

const REPORT_STATUS_BADGES: Record<string, { label: string; cls: string }> = {
  Pending: { label: 'Chờ duyệt', cls: 'bg-amber-50 text-amber-700 border-amber-200' },
  Reviewing: { label: 'Đang xem xét', cls: 'bg-sky-50 text-sky-700 border-sky-200' },
  Resolved: { label: 'Đã xử lý', cls: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  Rejected: { label: 'Từ chối', cls: 'bg-stone-100 text-stone-600 border-stone-200' },
};

export default function SupportCenterScreen({ isDemoMode, contextKey }: SupportCenterScreenProps) {
  const [section, setSection] = useState<'tickets' | 'reports'>('tickets');

  // Tickets state
  const [tickets, setTickets] = useState<SupportTicketSummaryResponse[]>([]);
  const [ticketPage, setTicketPage] = useState(1);
  const [ticketTotalPages, setTicketTotalPages] = useState(1);
  const [ticketTotalItems, setTicketTotalItems] = useState(0);
  const [ticketHasNextPage, setTicketHasNextPage] = useState(false);
  const [ticketHasPreviousPage, setTicketHasPreviousPage] = useState(false);
  const [selectedTicketId, setSelectedTicketId] = useState<string | null>(null);
  const [ticketDetail, setTicketDetail] = useState<SupportTicketDetailResponse | null>(null);
  const [isLoadingTickets, setIsLoadingTickets] = useState(false);
  const [isLoadingDetail, setIsLoadingDetail] = useState(false);
  const [ticketError, setTicketError] = useState<string | null>(null);

  // Create ticket modal
  const [showCreateModal, setShowCreateModal] = useState(false);
  const [newSubject, setNewSubject] = useState('');
  const [newMessage, setNewMessage] = useState('');
  const [newPriority, setNewPriority] = useState<SupportTicketPriority>('Normal');
  const [newAttachmentId, setNewAttachmentId] = useState<string | null>(null);
  const [newAttachmentName, setNewAttachmentName] = useState<string | null>(null);
  const [isUploadingAtt, setIsUploadingAtt] = useState(false);
  const [isCreating, setIsCreating] = useState(false);

  // Reply state
  const [replyText, setReplyText] = useState('');
  const [replyAttId, setReplyAttId] = useState<string | null>(null);
  const [replyAttName, setReplyAttName] = useState<string | null>(null);
  const [isReplying, setIsReplying] = useState(false);
  const [isClosing, setIsClosing] = useState(false);

  // Reports state
  const [reports, setReports] = useState<UserReportSummaryResponse[]>([]);
  const [reportPage, setReportPage] = useState(1);
  const [reportTotalPages, setReportTotalPages] = useState(1);
  const [reportTotalItems, setReportTotalItems] = useState(0);
  const [reportHasNextPage, setReportHasNextPage] = useState(false);
  const [reportHasPreviousPage, setReportHasPreviousPage] = useState(false);
  const [isLoadingReports, setIsLoadingReports] = useState(false);
  const [reportsError, setReportsError] = useState<string | null>(null);

  const selectedTicketIdRef = useRef(selectedTicketId);
  selectedTicketIdRef.current = selectedTicketId;
  const ticketPageRef = useRef(ticketPage);
  ticketPageRef.current = ticketPage;
  const reportPageRef = useRef(reportPage);
  reportPageRef.current = reportPage;

  const ticketsLoadSeqRef = useRef(0);
  const ticketsAbortRef = useRef<AbortController | null>(null);
  const detailLoadSeqRef = useRef(0);
  const detailAbortRef = useRef<AbortController | null>(null);
  const reportsLoadSeqRef = useRef(0);
  const reportsAbortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    return () => {
      ticketsAbortRef.current?.abort();
      detailAbortRef.current?.abort();
      reportsAbortRef.current?.abort();
    };
  }, []);

  const loadTickets = useCallback(
    async (page = ticketPageRef.current) => {
      if (isDemoMode) return;
      ticketsAbortRef.current?.abort();
      const controller = new AbortController();
      ticketsAbortRef.current = controller;
      const seq = ++ticketsLoadSeqRef.current;
      setIsLoadingTickets(true);
      setTicketError(null);
      try {
        let targetPage = page;
        for (let attempt = 0; attempt < 2; attempt += 1) {
          const result = await supportTicketsApi.listMy(
            { pageNumber: targetPage, pageSize: 30 },
            controller.signal,
          );
          if (controller.signal.aborted || seq !== ticketsLoadSeqRef.current) return;
          if (attempt === 0 && result.items.length === 0 && result.pageNumber > 1 && result.totalPages > 0) {
            const fallbackPage = Math.max(1, Math.min(targetPage, result.totalPages));
            if (fallbackPage < targetPage) {
              targetPage = fallbackPage;
              continue;
            }
          }
          setTickets(result.items);
          setTicketPage(result.pageNumber);
          setTicketTotalPages(Math.max(1, result.totalPages));
          setTicketTotalItems(result.totalItems);
          setTicketHasNextPage(result.hasNextPage);
          setTicketHasPreviousPage(result.hasPreviousPage);
          setSelectedTicketId((prev) => prev ?? (result.items[0]?.id ?? null));
          break;
        }
      } catch (err) {
        if (controller.signal.aborted || isAbortError(err) || seq !== ticketsLoadSeqRef.current) return;
        setTicketError(formatApiErrorMessage(err, 'Không thể tải danh sách yêu cầu hỗ trợ.'));
      } finally {
        if (seq === ticketsLoadSeqRef.current) {
          setIsLoadingTickets(false);
        }
      }
    },
    [isDemoMode],
  );

  const loadTicketDetail = useCallback(
    async (id: string) => {
      if (isDemoMode) return;
      detailAbortRef.current?.abort();
      const controller = new AbortController();
      detailAbortRef.current = controller;
      const seq = ++detailLoadSeqRef.current;
      setIsLoadingDetail(true);
      setTicketError(null);
      try {
        const detail = await supportTicketsApi.getMyById(id, controller.signal);
        if (controller.signal.aborted || seq !== detailLoadSeqRef.current) return;
        setTicketDetail(detail);
      } catch (err) {
        if (controller.signal.aborted || isAbortError(err) || seq !== detailLoadSeqRef.current) return;
        setTicketError(formatApiErrorMessage(err, 'Không thể tải chi tiết yêu cầu hỗ trợ.'));
      } finally {
        if (seq === detailLoadSeqRef.current) {
          setIsLoadingDetail(false);
        }
      }
    },
    [isDemoMode],
  );

  const loadReports = useCallback(
    async (page = reportPageRef.current) => {
      if (isDemoMode) return;
      reportsAbortRef.current?.abort();
      const controller = new AbortController();
      reportsAbortRef.current = controller;
      const seq = ++reportsLoadSeqRef.current;
      setIsLoadingReports(true);
      setReportsError(null);
      try {
        let targetPage = page;
        for (let attempt = 0; attempt < 2; attempt += 1) {
          const result = await reportsApi.listMy(
            { pageNumber: targetPage, pageSize: 30 },
            controller.signal,
          );
          if (controller.signal.aborted || seq !== reportsLoadSeqRef.current) return;
          if (attempt === 0 && result.items.length === 0 && result.pageNumber > 1 && result.totalPages > 0) {
            const fallbackPage = Math.max(1, Math.min(targetPage, result.totalPages));
            if (fallbackPage < targetPage) {
              targetPage = fallbackPage;
              continue;
            }
          }
          setReports(result.items);
          setReportPage(result.pageNumber);
          setReportTotalPages(Math.max(1, result.totalPages));
          setReportTotalItems(result.totalItems);
          setReportHasNextPage(result.hasNextPage);
          setReportHasPreviousPage(result.hasPreviousPage);
          break;
        }
      } catch (err) {
        if (controller.signal.aborted || isAbortError(err) || seq !== reportsLoadSeqRef.current) return;
        setReportsError(formatApiErrorMessage(err, 'Không thể tải danh sách báo cáo của bạn.'));
      } finally {
        if (seq === reportsLoadSeqRef.current) {
          setIsLoadingReports(false);
        }
      }
    },
    [isDemoMode],
  );

  useEffect(() => {
    if (section === 'tickets') {
      reportsAbortRef.current?.abort();
      void loadTickets(ticketPageRef.current);
    } else {
      ticketsAbortRef.current?.abort();
      void loadReports(reportPageRef.current);
    }
    return () => {
      ticketsAbortRef.current?.abort();
      reportsAbortRef.current?.abort();
    };
  }, [section, loadTickets, loadReports]);

  useEffect(() => {
    if (selectedTicketId) {
      void loadTicketDetail(selectedTicketId);
    } else {
      detailAbortRef.current?.abort();
      detailLoadSeqRef.current += 1;
      setTicketDetail(null);
      setIsLoadingDetail(false);
    }
    return () => {
      detailAbortRef.current?.abort();
    };
  }, [selectedTicketId, loadTicketDetail]);

  useEffect(() => {
    if (isDemoMode) return;
    return realtimeClient.subscribe((event) => {
      if (event.eventType === 'SupportTicketUpdated') {
        void loadTickets(ticketPageRef.current);
        if (selectedTicketIdRef.current) {
          void loadTicketDetail(selectedTicketIdRef.current);
        }
      } else if (event.eventType === 'ReportUpdated') {
        void loadReports(reportPageRef.current);
      }
    });
  }, [isDemoMode, loadTickets, loadTicketDetail, loadReports]);

  const handleUploadAttachment = async (file: File, target: 'create' | 'reply') => {
    setIsUploadingAtt(true);
    setTicketError(null);
    try {
      const uploaded = await filesApi.upload(file, 'SupportAttachment');
      if (target === 'create') {
        setNewAttachmentId(uploaded.id);
        setNewAttachmentName(uploaded.originalFileName);
      } else {
        setReplyAttId(uploaded.id);
        setReplyAttName(uploaded.originalFileName);
      }
    } catch (err) {
      setTicketError(formatApiErrorMessage(err, 'Không thể tải ảnh đính kèm (chỉ hỗ trợ JPG/PNG/WEBP <= 10MB).'));
    } finally {
      setIsUploadingAtt(false);
    }
  };

  const handleCreateTicket = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newSubject.trim() || !newMessage.trim()) return;
    setIsCreating(true);
    setTicketError(null);
    try {
      const created = await supportTicketsApi.create({
        subject: newSubject.trim(),
        message: newMessage.trim(),
        priority: newPriority,
        attachmentFileId: newAttachmentId,
      });
      setShowCreateModal(false);
      setNewSubject('');
      setNewMessage('');
      setNewPriority('Normal');
      setNewAttachmentId(null);
      setNewAttachmentName(null);
      setSelectedTicketId(created.id);
      setTicketDetail(created);
      await loadTickets(1);
    } catch (err) {
      setTicketError(formatApiErrorMessage(err, 'Không thể tạo yêu cầu hỗ trợ.'));
    } finally {
      setIsCreating(false);
    }
  };

  const handleReply = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!ticketDetail || !replyText.trim()) return;
    setIsReplying(true);
    setTicketError(null);
    try {
      await supportTicketsApi.reply(ticketDetail.id, {
        message: replyText.trim(),
        attachmentFileId: replyAttId,
      });
      setReplyText('');
      setReplyAttId(null);
      setReplyAttName(null);
      await Promise.all([loadTicketDetail(ticketDetail.id), loadTickets(ticketPageRef.current)]);
    } catch (err) {
      setTicketError(formatApiErrorMessage(err, 'Không thể gửi phản hồi.'));
    } finally {
      setIsReplying(false);
    }
  };

  const handleCloseTicket = async () => {
    if (!ticketDetail) return;
    setIsClosing(true);
    setTicketError(null);
    try {
      const closed = await supportTicketsApi.close(ticketDetail.id);
      setTicketDetail(closed);
      await loadTickets(ticketPageRef.current);
    } catch (err) {
      setTicketError(formatApiErrorMessage(err, 'Không thể đóng yêu cầu hỗ trợ.'));
    } finally {
      setIsClosing(false);
    }
  };

  if (isDemoMode) {
    return (
      <div className="max-w-3xl mx-auto py-12 text-center space-y-4">
        <div className="mx-auto w-14 h-14 rounded-full bg-primary-container/50 text-primary flex items-center justify-center">
          <LifeBuoy className="w-7 h-7" />
        </div>
        <h2 className="font-headline text-3xl font-bold text-primary">Hỗ trợ & Báo cáo</h2>
        <p className="text-sm text-on-surface-variant">
          Tính năng gửi yêu cầu hỗ trợ và báo cáo nội dung chỉ khả dụng khi bạn đăng nhập bằng tài khoản thật.
        </p>
      </div>
    );
  }

  return (
    <div className="max-w-6xl mx-auto py-6 space-y-6">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Hỗ trợ & Báo cáo</h2>
          <p className="text-sm text-on-surface-variant mt-1">
            Gửi yêu cầu trợ giúp tới đội ngũ Aura hoặc theo dõi tiến độ các báo cáo nội dung của bạn.
          </p>
        </div>

        <div className="flex items-center gap-2">
          <div className="inline-flex rounded-full bg-surface-container p-1 border border-outline-variant/20">
            <button
              type="button"
              onClick={() => setSection('tickets')}
              className={`inline-flex items-center gap-1.5 rounded-full px-4 py-1.5 text-xs font-bold transition cursor-pointer ${
                section === 'tickets' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
              }`}
            >
              <MessageSquare className="w-3.5 h-3.5" />
              Yêu cầu hỗ trợ
            </button>
            <button
              type="button"
              onClick={() => setSection('reports')}
              className={`inline-flex items-center gap-1.5 rounded-full px-4 py-1.5 text-xs font-bold transition cursor-pointer ${
                section === 'reports' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
              }`}
            >
              <Flag className="w-3.5 h-3.5" />
              Báo cáo đã gửi
            </button>
          </div>

          {section === 'tickets' && (
            <button
              type="button"
              onClick={() => setShowCreateModal(true)}
              className="inline-flex items-center gap-1.5 rounded-full bg-primary hover:opacity-95 text-on-primary font-bold px-4 py-2 text-xs shadow-sm cursor-pointer"
            >
              <Plus className="w-4 h-4" />
              Tạo yêu cầu
            </button>
          )}
        </div>
      </div>

      {section === 'tickets' ? (
        <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 min-h-[540px]">
          {/* Ticket list */}
          <div className="lg:col-span-4 rounded-3xl bg-white border border-outline-variant/20 shadow-sm flex flex-col overflow-hidden">
            <div className="px-4 py-3 border-b border-outline-variant/15 flex items-center justify-between bg-surface-container-low/40">
              <span className="text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                Danh sách ({ticketTotalItems || tickets.length})
              </span>
              <button
                type="button"
                onClick={() => void loadTickets(ticketPage)}
                className="p-1.5 rounded-full text-on-surface-variant hover:bg-surface-container cursor-pointer"
                title="Tải lại"
              >
                <RefreshCw className={`w-3.5 h-3.5 ${isLoadingTickets ? 'animate-spin' : ''}`} />
              </button>
            </div>

            <div className="flex-1 overflow-y-auto divide-y divide-outline-variant/10">
              {isLoadingTickets && tickets.length === 0 ? (
                <div className="p-8 text-center text-xs text-on-surface-variant">
                  <Loader2 className="w-5 h-5 animate-spin mx-auto mb-2 text-primary" />
                  Đang tải yêu cầu...
                </div>
              ) : tickets.length === 0 ? (
                <div className="p-8 text-center space-y-2">
                  <LifeBuoy className="w-8 h-8 text-primary/40 mx-auto" />
                  <p className="text-xs text-on-surface-variant">Bạn chưa có yêu cầu hỗ trợ nào.</p>
                </div>
              ) : (
                tickets.map((t) => {
                  const badge = TICKET_STATUS_BADGES[t.status] ?? { label: t.status, cls: 'bg-stone-100 text-stone-700 border-stone-200' };
                  const prio = PRIORITY_BADGES[t.priority] ?? { label: t.priority, cls: 'bg-stone-100 text-stone-700' };
                  const selected = t.id === selectedTicketId;
                  return (
                    <button
                      key={t.id}
                      type="button"
                      onClick={() => setSelectedTicketId(t.id)}
                      className={`w-full text-left px-4 py-3.5 transition cursor-pointer ${
                        selected ? 'bg-primary-container/25 border-l-4 border-l-primary' : 'hover:bg-surface-container-low/60'
                      }`}
                    >
                      <div className="flex items-start justify-between gap-2">
                        <p className="text-sm font-bold text-on-surface line-clamp-1">{t.subject}</p>
                        <span className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${prio.cls}`}>
                          {prio.label}
                        </span>
                      </div>
                      <div className="mt-2 flex items-center justify-between gap-2 text-[11px]">
                        <span className={`rounded-full border px-2 py-0.5 font-semibold ${badge.cls}`}>
                          {badge.label}
                        </span>
                        <span className="text-on-surface-variant/75">
                          {t.messageCount} tin nhắn • {formatUtcDateTime(t.lastRepliedAt ?? t.createdAt)}
                        </span>
                      </div>
                    </button>
                  );
                })
              )}
            </div>

            {(ticketTotalPages > 1 || ticketHasNextPage || ticketPage > 1) && (
              <div className="px-4 py-2.5 border-t border-outline-variant/15 flex items-center justify-between text-xs text-on-surface-variant bg-surface-container-low/30">
                <span>
                  Trang {ticketPage} / {ticketTotalPages} ({ticketTotalItems})
                </span>
                <div className="flex gap-1.5">
                  <button
                    type="button"
                    disabled={isLoadingTickets || (!ticketHasPreviousPage && ticketPage <= 1)}
                    onClick={() => void loadTickets(ticketPage - 1)}
                    className="rounded-lg border border-outline-variant/30 bg-white px-2.5 py-1 font-semibold disabled:opacity-40 cursor-pointer"
                  >
                    Trang trước
                  </button>
                  <button
                    type="button"
                    disabled={isLoadingTickets || !ticketHasNextPage}
                    onClick={() => void loadTickets(ticketPage + 1)}
                    className="rounded-lg border border-outline-variant/30 bg-white px-2.5 py-1 font-semibold disabled:opacity-40 cursor-pointer"
                  >
                    Trang sau
                  </button>
                </div>
              </div>
            )}
          </div>

          {/* Ticket conversation */}
          <div className="lg:col-span-8 rounded-3xl bg-white border border-outline-variant/20 shadow-sm flex flex-col overflow-hidden">
            {ticketError && (
              <div className="m-4 mb-0 flex items-center gap-2 rounded-2xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs text-rose-700">
                <AlertCircle className="w-4 h-4 shrink-0" />
                <span>{ticketError}</span>
              </div>
            )}

            {isLoadingDetail ? (
              <div className="flex-1 flex items-center justify-center p-10 text-xs text-on-surface-variant">
                <Loader2 className="w-5 h-5 animate-spin mr-2 text-primary" />
                Đang tải hội thoại...
              </div>
            ) : !ticketDetail ? (
              <div className="flex-1 flex flex-col items-center justify-center p-10 text-center space-y-2">
                <MessageSquare className="w-9 h-9 text-primary/30" />
                <p className="text-sm font-bold text-on-surface">Chọn một yêu cầu để xem chi tiết</p>
                <p className="text-xs text-on-surface-variant">Hoặc nhấn "Tạo yêu cầu" để nhắn cho đội ngũ hỗ trợ.</p>
              </div>
            ) : (
              <>
                <div className="px-5 py-4 border-b border-outline-variant/15 flex flex-wrap items-center justify-between gap-3 bg-surface-container-low/40">
                  <div>
                    <h3 className="font-bold text-base text-on-surface">{ticketDetail.subject}</h3>
                    <p className="text-xs text-on-surface-variant mt-0.5">
                      Mã <span className="font-mono">{ticketDetail.id.slice(0, 8)}</span> • Tạo lúc{' '}
                      {formatUtcDateTime(ticketDetail.createdAt)}
                      {ticketDetail.assignedManagerName && ` • Phụ trách: ${ticketDetail.assignedManagerName}`}
                    </p>
                  </div>
                  <div className="flex items-center gap-2">
                    <span
                      className={`rounded-full border px-2.5 py-1 text-[11px] font-bold ${
                        (TICKET_STATUS_BADGES[ticketDetail.status] ?? { cls: 'bg-stone-100 text-stone-700 border-stone-200' }).cls
                      }`}
                    >
                      {(TICKET_STATUS_BADGES[ticketDetail.status] ?? { label: ticketDetail.status }).label}
                    </span>
                    {ticketDetail.status !== 'Closed' && (
                      <button
                        type="button"
                        disabled={isClosing}
                        onClick={() => void handleCloseTicket()}
                        className="inline-flex items-center gap-1 rounded-full border border-outline-variant/40 px-3 py-1 text-[11px] font-bold text-on-surface-variant hover:text-primary hover:border-primary cursor-pointer"
                      >
                        {isClosing ? <Loader2 className="w-3 h-3 animate-spin" /> : <CheckCircle2 className="w-3 h-3" />}
                        Đóng yêu cầu
                      </button>
                    )}
                  </div>
                </div>

                {/* Messages */}
                <div className="flex-1 overflow-y-auto p-5 space-y-4 max-h-[420px]">
                  {ticketDetail.messages.map((m) => (
                    <div key={m.id} className={`flex flex-col ${m.isStaff ? 'items-start' : 'items-end'}`}>
                      <div
                        className={`max-w-[82%] rounded-2xl px-4 py-3 text-sm space-y-2 ${
                          m.isStaff
                            ? 'bg-surface-container text-on-surface border border-outline-variant/20'
                            : 'bg-primary text-on-primary'
                        }`}
                      >
                        <div className="flex items-center justify-between gap-3 text-[11px] opacity-80">
                          <span className="font-bold">
                            {m.senderDisplayName} {m.isStaff ? '• Hỗ trợ viên' : '• Bạn'}
                          </span>
                          <span>{formatUtcDateTime(m.createdAt)}</span>
                        </div>
                        <p className="whitespace-pre-wrap leading-relaxed">{m.message}</p>
                        {m.attachmentUrl && (
                          <AuthImage
                            src={m.attachmentUrl}
                            alt="Đính kèm"
                            contextKey={contextKey}
                            className="max-h-52 rounded-xl border border-white/25 object-contain bg-black/5"
                          />
                        )}
                      </div>
                    </div>
                  ))}
                </div>

                {/* Reply box */}
                {ticketDetail.status === 'Closed' ? (
                  <div className="px-5 py-3.5 border-t border-outline-variant/15 bg-stone-50 flex items-center gap-2 text-xs text-stone-600">
                    <Lock className="w-4 h-4 shrink-0" />
                    <span>Yêu cầu này đã được đóng vĩnh viễn. Nếu cần hỗ trợ thêm, vui lòng tạo yêu cầu mới.</span>
                  </div>
                ) : (
                  <form onSubmit={(e) => void handleReply(e)} className="p-4 border-t border-outline-variant/15 space-y-2">
                    {replyAttName && (
                      <div className="inline-flex items-center gap-2 rounded-full bg-primary-container/40 px-3 py-1 text-xs text-primary font-semibold">
                        <span>Ảnh: {replyAttName}</span>
                        <button
                          type="button"
                          onClick={() => {
                            setReplyAttId(null);
                            setReplyAttName(null);
                          }}
                          className="cursor-pointer"
                        >
                          <X className="w-3.5 h-3.5" />
                        </button>
                      </div>
                    )}
                    <div className="flex items-end gap-2">
                      <label className="shrink-0 p-2.5 rounded-full border border-outline-variant/30 text-on-surface-variant hover:text-primary hover:border-primary cursor-pointer">
                        {isUploadingAtt ? <Loader2 className="w-4 h-4 animate-spin" /> : <ImagePlus className="w-4 h-4" />}
                        <input
                          type="file"
                          accept="image/jpeg,image/png,image/webp"
                          className="hidden"
                          onChange={(e) => {
                            const f = e.target.files?.[0];
                            if (f) void handleUploadAttachment(f, 'reply');
                            e.target.value = '';
                          }}
                        />
                      </label>
                      <textarea
                        rows={2}
                        maxLength={3000}
                        value={replyText}
                        onChange={(e) => setReplyText(e.target.value)}
                        placeholder="Nhập phản hồi cho đội ngũ hỗ trợ..."
                        className="flex-1 rounded-2xl border border-outline-variant/30 bg-surface-container-low/50 px-3.5 py-2 text-sm outline-none focus:border-primary resize-none"
                      />
                      <button
                        type="submit"
                        disabled={isReplying || !replyText.trim()}
                        className="shrink-0 inline-flex items-center gap-1.5 rounded-full bg-primary disabled:opacity-50 text-on-primary font-bold px-4 py-2.5 text-xs cursor-pointer"
                      >
                        {isReplying ? <Loader2 className="w-4 h-4 animate-spin" /> : <Send className="w-4 h-4" />}
                        Gửi
                      </button>
                    </div>
                  </form>
                )}
              </>
            )}
          </div>
        </div>
      ) : (
        /* Reports List */
        <div className="rounded-3xl bg-white border border-outline-variant/20 shadow-sm overflow-hidden">
          <div className="px-5 py-3.5 border-b border-outline-variant/15 flex items-center justify-between bg-surface-container-low/40">
            <span className="text-xs font-bold text-on-surface-variant uppercase tracking-wider">
              Báo cáo nội dung bạn đã gửi ({reportTotalItems || reports.length})
            </span>
            <button
              type="button"
              onClick={() => void loadReports(reportPage)}
              className="p-1.5 rounded-full text-on-surface-variant hover:bg-surface-container cursor-pointer"
            >
              <RefreshCw className={`w-3.5 h-3.5 ${isLoadingReports ? 'animate-spin' : ''}`} />
            </button>
          </div>

          {reportsError && (
            <div className="m-4 flex items-center gap-2 rounded-2xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs text-rose-700">
              <AlertCircle className="w-4 h-4 shrink-0" />
              <span>{reportsError}</span>
            </div>
          )}

          {isLoadingReports && reports.length === 0 ? (
            <div className="p-10 text-center text-xs text-on-surface-variant">
              <Loader2 className="w-5 h-5 animate-spin mx-auto mb-2 text-primary" />
              Đang tải báo cáo...
            </div>
          ) : reports.length === 0 ? (
            <div className="p-12 text-center space-y-2">
              <Flag className="w-8 h-8 text-primary/30 mx-auto" />
              <p className="text-sm font-bold text-on-surface">Chưa có báo cáo nào</p>
              <p className="text-xs text-on-surface-variant">
                Bạn có thể gửi báo cáo trực tiếp từ Kỷ niệm hoặc Nhật ký hẹn hò khi phát hiện vi phạm.
              </p>
            </div>
          ) : (
            <div className="divide-y divide-outline-variant/15">
              {reports.map((r) => {
                const badge = REPORT_STATUS_BADGES[r.status] ?? { label: r.status, cls: 'bg-stone-100 text-stone-700 border-stone-200' };
                return (
                  <div key={r.id} className="p-4 sm:px-6 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                    <div className="space-y-1">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="rounded-md bg-surface-container px-2 py-0.5 font-mono text-[11px] font-bold text-primary">
                          {r.targetType}
                        </span>
                        <span className="text-sm font-bold text-on-surface">{r.reasonCode}</span>
                        <span className={`rounded-full border px-2.5 py-0.5 text-[11px] font-bold ${badge.cls}`}>
                          {badge.label}
                        </span>
                      </div>
                      {r.description && <p className="text-xs text-on-surface-variant">{r.description}</p>}
                      {r.resolutionNote && (
                        <p className="text-xs text-emerald-700 bg-emerald-50 border border-emerald-200/70 rounded-xl px-3 py-1.5 mt-1">
                          <strong>Kết quả xử lý:</strong> {r.resolutionNote}
                        </p>
                      )}
                    </div>
                    <div className="text-right text-[11px] text-on-surface-variant/75 shrink-0">
                      <p>Gửi lúc: {formatUtcDateTime(r.createdAt)}</p>
                      {r.resolvedAt && <p>Hoàn tất: {formatUtcDateTime(r.resolvedAt)}</p>}
                    </div>
                  </div>
                );
              })}
            </div>
          )}

          {(reportTotalPages > 1 || reportHasNextPage || reportPage > 1) && (
            <div className="px-5 py-3 border-t border-outline-variant/15 flex items-center justify-between text-xs text-on-surface-variant bg-surface-container-low/30">
              <span>
                Trang {reportPage} / {reportTotalPages} ({reportTotalItems} báo cáo)
              </span>
              <div className="flex gap-2">
                <button
                  type="button"
                  disabled={isLoadingReports || (!reportHasPreviousPage && reportPage <= 1)}
                  onClick={() => void loadReports(reportPage - 1)}
                  className="rounded-lg border border-outline-variant/30 bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
                >
                  Trang trước
                </button>
                <button
                  type="button"
                  disabled={isLoadingReports || !reportHasNextPage}
                  onClick={() => void loadReports(reportPage + 1)}
                  className="rounded-lg border border-outline-variant/30 bg-white px-3 py-1 font-semibold disabled:opacity-40 cursor-pointer"
                >
                  Trang sau
                </button>
              </div>
            </div>
          )}
        </div>
      )}

      {/* Create Ticket Modal */}
      {showCreateModal && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/45 backdrop-blur-xs p-4"
          onClick={() => setShowCreateModal(false)}
        >
          <div
            className="w-full max-w-lg rounded-3xl bg-white border border-outline-variant/25 shadow-2xl overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="px-6 py-4 border-b border-outline-variant/15 flex items-center justify-between bg-surface-container-low/50">
              <h3 className="font-headline text-xl font-bold text-primary">Tạo yêu cầu hỗ trợ mới</h3>
              <button
                type="button"
                onClick={() => setShowCreateModal(false)}
                className="p-1.5 rounded-full text-on-surface-variant hover:bg-surface-container cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>
            <form onSubmit={(e) => void handleCreateTicket(e)} className="p-6 space-y-4">
              <div className="space-y-1.5">
                <label className="text-xs font-bold text-on-surface-variant">Tiêu đề *</label>
                <input
                  type="text"
                  required
                  maxLength={200}
                  value={newSubject}
                  onChange={(e) => setNewSubject(e.target.value)}
                  placeholder="Ví dụ: Cần hỗ trợ khôi phục kết nối cặp đôi"
                  className="w-full rounded-2xl border border-outline-variant/30 px-3.5 py-2.5 text-sm outline-none focus:border-primary"
                />
              </div>

              <div className="space-y-1.5">
                <label className="text-xs font-bold text-on-surface-variant">Mức độ ưu tiên</label>
                <select
                  value={newPriority}
                  onChange={(e) => setNewPriority(e.target.value as SupportTicketPriority)}
                  className="w-full rounded-2xl border border-outline-variant/30 px-3.5 py-2.5 text-sm outline-none focus:border-primary bg-white"
                >
                  <option value="Low">Thấp</option>
                  <option value="Normal">Bình thường</option>
                  <option value="High">Cao (Khẩn cấp)</option>
                </select>
              </div>

              <div className="space-y-1.5">
                <label className="text-xs font-bold text-on-surface-variant">Nội dung chi tiết *</label>
                <textarea
                  rows={4}
                  required
                  maxLength={3000}
                  value={newMessage}
                  onChange={(e) => setNewMessage(e.target.value)}
                  placeholder="Mô tả rõ tình huống để đội ngũ Aura hỗ trợ nhanh nhất..."
                  className="w-full rounded-2xl border border-outline-variant/30 px-3.5 py-2.5 text-sm outline-none focus:border-primary resize-none"
                />
              </div>

              <div className="flex items-center justify-between gap-2">
                <label className="inline-flex items-center gap-2 rounded-full border border-outline-variant/35 px-3.5 py-1.5 text-xs font-bold text-on-surface-variant hover:text-primary hover:border-primary cursor-pointer">
                  {isUploadingAtt ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <ImagePlus className="w-3.5 h-3.5" />}
                  {newAttachmentName ? `Ảnh: ${newAttachmentName}` : 'Đính kèm ảnh chụp màn hình'}
                  <input
                    type="file"
                    accept="image/jpeg,image/png,image/webp"
                    className="hidden"
                    onChange={(e) => {
                      const f = e.target.files?.[0];
                      if (f) void handleUploadAttachment(f, 'create');
                      e.target.value = '';
                    }}
                  />
                </label>
                {newAttachmentId && (
                  <button
                    type="button"
                    onClick={() => {
                      setNewAttachmentId(null);
                      setNewAttachmentName(null);
                    }}
                    className="text-xs text-rose-600 hover:underline cursor-pointer"
                  >
                    Xóa ảnh
                  </button>
                )}
              </div>

              <div className="flex items-center justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setShowCreateModal(false)}
                  className="rounded-full px-4 py-2 text-xs font-bold text-on-surface-variant hover:bg-surface-container cursor-pointer"
                >
                  Hủy
                </button>
                <button
                  type="submit"
                  disabled={isCreating || !newSubject.trim() || !newMessage.trim()}
                  className="inline-flex items-center gap-2 rounded-full bg-primary disabled:opacity-50 text-on-primary font-bold px-5 py-2 text-xs cursor-pointer"
                >
                  {isCreating && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
                  Gửi yêu cầu
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
