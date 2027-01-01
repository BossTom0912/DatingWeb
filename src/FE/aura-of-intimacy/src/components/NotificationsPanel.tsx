import React, { useEffect, useRef, useState } from 'react';
import {
  Bell,
  Check,
  CheckCheck,
  Loader2,
  RefreshCw,
  Settings,
  X,
} from 'lucide-react';
import { notificationsApi, profileApi } from '../api/endpoints';
import { realtimeClient } from '../api/realtimeClient';
import { formatApiErrorMessage, isAbortError } from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import { NotificationResponse, NotificationSettingsResponse } from '../api/types';
import { formatUtcDateTime } from '../utils/dateTime';

interface NotificationDataPayload {
  invitationId?: string;
  requestId?: string;
  coupleId?: string;
  heroSyncRequestId?: string;
  ticketId?: string;
  reportId?: string;
  message?: string | null;
}

function parseNotificationPayload(dataJson?: string | null): NotificationDataPayload | null {
  if (!dataJson) return null;
  try {
    return JSON.parse(dataJson) as NotificationDataPayload;
  } catch {
    return null;
  }
}

interface NotificationsPanelProps {
  isOpen: boolean;
  onClose: () => void;
  contextGeneration: number;
  onUnreadCountChange: (unreadCount: number) => void;
  onNavigateFromNotification: (tab: string | 'pairing') => void;
}

export default function NotificationsPanel({
  isOpen,
  onClose,
  contextGeneration,
  onUnreadCountChange,
  onNavigateFromNotification,
}: NotificationsPanelProps) {
  const [tab, setTab] = useState<'list' | 'settings'>('list');
  const [filter, setFilter] = useState<'all' | 'unread' | 'read'>('all');
  const [items, setItems] = useState<NotificationResponse[]>([]);
  const [pageNumber, setPageNumber] = useState(1);
  const [totalItems, setTotalItems] = useState(0);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  const [settings, setSettings] = useState<NotificationSettingsResponse | null>(null);
  const [isSettingsLoading, setIsSettingsLoading] = useState(false);
  const [isSavingSettings, setIsSavingSettings] = useState(false);

  const generationRef = useRef(contextGeneration);
  generationRef.current = contextGeneration;
  const listSeqRef = useRef(0);
  const listAbortRef = useRef<AbortController | null>(null);
  const settingsSeqRef = useRef(0);
  const settingsAbortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    return () => {
      listAbortRef.current?.abort();
      settingsAbortRef.current?.abort();
    };
  }, []);

  useEffect(() => {
    listAbortRef.current?.abort();
    settingsAbortRef.current?.abort();
    listSeqRef.current += 1;
    settingsSeqRef.current += 1;
    setItems([]);
    setPageNumber(1);
    setTotalItems(0);
    setHasNextPage(false);
    setSettings(null);
    setIsLoading(false);
    setIsSettingsLoading(false);
    setError(null);
    setStatusMessage(null);
  }, [contextGeneration]);

  const refreshUnreadBadge = async (gen: number, signal?: AbortSignal) => {
    try {
      const unread = await notificationsApi.list({ pageNumber: 1, pageSize: 1, isRead: false }, signal);
      if (signal?.aborted || gen !== sessionManager.getGeneration()) return;
      onUnreadCountChange(unread.totalItems);
    } catch {
      // Ignore badge refresh errors
    }
  };

  const loadNotifications = async (targetPage = 1, append = false) => {
    listAbortRef.current?.abort();
    const controller = new AbortController();
    listAbortRef.current = controller;
    const seq = ++listSeqRef.current;
    const gen = sessionManager.getGeneration();
    setIsLoading(true);
    setError(null);
    try {
      const isReadParam = filter === 'all' ? undefined : filter === 'read';
      const result = await notificationsApi.list(
        {
          pageNumber: targetPage,
          pageSize: 15,
          isRead: isReadParam,
        },
        controller.signal,
      );
      if (
        controller.signal.aborted ||
        seq !== listSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return;
      }
      setItems((prev) => (append ? [...prev, ...result.items] : result.items));
      setPageNumber(result.pageNumber);
      setTotalItems(result.totalItems);
      setHasNextPage(result.hasNextPage);
      void refreshUnreadBadge(gen, controller.signal);
    } catch (err) {
      if (
        controller.signal.aborted ||
        isAbortError(err) ||
        seq !== listSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return;
      }
      setError(formatApiErrorMessage(err, 'Không thể tải danh sách thông báo.'));
    } finally {
      if (seq === listSeqRef.current && gen === sessionManager.getGeneration()) {
        setIsLoading(false);
      }
    }
  };

  const loadSettings = async () => {
    settingsAbortRef.current?.abort();
    const controller = new AbortController();
    settingsAbortRef.current = controller;
    const seq = ++settingsSeqRef.current;
    const gen = sessionManager.getGeneration();
    setIsSettingsLoading(true);
    setError(null);
    try {
      const data = await profileApi.getNotificationSettings(controller.signal);
      if (
        controller.signal.aborted ||
        seq !== settingsSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return;
      }
      setSettings(data);
    } catch (err) {
      if (
        controller.signal.aborted ||
        isAbortError(err) ||
        seq !== settingsSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return;
      }
      setError(formatApiErrorMessage(err, 'Không thể tải cài đặt thông báo.'));
    } finally {
      if (seq === settingsSeqRef.current && gen === sessionManager.getGeneration()) {
        setIsSettingsLoading(false);
      }
    }
  };

  useEffect(() => {
    if (!isOpen) {
      listAbortRef.current?.abort();
      settingsAbortRef.current?.abort();
      listSeqRef.current += 1;
      settingsSeqRef.current += 1;
      return;
    }
    if (tab === 'list') {
      settingsAbortRef.current?.abort();
      settingsSeqRef.current += 1;
      void loadNotifications(1, false);
    } else {
      listAbortRef.current?.abort();
      listSeqRef.current += 1;
      void loadSettings();
    }
    return () => {
      listAbortRef.current?.abort();
      settingsAbortRef.current?.abort();
    };
  }, [isOpen, tab, filter, contextGeneration]);

  useEffect(() => {
    if (!isOpen) return;
    return realtimeClient.subscribe((event) => {
      if (
        event.eventType === 'NotificationChanged' ||
        event.eventType === 'HeroBackgroundChanged' ||
        event.eventType === 'InvitationChanged' ||
        event.eventType === 'DisconnectionChanged' ||
        event.eventType === 'CoupleStateChanged'
      ) {
        if (tab === 'list') {
          void loadNotifications(1, false);
        } else {
          void refreshUnreadBadge(sessionManager.getGeneration());
        }
      }
    });
  }, [isOpen, tab, filter]);

  if (!isOpen) return null;

  const handleMarkAsRead = async (notification: NotificationResponse) => {
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      const updated = await notificationsApi.markAsRead(notification.id);
      if (gen !== sessionManager.getGeneration()) return;
      setItems((prev) =>
        prev
          .map((item) => (item.id === updated.id ? updated : item))
          .filter((item) => (filter === 'unread' ? !item.isRead : true)),
      );
      void refreshUnreadBadge(gen);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể đánh dấu đã đọc.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleMarkAllRead = async () => {
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    setStatusMessage(null);
    try {
      const result = await notificationsApi.markAllAsRead();
      if (gen !== sessionManager.getGeneration()) return;
      setStatusMessage(`Đã đánh dấu đã đọc ${result.updatedCount} thông báo.`);
      await loadNotifications(1, false);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể đánh dấu tất cả là đã đọc.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleNotificationNavigate = async (notification: NotificationResponse) => {
    if (!notification.isRead) {
      await handleMarkAsRead(notification);
    }
    const parsed = parseNotificationPayload(notification.dataJson);
    if (parsed) {
      if (parsed.ticketId || parsed.reportId) {
        onClose();
        onNavigateFromNotification('support');
        return;
      }
      if (parsed.heroSyncRequestId) {
        onClose();
        onNavigateFromNotification('dashboard');
        return;
      }
      if (parsed.invitationId || parsed.requestId || parsed.coupleId) {
        onClose();
        onNavigateFromNotification('pairing');
        return;
      }
    }
  };

  const handleSaveSettings = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!settings) return;
    const gen = sessionManager.getGeneration();
    setIsSavingSettings(true);
    setError(null);
    setStatusMessage(null);
    try {
      const normalizedTime = settings.reminderTime
        ? settings.reminderTime.length === 5
          ? `${settings.reminderTime}:00`
          : settings.reminderTime
        : null;
      const saved = await profileApi.updateNotificationSettings({
        enableCoupleInvitations: settings.enableCoupleInvitations,
        enableCoupleDisconnection: settings.enableCoupleDisconnection,
        enableAnniversaryReminder: settings.enableAnniversaryReminder,
        enableDatePlanReminder: settings.enableDatePlanReminder,
        enablePiggyBankReminder: settings.enablePiggyBankReminder,
        reminderTime: normalizedTime,
      });
      if (gen !== sessionManager.getGeneration()) return;
      setSettings(saved);
      setStatusMessage('Đã lưu cài đặt thông báo (áp dụng cho sự kiện phát sinh sau này).');
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể lưu cài đặt thông báo.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsSavingSettings(false);
      }
    }
  };

  return (
    <div
      className="fixed inset-0 z-50 flex justify-end bg-primary/25 backdrop-blur-sm"
      onClick={onClose}
    >
      <aside
        role="dialog"
        aria-modal="true"
        aria-label="Thông báo"
        className="flex h-full w-full max-w-md flex-col bg-white shadow-2xl border-l border-outline-variant/25"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between border-b border-outline-variant/20 px-6 py-5">
          <div className="flex items-center gap-2.5">
            <div className="rounded-full bg-primary-container p-2 text-primary">
              <Bell className="h-5 w-5" />
            </div>
            <div>
              <h3 className="font-headline text-xl font-bold text-primary">Thông báo</h3>
              <p className="font-body text-xs text-on-surface-variant">
                {tab === 'list' ? `${totalItems} mục` : 'Cài đặt nhận thông báo'}
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label="Đóng thông báo"
            className="rounded-full p-2 text-on-surface-variant hover:bg-surface-container hover:text-primary cursor-pointer"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="flex border-b border-outline-variant/20 px-6 pt-3 gap-2">
          <button
            type="button"
            onClick={() => setTab('list')}
            className={`px-4 py-2 rounded-t-xl text-xs font-bold border-b-2 transition cursor-pointer ${
              tab === 'list'
                ? 'border-primary text-primary bg-primary-container/20'
                : 'border-transparent text-on-surface-variant hover:text-primary'
            }`}
          >
            Hộp thư
          </button>
          <button
            type="button"
            onClick={() => setTab('settings')}
            className={`flex items-center gap-1.5 px-4 py-2 rounded-t-xl text-xs font-bold border-b-2 transition cursor-pointer ${
              tab === 'settings'
                ? 'border-primary text-primary bg-primary-container/20'
                : 'border-transparent text-on-surface-variant hover:text-primary'
            }`}
          >
            <Settings className="h-3.5 w-3.5" />
            Cài đặt
          </button>
        </div>

        <div className="flex-1 overflow-y-auto custom-scrollbar p-6 space-y-4">
          {error && (
            <div className="rounded-xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
              {error}
            </div>
          )}
          {statusMessage && (
            <div className="rounded-xl bg-primary-container px-4 py-3 text-xs font-semibold text-on-primary-container">
              {statusMessage}
            </div>
          )}

          {tab === 'list' ? (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex gap-1 rounded-full bg-surface-container p-1">
                  {(
                    [
                      { id: 'all', label: 'Tất cả' },
                      { id: 'unread', label: 'Chưa đọc' },
                      { id: 'read', label: 'Đã đọc' },
                    ] as const
                  ).map((item) => (
                    <button
                      key={item.id}
                      type="button"
                      onClick={() => setFilter(item.id)}
                      className={`px-3 py-1 rounded-full text-xs font-bold transition cursor-pointer ${
                        filter === item.id
                          ? 'bg-primary text-on-primary shadow-sm'
                          : 'text-on-surface-variant hover:text-primary'
                      }`}
                    >
                      {item.label}
                    </button>
                  ))}
                </div>

                <div className="flex items-center gap-1.5">
                  <button
                    type="button"
                    disabled={isLoading}
                    onClick={() => void loadNotifications(1, false)}
                    className="rounded-full border border-outline-variant/40 p-2 text-on-surface-variant hover:text-primary cursor-pointer"
                    title="Làm mới"
                  >
                    <RefreshCw className={`h-3.5 w-3.5 ${isLoading ? 'animate-spin' : ''}`} />
                  </button>
                  <button
                    type="button"
                    disabled={isMutating || isLoading}
                    onClick={() => void handleMarkAllRead()}
                    className="inline-flex items-center gap-1 rounded-full bg-secondary-container px-3 py-1.5 text-xs font-bold text-on-secondary-container hover:opacity-90 disabled:opacity-50 cursor-pointer"
                  >
                    <CheckCheck className="h-3.5 w-3.5" />
                    Đọc tất cả
                  </button>
                </div>
              </div>

              {isLoading && items.length === 0 ? (
                <div className="flex items-center justify-center py-12 text-on-surface-variant text-xs font-semibold gap-2">
                  <Loader2 className="h-4 w-4 animate-spin text-primary" />
                  Đang tải thông báo...
                </div>
              ) : items.length === 0 ? (
                <div className="rounded-2xl border border-dashed border-outline-variant/40 bg-surface-container-low p-8 text-center">
                  <Bell className="mx-auto mb-2 h-8 w-8 text-primary/35" />
                  <p className="text-xs font-semibold text-on-surface-variant">
                    Không có thông báo nào trong mục này.
                  </p>
                </div>
              ) : (
                <div className="space-y-3">
                  {items.map((n) => {
                    const payload = parseNotificationPayload(n.dataJson);
                    const attachedMessage =
                      typeof payload?.message === 'string' && payload.message.trim().length > 0
                        ? payload.message.trim()
                        : null;
                    return (
                    <article
                      key={n.id}
                      className={`rounded-2xl border p-4 transition ${
                        n.isRead
                          ? 'border-outline-variant/25 bg-surface-container-low/50'
                          : 'border-primary/35 bg-primary-container/15 shadow-sm'
                      }`}
                    >
                      <div className="flex items-start justify-between gap-2">
                        <button
                          type="button"
                          onClick={() => void handleNotificationNavigate(n)}
                          className="text-left flex-1 cursor-pointer"
                        >
                          <div className="flex items-center gap-2">
                            {!n.isRead && (
                              <span className="h-2 w-2 rounded-full bg-primary shrink-0" />
                            )}
                            <h4 className="font-headline text-sm font-bold text-primary">
                              {n.title}
                            </h4>
                          </div>
                          <p className="mt-1 font-body text-xs text-on-surface leading-relaxed">
                            {n.message}
                          </p>
                          {attachedMessage && (
                            <p className="mt-1.5 rounded-lg bg-white/80 px-2.5 py-1.5 text-xs italic text-on-surface border border-outline-variant/20">
                              “{attachedMessage}”
                            </p>
                          )}
                          <p className="mt-2 font-body text-[10px] font-semibold text-on-surface-variant/75">
                            Lúc {formatUtcDateTime(n.createdAt)}
                            {n.readAt ? ` • Đã đọc ${formatUtcDateTime(n.readAt)}` : ''}
                          </p>
                        </button>

                        {!n.isRead && (
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => void handleMarkAsRead(n)}
                            title="Đánh dấu đã đọc"
                            className="rounded-full border border-primary/25 bg-white p-1.5 text-primary hover:bg-primary-container cursor-pointer shrink-0"
                          >
                            <Check className="h-3.5 w-3.5" />
                          </button>
                        )}
                      </div>
                    </article>
                    );
                  })}

                  {hasNextPage && (
                    <button
                      type="button"
                      disabled={isLoading}
                      onClick={() => void loadNotifications(pageNumber + 1, true)}
                      className="w-full rounded-full border border-outline-variant py-2.5 text-xs font-bold text-primary hover:bg-primary-container/20 cursor-pointer"
                    >
                      {isLoading ? 'Đang tải...' : 'Xem thêm thông báo'}
                    </button>
                  )}
                </div>
              )}
            </>
          ) : isSettingsLoading ? (
            <div className="flex items-center justify-center py-12 text-xs font-semibold text-on-surface-variant gap-2">
              <Loader2 className="h-4 w-4 animate-spin text-primary" />
              Đang tải cài đặt...
            </div>
          ) : settings ? (
            <form onSubmit={handleSaveSettings} className="space-y-4">
              <p className="text-xs text-on-surface-variant leading-relaxed">
                Thay đổi cài đặt chỉ áp dụng cho các thông báo phát sinh sau thời điểm lưu.
              </p>

              {(
                [
                  { key: 'enableCoupleInvitations', label: 'Lời mời ghép đôi (gửi, nhận, hủy, hết hạn)' },
                  { key: 'enableCoupleDisconnection', label: 'Yêu cầu hủy ghép đôi & phản hồi' },
                  { key: 'enableAnniversaryReminder', label: 'Nhắc kỷ niệm ngày yêu (Phase sau)' },
                  { key: 'enableDatePlanReminder', label: 'Nhắc lịch hẹn hò (Phase sau)' },
                  { key: 'enablePiggyBankReminder', label: 'Nhắc tiết kiệm Heo Đất (Phase sau)' },
                ] as const
              ).map((row) => (
                <label
                  key={row.key}
                  className="flex items-center justify-between gap-3 rounded-2xl border border-outline-variant/30 bg-surface-container-low p-3.5 cursor-pointer"
                >
                  <span className="text-xs font-semibold text-on-surface">{row.label}</span>
                  <input
                    type="checkbox"
                    checked={settings[row.key]}
                    onChange={(e) =>
                      setSettings((prev) =>
                        prev ? { ...prev, [row.key]: e.target.checked } : prev,
                      )
                    }
                    className="h-4 w-4 accent-primary cursor-pointer"
                  />
                </label>
              ))}

              <div>
                <label className="block text-xs font-bold text-secondary mb-1.5">
                  Giờ nhắc mong muốn (tùy chọn)
                </label>
                <input
                  type="time"
                  value={settings.reminderTime ? settings.reminderTime.slice(0, 5) : ''}
                  onChange={(e) =>
                    setSettings((prev) =>
                      prev ? { ...prev, reminderTime: e.target.value ? `${e.target.value}:00` : null } : prev,
                    )
                  }
                  className="w-full rounded-xl border border-outline-variant bg-white px-3.5 py-2.5 text-sm outline-none focus:border-primary"
                />
              </div>

              <button
                type="submit"
                disabled={isSavingSettings}
                className="w-full rounded-full bg-primary py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/90 disabled:opacity-60 cursor-pointer"
              >
                {isSavingSettings ? 'Đang lưu...' : 'Lưu cài đặt thông báo'}
              </button>
            </form>
          ) : null}
        </div>
      </aside>
    </div>
  );
}
