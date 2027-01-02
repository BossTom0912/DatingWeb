import { ClipboardEvent, FormEvent, useEffect, useRef, useState } from 'react';
import {
  Check,
  ChevronLeft,
  Clock,
  Copy,
  Eye,
  EyeOff,
  Heart,
  History,
  KeyRound,
  Lock,
  LogIn,
  LogOut,
  Mail,
  RotateCcw,
  Search,
  Send,
  User,
  UserPlus,
  X,
} from 'lucide-react';
import { Couple } from '../types';
import { authApi, couplesApi, invitationsApi, profileApi } from '../api/endpoints';
import {
  DISCONNECTION_STATUS_LABELS,
  formatApiErrorMessage,
  isAbortError,
} from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import { realtimeClient } from '../api/realtimeClient';
import {
  ApiRequestError,
  AuraLookupResponse,
  AuthTokenResponse,
  CoupleDisconnectionRequestResponse,
  CoupleHistorySummaryResponse,
  CoupleInvitationSummaryResponse,
  CurrentProfileResponse,
} from '../api/types';
import { formatDateOnlyDisplay, formatUtcDateTime, getLocalDateOnlyToday } from '../utils/dateTime';
import AuthImage from './AuthImage';

export type AuthMode = 'connect' | 'login' | 'register' | 'verify' | 'forgot' | 'reset';
type Notice = { tone: 'error' | 'success'; text: string } | null;

export interface LandingAuthTransition {
  nonce: number;
  mode: AuthMode;
  tone: 'error' | 'success';
  text: string;
  prefillLogin?: string;
}

const PENDING_OTP_STORAGE_KEY = 'aura_pending_otp_v1';
const PENDING_RESET_OTP_STORAGE_KEY = 'aura_pending_reset_otp_v1';
const INVITATION_PAGE_SIZE = 20;
const DISCONNECTION_HISTORY_PAGE_SIZE = 10;

interface PendingOtpSession {
  email: string;
  expiresAt: string;
  resendAvailableAt: number;
  stayOnRegister?: boolean;
}

interface PendingResetOtpSession {
  email: string;
  expiresAt: string;
  resendAvailableAt: number;
  message?: string;
  stayOnForgot?: boolean;
}

function loadPendingOtpSession(): PendingOtpSession | null {
  try {
    const raw = sessionStorage.getItem(PENDING_OTP_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<PendingOtpSession>;
    if (!parsed?.email) return null;
    if (parsed.expiresAt) {
      const expMs = Date.parse(parsed.expiresAt);
      if (!Number.isNaN(expMs) && expMs <= Date.now()) {
        sessionStorage.removeItem(PENDING_OTP_STORAGE_KEY);
        return null;
      }
    }
    return {
      email: parsed.email,
      expiresAt: parsed.expiresAt ?? '',
      resendAvailableAt: typeof parsed.resendAvailableAt === 'number' ? parsed.resendAvailableAt : 0,
      stayOnRegister: Boolean(parsed.stayOnRegister),
    };
  } catch {
    return null;
  }
}

function savePendingOtpSession(session: PendingOtpSession): void {
  try {
    sessionStorage.setItem(PENDING_OTP_STORAGE_KEY, JSON.stringify(session));
  } catch {
    // Ignore storage errors
  }
}

function clearPendingOtpSession(): void {
  try {
    sessionStorage.removeItem(PENDING_OTP_STORAGE_KEY);
  } catch {
    // Ignore storage errors
  }
}

function loadPendingResetOtpSession(): PendingResetOtpSession | null {
  try {
    const raw = sessionStorage.getItem(PENDING_RESET_OTP_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<PendingResetOtpSession>;
    if (!parsed?.email) return null;
    if (parsed.expiresAt) {
      const expMs = Date.parse(parsed.expiresAt);
      if (!Number.isNaN(expMs) && expMs <= Date.now()) {
        sessionStorage.removeItem(PENDING_RESET_OTP_STORAGE_KEY);
        return null;
      }
    }
    return {
      email: parsed.email,
      expiresAt: parsed.expiresAt ?? '',
      resendAvailableAt: typeof parsed.resendAvailableAt === 'number' ? parsed.resendAvailableAt : 0,
      message: typeof parsed.message === 'string' ? parsed.message : undefined,
      stayOnForgot: Boolean(parsed.stayOnForgot),
    };
  } catch {
    return null;
  }
}

function savePendingResetOtpSession(session: PendingResetOtpSession): void {
  try {
    sessionStorage.setItem(PENDING_RESET_OTP_STORAGE_KEY, JSON.stringify(session));
  } catch {
    // Ignore storage errors
  }
}

function clearPendingResetOtpSession(): void {
  try {
    sessionStorage.removeItem(PENDING_RESET_OTP_STORAGE_KEY);
  } catch {
    // Ignore storage errors
  }
}

function mergeUniqueById<T extends { id: string }>(existing: T[], incoming: T[]): T[] {
  const seen = new Set(existing.map((item) => item.id));
  const merged = [...existing];
  for (const item of incoming) {
    if (!seen.has(item.id)) {
      seen.add(item.id);
      merged.push(item);
    }
  }
  return merged;
}

interface LandingScreenProps {
  couple: Couple;
  currentUser: string | null;
  currentUserId: string | null;
  isAuthenticated: boolean;
  isDemoMode?: boolean;
  coupleHistory: CoupleHistorySummaryResponse[];
  contextGeneration: number;
  externalNotice?: string | null;
  externalAuthTransition?: LandingAuthTransition | null;
  onEnterApp: () => void;
  onEnterHistoryCouple: (coupleId: string) => void;
  onAuthenticated: (tokens: AuthTokenResponse, profile: CurrentProfileResponse | null) => Promise<boolean | void>;
  onRefreshCoupleState: () => Promise<void>;
  onEnterDemoMode: () => void;
  onLogout: () => Promise<void> | void;
  onLogoutAll: () => Promise<void> | void;
}

function FieldLabel({ children }: { children: string }) {
  return <label className="mb-1.5 block font-body text-xs font-bold text-secondary">{children}</label>;
}

function NoticeMessage({ notice }: { notice: Notice }) {
  if (!notice) return null;

  return (
    <p
      className={`rounded-xl px-3 py-2 text-xs font-semibold ${
        notice.tone === 'error'
          ? 'bg-error-container text-on-error-container'
          : 'bg-primary-container text-on-primary-container'
      }`}
    >
      {notice.text}
    </p>
  );
}

export default function LandingScreen({
  couple,
  currentUser,
  currentUserId,
  isAuthenticated,
  isDemoMode = false,
  coupleHistory,
  contextGeneration,
  externalNotice,
  externalAuthTransition,
  onEnterApp,
  onEnterHistoryCouple,
  onAuthenticated,
  onRefreshCoupleState,
  onEnterDemoMode,
  onLogout,
  onLogoutAll,
}: LandingScreenProps) {
  const isGuestDemo = isDemoMode || sessionManager.isDemoModeActive();
  const initialPendingOtp = !isAuthenticated && !isGuestDemo ? loadPendingOtpSession() : null;
  const initialPendingResetOtp = !isAuthenticated && !isGuestDemo ? loadPendingResetOtpSession() : null;

  const [authMode, setAuthMode] = useState<AuthMode>(() => {
    if (externalAuthTransition?.mode) return externalAuthTransition.mode;
    if (initialPendingResetOtp && !initialPendingResetOtp.stayOnForgot) return 'reset';
    if (initialPendingOtp && !initialPendingOtp.stayOnRegister) return 'verify';
    return 'connect';
  });
  const [notice, setNotice] = useState<Notice>(() => {
    if (externalAuthTransition?.text) {
      return { tone: externalAuthTransition.tone, text: externalAuthTransition.text };
    }
    if (externalNotice) {
      return { tone: 'error', text: externalNotice };
    }
    if (initialPendingResetOtp && !initialPendingResetOtp.stayOnForgot && initialPendingResetOtp.message) {
      return { tone: 'success', text: initialPendingResetOtp.message };
    }
    return null;
  });
  const [isSubmitting, setIsSubmitting] = useState(false);

  const [partnerAuraId, setPartnerAuraId] = useState('');
  const [inviteMessage, setInviteMessage] = useState('');
  const [auraPreview, setAuraPreview] = useState<AuraLookupResponse | null>(null);
  const [isLookingUpAura, setIsLookingUpAura] = useState(false);

  const [authLogin, setAuthLogin] = useState(() => externalAuthTransition?.prefillLogin ?? '');
  const [authPassword, setAuthPassword] = useState('');
  const [regUserName, setRegUserName] = useState('');
  const [regPassword, setRegPassword] = useState('');
  const [regDisplayName, setRegDisplayName] = useState('');
  const [regEmail, setRegEmail] = useState(initialPendingOtp?.email ?? '');
  const [verificationEmail, setVerificationEmail] = useState(initialPendingOtp?.email ?? '');
  const [verificationExpiresAt, setVerificationExpiresAt] = useState(initialPendingOtp?.expiresAt ?? '');
  const [otp, setOtp] = useState(['', '', '', '', '', '']);
  const [resendSeconds, setResendSeconds] = useState(() =>
    initialPendingOtp?.resendAvailableAt
      ? Math.max(0, Math.ceil((initialPendingOtp.resendAvailableAt - Date.now()) / 1000))
      : 0,
  );

  // Forgot & Reset Password States (isolated under aura_pending_reset_otp_v1)
  const [forgotEmail, setForgotEmail] = useState(initialPendingResetOtp?.email ?? '');
  const [resetEmail, setResetEmail] = useState(initialPendingResetOtp?.email ?? '');
  const [resetExpiresAt, setResetExpiresAt] = useState(initialPendingResetOtp?.expiresAt ?? '');
  const [resetCode, setResetCode] = useState('');
  const [resetNewPassword, setResetNewPassword] = useState('');
  const [resetConfirmPassword, setResetConfirmPassword] = useState('');
  const [showResetNewPassword, setShowResetNewPassword] = useState(false);
  const [showResetConfirmPassword, setShowResetConfirmPassword] = useState(false);
  const [resetResendSeconds, setResetResendSeconds] = useState(() =>
    initialPendingResetOtp?.resendAvailableAt
      ? Math.max(0, Math.ceil((initialPendingResetOtp.resendAvailableAt - Date.now()) / 1000))
      : 0,
  );

  const [invitationBox, setInvitationBox] = useState<'inbox' | 'sent'>('inbox');
  const [inboxInvitations, setInboxInvitations] = useState<CoupleInvitationSummaryResponse[]>([]);
  const [inboxPage, setInboxPage] = useState(1);
  const [inboxHasNext, setInboxHasNext] = useState(false);
  const [inboxTotal, setInboxTotal] = useState(0);
  const [sentInvitations, setSentInvitations] = useState<CoupleInvitationSummaryResponse[]>([]);
  const [sentPage, setSentPage] = useState(1);
  const [sentHasNext, setSentHasNext] = useState(false);
  const [sentTotal, setSentTotal] = useState(0);
  const [isLoadingMoreInvitations, setIsLoadingMoreInvitations] = useState(false);

  const [selectedInvitation, setSelectedInvitation] = useState<CoupleInvitationSummaryResponse | null>(null);
  const [isRelationshipDateOpen, setIsRelationshipDateOpen] = useState(false);
  const [relationshipDateMode, setRelationshipDateMode] = useState<'today' | 'custom'>('today');
  const [relationshipStartDate, setRelationshipStartDate] = useState('');
  const [relationshipModalError, setRelationshipModalError] = useState<string | null>(null);

  const [disconnectionRequest, setDisconnectionRequest] = useState<CoupleDisconnectionRequestResponse | null>(null);
  const [disconnectionStateError, setDisconnectionStateError] = useState<string | null>(null);
  const [disconnectionHistory, setDisconnectionHistory] = useState<CoupleDisconnectionRequestResponse[]>([]);
  const [disconnectionHistoryPage, setDisconnectionHistoryPage] = useState(1);
  const [disconnectionHistoryHasNext, setDisconnectionHistoryHasNext] = useState(false);
  const [disconnectionHistoryTotal, setDisconnectionHistoryTotal] = useState(0);
  const [isLoadingDisconnectionHistory, setIsLoadingDisconnectionHistory] = useState(false);
  const [disconnectionHistoryError, setDisconnectionHistoryError] = useState<string | null>(null);
  const [showDisconnectionHistory, setShowDisconnectionHistory] = useState(false);
  const [showAllCoupleHistory, setShowAllCoupleHistory] = useState(false);
  const [disconnectionReason, setDisconnectionReason] = useState('');
  const [partnerResponseReason, setPartnerResponseReason] = useState('');
  const [isDisconnectionSubmitting, setIsDisconnectionSubmitting] = useState(false);

  const otpRefs = useRef<Array<HTMLInputElement | null>>([]);
  const authSubmitLockRef = useRef(false);
  const lastAppliedTransitionNonceRef = useRef<number | null>(externalAuthTransition?.nonce ?? null);
  const acceptReqSeqRef = useRef(0);
  const disconnectionReqSeqRef = useRef(0);
  const inboxPageRef = useRef(inboxPage);
  inboxPageRef.current = inboxPage;
  const sentPageRef = useRef(sentPage);
  sentPageRef.current = sentPage;
  const today = getLocalDateOnlyToday();

  useEffect(() => {
    if (
      externalAuthTransition &&
      externalAuthTransition.nonce !== lastAppliedTransitionNonceRef.current
    ) {
      lastAppliedTransitionNonceRef.current = externalAuthTransition.nonce;
      setAuthMode(externalAuthTransition.mode);
      setAuthPassword('');
      if (externalAuthTransition.prefillLogin !== undefined) {
        setAuthLogin(externalAuthTransition.prefillLogin);
      }
      setNotice({
        tone: externalAuthTransition.tone,
        text: externalAuthTransition.text,
      });
    }
  }, [externalAuthTransition]);

  useEffect(() => {
    if (externalNotice && !externalAuthTransition) {
      setNotice({ tone: 'error', text: externalNotice });
    }
  }, [externalNotice, externalAuthTransition]);

  useEffect(() => {
    acceptReqSeqRef.current += 1;
    disconnectionReqSeqRef.current += 1;
    setInboxInvitations([]);
    setInboxPage(1);
    setInboxHasNext(false);
    setInboxTotal(0);
    setSentInvitations([]);
    setSentPage(1);
    setSentHasNext(false);
    setSentTotal(0);
    setDisconnectionRequest(null);
    setDisconnectionStateError(null);
    setDisconnectionHistory([]);
    setDisconnectionHistoryPage(1);
    setDisconnectionHistoryHasNext(false);
    setDisconnectionHistoryTotal(0);
    setDisconnectionHistoryError(null);
    setShowDisconnectionHistory(false);
    setShowAllCoupleHistory(false);
    setInviteMessage('');
    setAuraPreview(null);
    setIsSubmitting(false);
    setIsDisconnectionSubmitting(false);
    setIsRelationshipDateOpen(false);
    setSelectedInvitation(null);
    setRelationshipModalError(null);
  }, [contextGeneration, currentUserId]);

  useEffect(() => {
    if (isAuthenticated) {
      clearPendingOtpSession();
      clearPendingResetOtpSession();
      setAuthMode('connect');
    }
  }, [isAuthenticated]);

  useEffect(() => {
    if (!isGuestDemo) return;
    setResetResendSeconds(0);
    setAuthMode((current) => (current === 'forgot' || current === 'reset' ? 'connect' : current));
  }, [isGuestDemo]);

  const isResendCooldownActive = resendSeconds > 0;
  const isResetResendCooldownActive = resetResendSeconds > 0;

  useEffect(() => {
    if (!isResendCooldownActive) return;

    const timerId = window.setInterval(() => {
      setResendSeconds((prev) => Math.max(0, prev - 1));
    }, 1000);

    return () => window.clearInterval(timerId);
  }, [isResendCooldownActive]);

  useEffect(() => {
    if (isGuestDemo || !isResetResendCooldownActive) return;

    const timerId = window.setInterval(() => {
      setResetResendSeconds((prev) => Math.max(0, prev - 1));
    }, 1000);

    return () => window.clearInterval(timerId);
  }, [isGuestDemo, isResetResendCooldownActive]);

  useEffect(() => {
    if (authMode !== 'verify' || !verificationExpiresAt) return;

    const delay = new Date(verificationExpiresAt).getTime() - Date.now();
    if (delay <= 0) {
      clearPendingOtpSession();
      setNotice({
        tone: 'error',
        text: '[AUTH_EMAIL_OTP_EXPIRED] Mã xác nhận đã hết hạn. Hãy bấm gửi lại mã hoặc đăng ký lại.',
      });
      return;
    }

    const timeoutId = window.setTimeout(() => {
      clearPendingOtpSession();
      setNotice({
        tone: 'error',
        text: '[AUTH_EMAIL_OTP_EXPIRED] Mã xác nhận đã hết hạn. Hãy bấm gửi lại mã hoặc đăng ký lại.',
      });
    }, delay);

    return () => window.clearTimeout(timeoutId);
  }, [authMode, verificationExpiresAt]);

  useEffect(() => {
    if (isGuestDemo || authMode !== 'reset' || !resetExpiresAt) return;

    const delay = new Date(resetExpiresAt).getTime() - Date.now();
    if (delay <= 0) {
      clearPendingResetOtpSession();
      setNotice({
        tone: 'error',
        text: 'Mã xác nhận đã hết hiệu lực. Vui lòng bấm gửi lại mã mới để tiếp tục.',
      });
      return;
    }

    const timeoutId = window.setTimeout(() => {
      clearPendingResetOtpSession();
      setNotice({
        tone: 'error',
        text: 'Mã xác nhận đã hết hiệu lực. Vui lòng bấm gửi lại mã mới để tiếp tục.',
      });
    }, delay);

    return () => window.clearTimeout(timeoutId);
  }, [isGuestDemo, authMode, resetExpiresAt]);

  const fetchPagedInvitationBox = async (box: 'inbox' | 'sent', maxPage: number) => {
    const pages = Array.from({ length: Math.max(1, maxPage) }, (_, idx) => idx + 1);
    const results = await Promise.all(
      pages.map((pageNumber) =>
        invitationsApi.list({ box, status: 'Pending', pageNumber, pageSize: INVITATION_PAGE_SIZE }),
      ),
    );
    let combined: CoupleInvitationSummaryResponse[] = [];
    for (const res of results) {
      combined = mergeUniqueById(combined, res.items);
    }
    const last = results[results.length - 1];
    return {
      items: combined,
      pageNumber: last?.pageNumber ?? 1,
      hasNextPage: last?.hasNextPage ?? false,
      totalItems: last?.totalItems ?? combined.length,
    };
  };

  const loadInvitations = async () => {
    const gen = sessionManager.getGeneration();
    try {
      const [inbox, sent, currentCouple] = await Promise.all([
        fetchPagedInvitationBox('inbox', inboxPageRef.current),
        fetchPagedInvitationBox('sent', sentPageRef.current),
        couplesApi.getCurrent().catch((err) => {
          if (err instanceof ApiRequestError && err.status === 404) return null;
          throw err;
        }),
      ]);
      if (gen !== sessionManager.getGeneration()) return;
      setInboxInvitations(inbox.items);
      setInboxPage(inbox.pageNumber);
      setInboxHasNext(inbox.hasNextPage);
      setInboxTotal(inbox.totalItems);
      setSentInvitations(sent.items);
      setSentPage(sent.pageNumber);
      setSentHasNext(sent.hasNextPage);
      setSentTotal(sent.totalItems);

      if (currentCouple && currentCouple.status === 'Active' && !couple.isConnected) {
        await onRefreshCoupleState();
      }
    } catch (err) {
      if (isAbortError(err)) return;
      // Do not break landing UI on background poll
    }
  };

  const loadMoreInvitations = async (box: 'inbox' | 'sent') => {
    const gen = sessionManager.getGeneration();
    const nextPage = (box === 'inbox' ? inboxPage : sentPage) + 1;
    setIsLoadingMoreInvitations(true);
    try {
      const res = await invitationsApi.list({
        box,
        status: 'Pending',
        pageNumber: nextPage,
        pageSize: INVITATION_PAGE_SIZE,
      });
      if (gen !== sessionManager.getGeneration()) return;
      if (box === 'inbox') {
        setInboxInvitations((prev) => mergeUniqueById(prev, res.items));
        setInboxPage(res.pageNumber);
        setInboxHasNext(res.hasNextPage);
        setInboxTotal(res.totalItems);
      } else {
        setSentInvitations((prev) => mergeUniqueById(prev, res.items));
        setSentPage(res.pageNumber);
        setSentHasNext(res.hasNextPage);
        setSentTotal(res.totalItems);
      }
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể tải thêm lời mời.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoadingMoreInvitations(false);
      }
    }
  };

  useEffect(() => {
    if (!isAuthenticated || !currentUserId || couple.isConnected) return;

    void loadInvitations();
    const pollId = window.setInterval(() => void loadInvitations(), 15000);
    const unsubEvent = realtimeClient.subscribe((event) => {
      if (event.eventType === 'InvitationChanged') {
        void loadInvitations();
      }
    });
    const unsubReconnect = realtimeClient.onReconnected(() => {
      void loadInvitations();
    });
    const onFocusOrVisible = () => {
      if (document.visibilityState === 'visible') {
        void loadInvitations();
      }
    };
    window.addEventListener('focus', onFocusOrVisible);
    document.addEventListener('visibilitychange', onFocusOrVisible);

    return () => {
      window.clearInterval(pollId);
      unsubEvent();
      unsubReconnect();
      window.removeEventListener('focus', onFocusOrVisible);
      document.removeEventListener('visibilitychange', onFocusOrVisible);
    };
  }, [isAuthenticated, currentUserId, couple.isConnected, contextGeneration]);

  const loadDisconnectionState = async () => {
    if (!couple.coupleId) return;
    const gen = sessionManager.getGeneration();
    try {
      const req = await couplesApi.getCurrentDisconnectionRequest();
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionStateError(null);
      setDisconnectionRequest(req);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      if (err instanceof ApiRequestError && err.code === 'COUPLE_NOT_FOUND') {
        setDisconnectionStateError(null);
        setDisconnectionRequest(null);
        await onRefreshCoupleState();
        return;
      }
      if (err instanceof ApiRequestError && err.code === 'COUPLE_DISCONNECTION_REQUEST_NOT_FOUND') {
        setDisconnectionStateError(null);
        setDisconnectionRequest(null);
        return;
      }
      setDisconnectionStateError(
        formatApiErrorMessage(err, 'Không thể kiểm tra trạng thái yêu cầu hủy ghép đôi hiện tại.'),
      );
    }
  };

  const loadDisconnectionHistory = async (targetCoupleId: string, page = 1, append = false) => {
    const gen = sessionManager.getGeneration();
    setIsLoadingDisconnectionHistory(true);
    setDisconnectionHistoryError(null);
    try {
      const res = await couplesApi.getDisconnectionRequests(targetCoupleId, {
        pageNumber: page,
        pageSize: DISCONNECTION_HISTORY_PAGE_SIZE,
      });
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionHistory((prev) => (append ? mergeUniqueById(prev, res.items) : res.items));
      setDisconnectionHistoryPage(res.pageNumber);
      setDisconnectionHistoryHasNext(res.hasNextPage);
      setDisconnectionHistoryTotal(res.totalItems);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setDisconnectionHistoryError(
        formatApiErrorMessage(err, 'Không thể tải lịch sử yêu cầu hủy ghép đôi.'),
      );
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoadingDisconnectionHistory(false);
      }
    }
  };

  useEffect(() => {
    if (!isAuthenticated || !couple.isConnected || !couple.coupleId) {
      setDisconnectionRequest(null);
      setDisconnectionStateError(null);
      setDisconnectionHistory([]);
      setDisconnectionHistoryPage(1);
      setDisconnectionHistoryHasNext(false);
      setDisconnectionHistoryTotal(0);
      setDisconnectionHistoryError(null);
      setShowDisconnectionHistory(false);
      return;
    }

    void loadDisconnectionState();
    const pollId = window.setInterval(() => void loadDisconnectionState(), 15000);
    const unsubEvent = realtimeClient.subscribe((event) => {
      if (event.eventType === 'DisconnectionChanged') {
        void loadDisconnectionState();
        if (couple.coupleId) {
          void loadDisconnectionHistory(couple.coupleId, 1, false);
        }
      }
    });
    const unsubReconnect = realtimeClient.onReconnected(() => {
      void loadDisconnectionState();
    });

    return () => {
      window.clearInterval(pollId);
      unsubEvent();
      unsubReconnect();
    };
  }, [isAuthenticated, couple.isConnected, couple.coupleId, contextGeneration]);

  const selectMode = (mode: 'connect' | 'login' | 'register') => {
    setAuthMode(mode);
    setNotice(null);
  };

  const completeAuthentication = async (tokens: AuthTokenResponse, successText: string) => {
    sessionManager.setAuthSession(tokens);
    let profile: CurrentProfileResponse | null;
    try {
      profile = await profileApi.getMe().catch((err) => {
        if (err instanceof ApiRequestError && err.status === 403) {
          return null;
        }
        throw err;
      });
    } catch (err) {
      sessionManager.clearAuthSession();
      if (isAbortError(err)) {
        throw new Error('Yêu cầu tải hồ sơ tài khoản bị gián đoạn. Vui lòng thử lại.');
      }
      throw err;
    }

    clearPendingOtpSession();
    clearPendingResetOtpSession();
    const authenticated = await onAuthenticated(tokens, profile);
    if (authenticated === false) {
      return;
    }
    setNotice({ tone: 'success', text: successText });
    setAuthMode('connect');
  };

  const handleLookupAuraId = async () => {
    const normalized = partnerAuraId.trim().toUpperCase();
    if (!normalized) {
      setNotice({ tone: 'error', text: 'Hãy nhập Aura ID để tìm kiếm người ấy.' });
      return;
    }
    const gen = sessionManager.getGeneration();
    setIsLookingUpAura(true);
    setNotice(null);
    try {
      const found = await profileApi.lookupByAuraId(normalized);
      if (gen !== sessionManager.getGeneration()) return;
      setAuraPreview(found);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setAuraPreview(null);
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không tìm thấy Aura ID này.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLookingUpAura(false);
      }
    }
  };

  const handleCreateDisconnectionRequest = async () => {
    if (!isAuthenticated) return;
    const gen = sessionManager.getGeneration();
    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await couplesApi.createDisconnectionRequest(disconnectionReason);
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionStateError(null);
      setDisconnectionRequest(request);
      setDisconnectionReason('');
      setNotice({ tone: 'success', text: 'Đã gửi yêu cầu hủy ghép đôi. Người ấy sẽ nhận được yêu cầu phản hồi.' });
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Chưa thể gửi yêu cầu hủy ghép đôi.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsDisconnectionSubmitting(false);
      }
    }
  };

  const handleRespondToDisconnectionRequest = async (approve: boolean) => {
    if (!isAuthenticated || !disconnectionRequest) return;
    const gen = sessionManager.getGeneration();
    const authEpoch = sessionManager.getAuthEpoch();
    const reqId = ++disconnectionReqSeqRef.current;
    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await couplesApi.respondToDisconnectionRequest(
        disconnectionRequest.id,
        approve,
        partnerResponseReason,
      );
      if (authEpoch !== sessionManager.getAuthEpoch()) return;
      setDisconnectionStateError(null);
      setDisconnectionRequest(approve ? null : request);
      setPartnerResponseReason('');
      setIsDisconnectionSubmitting(false);
      if (approve) {
        setNotice({
          tone: 'success',
          text: 'Hai bạn đã xác nhận hủy ghép đôi. Dữ liệu cũ vẫn giữ ở chế độ Lịch sử (Chỉ đọc).',
        });
        if (gen === sessionManager.getGeneration()) {
          await onRefreshCoupleState();
        }
        return;
      }
      setNotice({ tone: 'success', text: 'Bạn đã gửi phản hồi từ chối. Couple vẫn đang hoạt động.' });
    } catch (err) {
      if (authEpoch !== sessionManager.getAuthEpoch() || isAbortError(err)) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Chưa thể gửi phản hồi hủy ghép đôi.') });
    } finally {
      if (disconnectionReqSeqRef.current === reqId) {
        setIsDisconnectionSubmitting(false);
      }
    }
  };

  const handleEscalateDisconnectionRequest = async () => {
    if (!isAuthenticated || !disconnectionRequest) return;
    const gen = sessionManager.getGeneration();
    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await couplesApi.escalateDisconnectionRequest(disconnectionRequest.id);
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionStateError(null);
      setDisconnectionRequest(request);
      setNotice({ tone: 'success', text: 'Đã chuyển yêu cầu sang Admin xem xét. Yêu cầu sẽ không tự hết hạn.' });
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Chưa thể chuyển yêu cầu sang Admin.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsDisconnectionSubmitting(false);
      }
    }
  };

  const handleWithdrawDisconnectionRequest = async () => {
    if (!isAuthenticated || !disconnectionRequest) return;
    const gen = sessionManager.getGeneration();
    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const updated = await couplesApi.withdrawDisconnectionRequest(disconnectionRequest.id);
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionStateError(null);
      setDisconnectionRequest(null);
      if (couple.coupleId) {
        void loadDisconnectionHistory(couple.coupleId);
      }
      setNotice({
        tone: 'success',
        text: `Đã rút yêu cầu hủy ghép đôi (${DISCONNECTION_STATUS_LABELS[updated.status] ?? updated.status}). Couple vẫn đang hoạt động.`,
      });
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể rút yêu cầu hủy ghép đôi.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsDisconnectionSubmitting(false);
      }
    }
  };

  const enterVerifyOtpScreen = (
    email: string,
    expiresAt: string,
    resendCooldownSec: number,
    bannerNotice: Notice = null,
  ) => {
    const normalizedCooldown = Math.max(0, resendCooldownSec);
    const resendAvailableAt = normalizedCooldown > 0 ? Date.now() + normalizedCooldown * 1000 : 0;
    savePendingOtpSession({
      email,
      expiresAt,
      resendAvailableAt,
      stayOnRegister: false,
    });
    setVerificationEmail(email);
    setVerificationExpiresAt(expiresAt);
    setOtp(['', '', '', '', '', '']);
    setResendSeconds(normalizedCooldown);
    setAuthMode('verify');
    setNotice(bannerNotice);
  };

  const handleOpenPendingOtpFromRegister = () => {
    const candidateEmail = regEmail.trim() || verificationEmail.trim();
    if (!candidateEmail || !/^\S+@\S+\.\S+$/.test(candidateEmail)) {
      setNotice({
        tone: 'error',
        text: 'Vui lòng nhập Gmail đã đăng ký vào ô Gmail ở trên rồi bấm nhập mã OTP.',
      });
      return;
    }

    const stored = loadPendingOtpSession();
    const normalizedCandidate = candidateEmail.toLowerCase();
    const matchesStored = Boolean(stored && stored.email.toLowerCase() === normalizedCandidate);
    const matchesInMemory = verificationEmail.trim().toLowerCase() === normalizedCandidate;
    const preservedExpiresAt =
      matchesStored && stored
        ? stored.expiresAt
        : matchesInMemory
          ? verificationExpiresAt
          : '';
    const preservedCooldown =
      matchesStored && stored
        ? Math.max(0, Math.ceil((stored.resendAvailableAt - Date.now()) / 1000))
        : matchesInMemory
          ? resendSeconds
          : 0;

    enterVerifyOtpScreen(candidateEmail, preservedExpiresAt, preservedCooldown, null);
  };

  const handleRegister = async (event: FormEvent) => {
    event.preventDefault();
    const email = regEmail.trim();

    if (!regUserName.trim() || !regPassword || !regDisplayName.trim() || !email) {
      setNotice({ tone: 'error', text: 'Vui lòng điền đầy đủ thông tin đăng ký.' });
      return;
    }

    if (!/^\S+@\S+\.\S+$/.test(email)) {
      setNotice({ tone: 'error', text: 'Gmail chưa đúng định dạng.' });
      return;
    }

    setIsSubmitting(true);
    setNotice(null);
    try {
      const dispatch = await authApi.register({
        email,
        userName: regUserName.trim(),
        password: regPassword,
        displayName: regDisplayName.trim(),
      });
      enterVerifyOtpScreen(dispatch.email, dispatch.verificationCodeExpiresAt, 60, null);
    } catch (err) {
      if (err instanceof ApiRequestError && err.code === 'AUTH_EMAIL_OTP_RESEND_TOO_SOON') {
        const stored = loadPendingOtpSession();
        const normalizedEmail = email.toLowerCase();
        const matchesStored = Boolean(stored && stored.email.toLowerCase() === normalizedEmail);
        const matchesInMemory = verificationEmail.trim().toLowerCase() === normalizedEmail;
        const preservedExpiresAt =
          matchesStored && stored
            ? stored.expiresAt
            : matchesInMemory
              ? verificationExpiresAt
              : '';
        const storedRemaining =
          matchesStored && stored && stored.resendAvailableAt > 0
            ? Math.max(0, Math.ceil((stored.resendAvailableAt - Date.now()) / 1000))
            : 0;
        const memoryRemaining = matchesInMemory && resendSeconds > 0 ? resendSeconds : 0;
        const effectiveCooldown =
          storedRemaining > 0 ? storedRemaining : memoryRemaining > 0 ? memoryRemaining : 60;

        enterVerifyOtpScreen(email, preservedExpiresAt, effectiveCooldown, {
          tone: 'error',
          text: formatApiErrorMessage(
            err,
            'Mã xác nhận đã được gửi tới email này trước đó. Hãy nhập mã 6 số hoặc đợi để gửi lại.',
          ),
        });
        return;
      }
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể tạo tài khoản.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleLogin = async (event: FormEvent) => {
    event.preventDefault();
    if (authSubmitLockRef.current || isSubmitting) return;
    if (!authLogin.trim() || !authPassword) {
      setNotice({ tone: 'error', text: 'Nhập tên đăng nhập hoặc Gmail và mật khẩu.' });
      return;
    }

    authSubmitLockRef.current = true;
    setIsSubmitting(true);
    setNotice(null);
    try {
      const tokens = await authApi.login({ login: authLogin.trim(), password: authPassword });
      await completeAuthentication(tokens, 'Đăng nhập thành công.');
    } catch (err) {
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể đăng nhập.') });
    } finally {
      authSubmitLockRef.current = false;
      setIsSubmitting(false);
    }
  };

  const handleOpenForgotPassword = () => {
    if (isGuestDemo) return;
    const candidate = authLogin.trim();
    if (candidate.includes('@')) {
      setForgotEmail(candidate);
    }
    setNotice(null);
    setAuthMode('forgot');
  };

  const handleForgotPassword = async (event: FormEvent) => {
    event.preventDefault();
    if (isDemoMode || sessionManager.isDemoModeActive()) return;
    if (authSubmitLockRef.current || isSubmitting) return;

    const email = forgotEmail.trim();
    if (!email) {
      setNotice({ tone: 'error', text: 'Vui lòng nhập email tài khoản của bạn.' });
      return;
    }
    if (!/^\S+@\S+\.\S+$/.test(email)) {
      setNotice({ tone: 'error', text: 'Email chưa đúng định dạng.' });
      return;
    }

    authSubmitLockRef.current = true;
    setIsSubmitting(true);
    setNotice(null);
    try {
      const dispatch = await authApi.forgotPassword({ email });
      const cooldownSec = Math.max(0, dispatch.resendCooldownSeconds ?? 60);
      const expiryMin = Math.max(1, dispatch.expiresInMinutes ?? 15);
      const expiresAt = new Date(Date.now() + expiryMin * 60_000).toISOString();
      const neutralMessage =
        dispatch.message ||
        'Nếu email hợp lệ và tài khoản đang hoạt động, mã đặt lại mật khẩu đã được gửi. Vui lòng kiểm tra hộp thư của bạn.';

      savePendingResetOtpSession({
        email,
        expiresAt,
        resendAvailableAt: cooldownSec > 0 ? Date.now() + cooldownSec * 1000 : 0,
        message: neutralMessage,
        stayOnForgot: false,
      });

      setResetEmail(email);
      setResetExpiresAt(expiresAt);
      setResetCode('');
      setResetNewPassword('');
      setResetConfirmPassword('');
      setShowResetNewPassword(false);
      setShowResetConfirmPassword(false);
      setResetResendSeconds(cooldownSec);
      setAuthMode('reset');
      setNotice({ tone: 'success', text: neutralMessage });
    } catch (err) {
      setNotice({
        tone: 'error',
        text: formatApiErrorMessage(err, 'Không thể gửi yêu cầu đặt lại mật khẩu.'),
      });
    } finally {
      authSubmitLockRef.current = false;
      setIsSubmitting(false);
    }
  };

  const handleResendResetCode = async () => {
    if (isDemoMode || sessionManager.isDemoModeActive()) return;
    if (resetResendSeconds > 0 || !resetEmail.trim() || authSubmitLockRef.current || isSubmitting) return;

    authSubmitLockRef.current = true;
    setIsSubmitting(true);
    setNotice(null);
    try {
      const email = resetEmail.trim();
      const dispatch = await authApi.forgotPassword({ email });
      const cooldownSec = Math.max(0, dispatch.resendCooldownSeconds ?? 60);
      const expiryMin = Math.max(1, dispatch.expiresInMinutes ?? 15);
      const expiresAt = new Date(Date.now() + expiryMin * 60_000).toISOString();
      const neutralMessage =
        dispatch.message ||
        'Nếu email hợp lệ và tài khoản đang hoạt động, mã đặt lại mật khẩu đã được gửi. Vui lòng kiểm tra hộp thư của bạn.';

      savePendingResetOtpSession({
        email,
        expiresAt,
        resendAvailableAt: cooldownSec > 0 ? Date.now() + cooldownSec * 1000 : 0,
        message: neutralMessage,
        stayOnForgot: false,
      });

      setResetExpiresAt(expiresAt);
      setResetCode('');
      setResetResendSeconds(cooldownSec);
      setNotice({ tone: 'success', text: neutralMessage });
    } catch (err) {
      if (err instanceof ApiRequestError && err.code === 'AUTH_PASSWORD_RESET_RESEND_TOO_SOON') {
        setResetResendSeconds(60);
        savePendingResetOtpSession({
          email: resetEmail,
          expiresAt: resetExpiresAt,
          resendAvailableAt: Date.now() + 60_000,
          stayOnForgot: false,
        });
      }
      setNotice({
        tone: 'error',
        text: formatApiErrorMessage(err, 'Không thể gửi lại mã đặt lại mật khẩu.'),
      });
    } finally {
      authSubmitLockRef.current = false;
      setIsSubmitting(false);
    }
  };

  const handleResetCodeChange = (rawValue: string) => {
    const cleaned = rawValue.trim().replace(/[^0-9]/g, '').slice(0, 6);
    setResetCode(cleaned);
  };

  const handleResetCodePaste = (event: ClipboardEvent<HTMLInputElement>) => {
    event.preventDefault();
    const pasted = event.clipboardData.getData('text').trim().replace(/[^0-9]/g, '').slice(0, 6);
    if (!pasted) return;
    setResetCode(pasted);
  };

  const handleResetPassword = async (event: FormEvent) => {
    event.preventDefault();
    if (isDemoMode || sessionManager.isDemoModeActive()) return;
    if (authSubmitLockRef.current || isSubmitting) return;

    const email = resetEmail.trim();
    const cleanCode = resetCode.trim().replace(/[^0-9]/g, '');

    if (!email) {
      setNotice({ tone: 'error', text: 'Không tìm thấy email cần khôi phục. Vui lòng nhập lại email.' });
      setAuthMode('forgot');
      return;
    }
    if (cleanCode.length !== 6) {
      setNotice({ tone: 'error', text: 'Vui lòng nhập đủ 6 chữ số mã xác nhận.' });
      return;
    }
    if (!resetNewPassword || !resetNewPassword.trim()) {
      setNotice({ tone: 'error', text: 'Mật khẩu mới không được để trống hoặc chỉ chứa khoảng trắng.' });
      return;
    }
    if (resetNewPassword.length < 8) {
      setNotice({ tone: 'error', text: 'Mật khẩu mới phải có ít nhất 8 ký tự.' });
      return;
    }
    if (resetNewPassword.length > 128) {
      setNotice({ tone: 'error', text: 'Mật khẩu mới không được vượt quá 128 ký tự.' });
      return;
    }
    if (resetNewPassword !== resetConfirmPassword) {
      setNotice({ tone: 'error', text: 'Xác nhận mật khẩu mới chưa khớp.' });
      return;
    }

    authSubmitLockRef.current = true;
    setIsSubmitting(true);
    setNotice(null);
    try {
      const res = await authApi.resetPassword({
        email,
        code: cleanCode,
        newPassword: resetNewPassword,
      });

      clearPendingResetOtpSession();
      setResetCode('');
      setResetNewPassword('');
      setResetConfirmPassword('');
      setShowResetNewPassword(false);
      setShowResetConfirmPassword(false);
      setResetExpiresAt('');
      setResetResendSeconds(0);
      setAuthLogin(email);
      setAuthPassword('');
      setAuthMode('login');
      setNotice({
        tone: 'success',
        text: res.message || 'Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại bằng mật khẩu mới.',
      });
    } catch (err) {
      if (
        err instanceof ApiRequestError &&
        (err.code === 'AUTH_PASSWORD_RESET_CODE_EXPIRED' || err.code === 'AUTH_PASSWORD_RESET_TOO_MANY_ATTEMPTS')
      ) {
        clearPendingResetOtpSession();
      }
      setNotice({
        tone: 'error',
        text: formatApiErrorMessage(err, 'Không thể đặt lại mật khẩu.'),
      });
    } finally {
      authSubmitLockRef.current = false;
      setIsSubmitting(false);
    }
  };

  const handleOtpChange = (index: number, value: string) => {
    const digit = value.replace(/\D/g, '').slice(-1);
    setOtp((current) => current.map((item, itemIndex) => (itemIndex === index ? digit : item)));
    if (digit && index < otpRefs.current.length - 1) otpRefs.current[index + 1]?.focus();
  };

  const handleOtpPaste = (event: ClipboardEvent<HTMLInputElement>) => {
    const digits = event.clipboardData.getData('text').replace(/\D/g, '').slice(0, 6);
    if (!digits) return;

    event.preventDefault();
    setOtp(Array.from({ length: 6 }, (_, index) => digits[index] ?? ''));
    otpRefs.current[Math.min(digits.length, 6) - 1]?.focus();
  };

  const handleVerifyEmail = async (event: FormEvent) => {
    event.preventDefault();
    const code = otp.join('');
    if (code.length !== 6) {
      setNotice({ tone: 'error', text: 'Nhập đủ 6 chữ số trong mã xác nhận.' });
      return;
    }

    setIsSubmitting(true);
    setNotice(null);
    try {
      const tokens = await authApi.verifyEmail({ email: verificationEmail, code });
      await completeAuthentication(tokens, 'Email đã được xác nhận. Hãy ghép Aura ID của hai bạn.');
    } catch (err) {
      if (
        err instanceof ApiRequestError &&
        (err.code === 'AUTH_EMAIL_OTP_EXPIRED' || err.code === 'AUTH_EMAIL_OTP_TOO_MANY_ATTEMPTS')
      ) {
        clearPendingOtpSession();
      }
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Mã xác nhận không hợp lệ.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleResendCode = async () => {
    if (resendSeconds > 0 || !verificationEmail) return;

    setIsSubmitting(true);
    setNotice(null);
    try {
      const dispatch = await authApi.resendVerification(verificationEmail);
      savePendingOtpSession({
        email: dispatch.email || verificationEmail,
        expiresAt: dispatch.verificationCodeExpiresAt,
        resendAvailableAt: Date.now() + 60_000,
        stayOnRegister: false,
      });
      setVerificationExpiresAt(dispatch.verificationCodeExpiresAt);
      setOtp(['', '', '', '', '', '']);
      setResendSeconds(60);
      otpRefs.current[0]?.focus();
      setNotice({ tone: 'success', text: 'Mã mới đã được gửi đến Gmail của bạn.' });
    } catch (err) {
      if (err instanceof ApiRequestError && err.code === 'AUTH_EMAIL_OTP_EXPIRED') {
        clearPendingOtpSession();
      } else if (err instanceof ApiRequestError && err.code === 'AUTH_EMAIL_OTP_RESEND_TOO_SOON') {
        setResendSeconds(60);
        savePendingOtpSession({
          email: verificationEmail,
          expiresAt: verificationExpiresAt,
          resendAvailableAt: Date.now() + 60_000,
          stayOnRegister: false,
        });
      }
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể gửi lại mã.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleSendInvitation = async (event: FormEvent) => {
    event.preventDefault();
    if (!isAuthenticated) {
      setNotice({ tone: 'error', text: 'Hãy đăng nhập và xác nhận email trước khi ghép đôi.' });
      setAuthMode('login');
      return;
    }
    if (!partnerAuraId.trim()) {
      setNotice({ tone: 'error', text: 'Nhập Aura ID của người ấy để gửi lời mời.' });
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsSubmitting(true);
    setNotice(null);
    try {
      await invitationsApi.send(partnerAuraId.trim().toUpperCase(), inviteMessage.trim() || null);
      if (gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'success', text: 'Lời mời đã được gửi. Aura sẽ cập nhật khi người ấy phản hồi.' });
      setPartnerAuraId('');
      setInviteMessage('');
      setAuraPreview(null);
      await loadInvitations();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể gửi lời mời.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsSubmitting(false);
      }
    }
  };

  const handleInvitationAction = async (
    invitation: CoupleInvitationSummaryResponse,
    action: 'accept' | 'reject' | 'cancel',
  ) => {
    if (action === 'accept') {
      setSelectedInvitation(invitation);
      setRelationshipDateMode('today');
      setRelationshipStartDate(today);
      setRelationshipModalError(null);
      setIsRelationshipDateOpen(true);
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsSubmitting(true);
    setNotice(null);
    try {
      if (action === 'reject') {
        await invitationsApi.reject(invitation.id);
        setInboxInvitations((current) => current.filter((item) => item.id !== invitation.id));
        setInboxTotal((total) => Math.max(0, total - 1));
        setNotice({ tone: 'success', text: 'Đã từ chối lời mời.' });
      } else {
        await invitationsApi.cancel(invitation.id);
        setSentInvitations((current) => current.filter((item) => item.id !== invitation.id));
        setSentTotal((total) => Math.max(0, total - 1));
        setNotice({ tone: 'success', text: 'Đã hủy lời mời đã gửi.' });
      }
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể xử lý lời mời.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsSubmitting(false);
      }
    }
  };

  const handleAcceptInvitation = async () => {
    if (!selectedInvitation) return;
    if (relationshipDateMode === 'custom') {
      if (!relationshipStartDate || relationshipStartDate > today) {
        setRelationshipModalError('Ngày bắt đầu yêu không thể ở tương lai.');
        return;
      }
    }

    const gen = sessionManager.getGeneration();
    const authEpoch = sessionManager.getAuthEpoch();
    const reqId = ++acceptReqSeqRef.current;
    const acceptedInvitationId = selectedInvitation.id;
    setIsSubmitting(true);
    setNotice(null);
    setRelationshipModalError(null);
    try {
      await invitationsApi.accept(
        acceptedInvitationId,
        relationshipDateMode === 'today' ? null : relationshipStartDate,
      );
      if (authEpoch !== sessionManager.getAuthEpoch()) return;
      setIsRelationshipDateOpen(false);
      setSelectedInvitation(null);
      setRelationshipModalError(null);
      setInboxInvitations((current) => current.filter((item) => item.id !== acceptedInvitationId));
      setInboxTotal((total) => Math.max(0, total - 1));
      setNotice({ tone: 'success', text: 'Hai bạn đã chính thức ghép đôi!' });
      setIsSubmitting(false);
      if (gen === sessionManager.getGeneration()) {
        await onRefreshCoupleState();
      }
    } catch (err) {
      if (authEpoch !== sessionManager.getAuthEpoch() || isAbortError(err)) return;
      setRelationshipModalError(formatApiErrorMessage(err, 'Không thể xác nhận ghép đôi.'));
    } finally {
      if (acceptReqSeqRef.current === reqId) {
        setIsSubmitting(false);
      }
    }
  };

  const copyAuraId = async () => {
    try {
      await navigator.clipboard.writeText(couple.id1);
      setNotice({ tone: 'success', text: 'Aura ID đã được sao chép.' });
    } catch {
      setNotice({ tone: 'error', text: 'Không thể sao chép Aura ID trên trình duyệt này.' });
    }
  };

  return (
    <div className="relative min-h-screen overflow-hidden bg-background px-5 py-8 font-body text-on-surface sm:px-8">
      <div
        className="pointer-events-none absolute inset-0 opacity-30"
        style={{
          backgroundImage: "url('/images/landing-hero-couple.svg')",
          backgroundSize: 'cover',
          backgroundPosition: 'center',
        }}
      />
      <div className="pointer-events-none absolute inset-0 bg-background/70" />

      <main className="relative mx-auto flex min-h-[calc(100vh-4rem)] max-w-2xl flex-col items-center justify-center">
        <Heart className="mb-8 h-12 w-12 text-primary" strokeWidth={1.8} />
        <section className="w-full rounded-[28px] border border-outline-variant/55 bg-white/85 p-6 shadow-[0_20px_60px_rgba(120,85,94,0.16)] backdrop-blur-md sm:p-9">
          <header className="mx-auto mb-7 max-w-lg text-center">
            <h1 className="font-headline text-3xl font-bold leading-tight text-primary sm:text-4xl">
              Cùng nhau viết tiếp câu chuyện tình yêu...
            </h1>
            <p className="mt-3 text-sm leading-relaxed text-on-surface-variant">
              Kết nối với nửa kia qua Mã ghép đôi hoặc tạo Tài khoản riêng để bắt đầu lưu giữ kỷ niệm vĩnh viễn.
            </p>
          </header>

          {!isAuthenticated &&
            authMode !== 'verify' &&
            authMode !== 'forgot' &&
            authMode !== 'reset' && (
            <div className="mb-7 grid grid-cols-3 rounded-full border border-outline-variant/35 bg-surface-container p-1">
              <button
                type="button"
                onClick={() => selectMode('connect')}
                className={`flex min-h-10 items-center justify-center gap-0.5 rounded-full px-1 text-[10px] font-bold transition sm:gap-1 sm:px-2 sm:text-xs cursor-pointer ${
                  authMode === 'connect' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
                }`}
              >
                <KeyRound className="h-3.5 w-3.5" />
                Mã Ghép Đôi
              </button>
              <button
                type="button"
                onClick={() => selectMode('login')}
                className={`flex min-h-10 items-center justify-center gap-0.5 rounded-full px-1 text-[10px] font-bold transition sm:gap-1 sm:px-2 sm:text-xs cursor-pointer ${
                  authMode === 'login' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
                }`}
              >
                <LogIn className="h-3.5 w-3.5" />
                Đăng Nhập
              </button>
              <button
                type="button"
                onClick={() => selectMode('register')}
                className={`flex min-h-10 items-center justify-center gap-0.5 rounded-full px-1 text-[10px] font-bold transition sm:gap-1 sm:px-2 sm:text-xs cursor-pointer ${
                  authMode === 'register' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
                }`}
              >
                <UserPlus className="h-3.5 w-3.5" />
                Đăng Ký
              </button>
            </div>
          )}

          <div className="rounded-2xl border border-outline-variant/35 bg-surface-container-low p-5 sm:p-6">
            <div key={authMode} className="auth-state-enter">
              {authMode === 'register' && (
                <form onSubmit={handleRegister} className="space-y-4" noValidate>
                  <div className="grid gap-4 sm:grid-cols-2">
                    <div>
                      <FieldLabel>Tên đăng ký</FieldLabel>
                      <div className="relative">
                        <User className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                        <input
                          value={regUserName}
                          onChange={(event) => setRegUserName(event.target.value)}
                          placeholder="Chọn tên đăng nhập"
                          className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                        />
                      </div>
                    </div>
                    <div>
                      <FieldLabel>Mật khẩu</FieldLabel>
                      <div className="relative">
                        <Lock className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                        <input
                          type="password"
                          maxLength={128}
                          value={regPassword}
                          onChange={(event) => setRegPassword(event.target.value)}
                          placeholder="Tối thiểu 8 ký tự"
                          className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                        />
                      </div>
                    </div>
                  </div>
                  <div>
                    <FieldLabel>Gmail của bạn</FieldLabel>
                    <div className="relative">
                      <Mail className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        type="email"
                        value={regEmail}
                        onChange={(event) => setRegEmail(event.target.value)}
                        placeholder="you@gmail.com"
                        className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                      />
                    </div>
                  </div>
                  <div>
                    <FieldLabel>Tên của bạn</FieldLabel>
                    <input
                      value={regDisplayName}
                      onChange={(event) => setRegDisplayName(event.target.value)}
                      placeholder="Ví dụ: Minh"
                      className="w-full rounded-full border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                    />
                  </div>
                  <NoticeMessage notice={notice} />
                  <button
                    disabled={isSubmitting}
                    type="submit"
                    className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65 cursor-pointer"
                  >
                    <Mail className="h-4 w-4" />
                    {isSubmitting ? 'Đang gửi mã...' : 'Tiếp tục xác nhận email'}
                  </button>
                  <div className="text-center">
                    <button
                      type="button"
                      onClick={handleOpenPendingOtpFromRegister}
                      className="text-xs font-bold text-primary underline-offset-4 hover:underline cursor-pointer"
                    >
                      Đã có mã xác nhận? Nhập OTP ngay
                    </button>
                  </div>
                </form>
              )}

              {authMode === 'verify' && (
                <form onSubmit={handleVerifyEmail} className="space-y-5 text-center">
                  <div>
                    <h2 className="font-headline text-2xl font-bold text-primary">Xác nhận email của bạn</h2>
                    <p className="mx-auto mt-2 max-w-sm text-sm leading-relaxed text-on-surface-variant">
                      Chúng mình đã gửi mã 6 số đến <strong className="font-bold text-primary">{verificationEmail}</strong>.
                    </p>
                  </div>
                  <div className="flex justify-center gap-2 sm:gap-3">
                    {otp.map((digit, index) => (
                      <input
                        key={index}
                        ref={(element) => {
                          otpRefs.current[index] = element;
                        }}
                        value={digit}
                        onChange={(event) => handleOtpChange(index, event.target.value)}
                        onPaste={handleOtpPaste}
                        onKeyDown={(event) => {
                          if (event.key === 'Backspace' && !otp[index] && index > 0) {
                            otpRefs.current[index - 1]?.focus();
                          }
                        }}
                        inputMode="numeric"
                        maxLength={1}
                        aria-label={`Chữ số ${index + 1} của mã xác nhận`}
                        className="h-12 w-10 rounded-xl border border-outline-variant bg-white text-center text-lg font-bold text-primary outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15 sm:h-14 sm:w-12"
                      />
                    ))}
                  </div>
                  <NoticeMessage notice={notice} />
                  <button
                    disabled={isSubmitting}
                    type="submit"
                    className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65 cursor-pointer"
                  >
                    <Check className="h-4 w-4" />
                    {isSubmitting ? 'Đang xác nhận...' : 'Xác nhận và vào Aura'}
                  </button>
                  <div className="flex flex-wrap items-center justify-center gap-x-5 gap-y-2 text-xs font-bold">
                    <button
                      type="button"
                      disabled={resendSeconds > 0 || isSubmitting}
                      onClick={() => void handleResendCode()}
                      className="text-primary disabled:text-outline cursor-pointer"
                    >
                      {resendSeconds > 0 ? `Gửi lại mã sau ${resendSeconds}s` : 'Gửi lại mã'}
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        if (verificationEmail) {
                          const current = loadPendingOtpSession();
                          savePendingOtpSession({
                            email: verificationEmail,
                            expiresAt: verificationExpiresAt,
                            resendAvailableAt:
                              resendSeconds > 0
                                ? Date.now() + resendSeconds * 1000
                                : current?.resendAvailableAt ?? 0,
                            stayOnRegister: true,
                          });
                        }
                        setRegEmail((prev) => prev || verificationEmail);
                        setAuthMode('register');
                        setNotice(null);
                      }}
                      className="flex items-center gap-1 text-on-surface-variant hover:text-primary cursor-pointer"
                    >
                      <ChevronLeft className="h-3.5 w-3.5" />
                      Quay lại chỉnh email
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        clearPendingOtpSession();
                        setVerificationEmail('');
                        setVerificationExpiresAt('');
                        setOtp(['', '', '', '', '', '']);
                        setResendSeconds(0);
                        setAuthMode('register');
                        setNotice(null);
                      }}
                      className="text-error/80 hover:text-error cursor-pointer"
                    >
                      Hủy phiên OTP
                    </button>
                  </div>
                </form>
              )}

              {authMode === 'login' && (
                <form onSubmit={handleLogin} className="space-y-4">
                  <div>
                    <FieldLabel>Tên đăng nhập hoặc Gmail</FieldLabel>
                    <div className="relative">
                      <User className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        value={authLogin}
                        onChange={(event) => setAuthLogin(event.target.value)}
                        placeholder="Nhập tên hoặc Gmail"
                        className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                      />
                    </div>
                  </div>
                  <div>
                    <div className="mb-1.5 flex items-center justify-between gap-2">
                      <label className="block font-body text-xs font-bold text-secondary">Mật khẩu</label>
                      <button
                        type="button"
                        disabled={isSubmitting}
                        onClick={handleOpenForgotPassword}
                        className="text-xs font-bold text-primary underline-offset-4 hover:underline disabled:opacity-50 cursor-pointer"
                      >
                        Quên mật khẩu?
                      </button>
                    </div>
                    <div className="relative">
                      <Lock className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        type="password"
                        autoComplete="current-password"
                        maxLength={128}
                        value={authPassword}
                        onChange={(event) => setAuthPassword(event.target.value)}
                        placeholder="Mật khẩu bảo mật"
                        className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                      />
                    </div>
                  </div>
                  <NoticeMessage notice={notice} />
                  <button
                    disabled={isSubmitting}
                    type="submit"
                    className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65 cursor-pointer"
                  >
                    <LogIn className="h-4 w-4" />
                    {isSubmitting ? 'Đang đăng nhập...' : 'Đăng Nhập'}
                  </button>
                </form>
              )}

              {authMode === 'forgot' && !isAuthenticated && (
                <form onSubmit={handleForgotPassword} className="space-y-4" noValidate>
                  <div className="text-center">
                    <h2 className="font-headline text-2xl font-bold text-primary">Quên mật khẩu</h2>
                    <p className="mx-auto mt-2 max-w-md text-sm leading-relaxed text-on-surface-variant">
                      Nhập email đã đăng ký tài khoản. Chúng mình sẽ gửi mã xác nhận 6 chữ số để bạn đặt lại mật khẩu
                      mới.
                    </p>
                  </div>
                  <div>
                    <FieldLabel>Email khôi phục mật khẩu</FieldLabel>
                    <div className="relative">
                      <Mail className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        id="forgot-password-email"
                        type="email"
                        autoComplete="email"
                        disabled={isSubmitting}
                        value={forgotEmail}
                        onChange={(event) => setForgotEmail(event.target.value)}
                        placeholder="you@gmail.com"
                        className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15 disabled:opacity-60"
                      />
                    </div>
                  </div>
                  <NoticeMessage notice={notice} />
                  <button
                    disabled={isSubmitting}
                    type="submit"
                    className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65 cursor-pointer"
                  >
                    <Mail className="h-4 w-4" />
                    {isSubmitting ? 'Đang gửi mã xác nhận...' : 'Gửi mã xác nhận'}
                  </button>
                  <div className="flex items-center justify-center pt-1">
                    <button
                      type="button"
                      disabled={isSubmitting}
                      onClick={() => {
                        setAuthMode('login');
                        setNotice(null);
                      }}
                      className="inline-flex items-center gap-1 text-xs font-bold text-on-surface-variant hover:text-primary disabled:opacity-50 cursor-pointer"
                    >
                      <ChevronLeft className="h-3.5 w-3.5" />
                      Quay lại đăng nhập
                    </button>
                  </div>
                </form>
              )}

              {authMode === 'reset' && !isAuthenticated && (
                <form onSubmit={handleResetPassword} className="space-y-4" noValidate>
                  <div className="text-center">
                    <h2 className="font-headline text-2xl font-bold text-primary">Đặt lại mật khẩu mới</h2>
                    <p className="mx-auto mt-1.5 max-w-md text-xs leading-relaxed text-on-surface-variant">
                      Đang khôi phục mật khẩu cho tài khoản{' '}
                      <strong className="font-bold text-primary break-all">{resetEmail}</strong>
                    </p>
                    <div className="mt-2.5 flex flex-wrap items-center justify-center gap-x-4 gap-y-1 text-xs font-bold">
                      <button
                        type="button"
                        disabled={isSubmitting}
                        onClick={() => {
                          if (resetEmail) {
                            const current = loadPendingResetOtpSession();
                            savePendingResetOtpSession({
                              email: resetEmail,
                              expiresAt: resetExpiresAt,
                              resendAvailableAt:
                                resetResendSeconds > 0
                                  ? Date.now() + resetResendSeconds * 1000
                                  : current?.resendAvailableAt ?? 0,
                              message: current?.message,
                              stayOnForgot: true,
                            });
                          }
                          setForgotEmail(resetEmail);
                          setResetCode('');
                          setResetNewPassword('');
                          setResetConfirmPassword('');
                          setShowResetNewPassword(false);
                          setShowResetConfirmPassword(false);
                          setAuthMode('forgot');
                          setNotice(null);
                        }}
                        className="text-primary underline-offset-4 hover:underline disabled:opacity-50 cursor-pointer"
                      >
                        Đổi email
                      </button>
                      <span className="text-outline-variant">•</span>
                      <button
                        type="button"
                        disabled={isSubmitting}
                        onClick={() => {
                          clearPendingResetOtpSession();
                          setResetCode('');
                          setResetNewPassword('');
                          setResetConfirmPassword('');
                          setShowResetNewPassword(false);
                          setShowResetConfirmPassword(false);
                          setResetExpiresAt('');
                          setResetResendSeconds(0);
                          setAuthMode('login');
                          setNotice(null);
                        }}
                        className="inline-flex items-center gap-1 text-on-surface-variant hover:text-primary disabled:opacity-50 cursor-pointer"
                      >
                        <ChevronLeft className="h-3.5 w-3.5" />
                        Quay lại đăng nhập
                      </button>
                    </div>
                  </div>

                  <div>
                    <FieldLabel>Mã xác nhận (6 chữ số)</FieldLabel>
                    <input
                      id="reset-password-otp"
                      type="text"
                      inputMode="numeric"
                      autoComplete="one-time-code"
                      disabled={isSubmitting}
                      value={resetCode}
                      onChange={(event) => handleResetCodeChange(event.target.value)}
                      onPaste={handleResetCodePaste}
                      placeholder="Nhập 6 chữ số từ email"
                      aria-label="Mã xác nhận OTP 6 chữ số"
                      className="w-full rounded-full border border-outline-variant bg-white px-5 py-3 text-center text-base font-bold tracking-[0.35em] text-primary placeholder:tracking-normal placeholder:font-normal outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15 disabled:opacity-60"
                    />
                  </div>

                  <div>
                    <FieldLabel>Mật khẩu mới</FieldLabel>
                    <div className="relative">
                      <Lock className="absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        id="reset-new-password"
                        type={showResetNewPassword ? 'text' : 'password'}
                        autoComplete="new-password"
                        maxLength={128}
                        disabled={isSubmitting}
                        value={resetNewPassword}
                        onChange={(event) => setResetNewPassword(event.target.value)}
                        placeholder="Tối thiểu 8 ký tự"
                        className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-11 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15 disabled:opacity-60"
                      />
                      <button
                        type="button"
                        disabled={isSubmitting}
                        onClick={() => setShowResetNewPassword((v) => !v)}
                        aria-label={showResetNewPassword ? 'Ẩn mật khẩu mới' : 'Hiện mật khẩu mới'}
                        className="absolute right-3.5 top-1/2 -translate-y-1/2 rounded-full p-1 text-outline hover:text-primary cursor-pointer"
                      >
                        {showResetNewPassword ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                      </button>
                    </div>
                  </div>

                  <div>
                    <FieldLabel>Xác nhận mật khẩu mới</FieldLabel>
                    <div className="relative">
                      <Lock className="absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        id="reset-confirm-password"
                        type={showResetConfirmPassword ? 'text' : 'password'}
                        autoComplete="new-password"
                        maxLength={128}
                        disabled={isSubmitting}
                        value={resetConfirmPassword}
                        onChange={(event) => setResetConfirmPassword(event.target.value)}
                        placeholder="Nhập lại mật khẩu mới"
                        className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-11 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15 disabled:opacity-60"
                      />
                      <button
                        type="button"
                        disabled={isSubmitting}
                        onClick={() => setShowResetConfirmPassword((v) => !v)}
                        aria-label={showResetConfirmPassword ? 'Ẩn xác nhận mật khẩu mới' : 'Hiện xác nhận mật khẩu mới'}
                        className="absolute right-3.5 top-1/2 -translate-y-1/2 rounded-full p-1 text-outline hover:text-primary cursor-pointer"
                      >
                        {showResetConfirmPassword ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                      </button>
                    </div>
                  </div>

                  <NoticeMessage notice={notice} />

                  <button
                    disabled={isSubmitting}
                    type="submit"
                    className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65 cursor-pointer"
                  >
                    <Check className="h-4 w-4" />
                    {isSubmitting ? 'Đang đặt lại mật khẩu...' : 'Xác nhận đặt lại mật khẩu'}
                  </button>

                  <div className="flex items-center justify-center pt-1 text-xs font-bold">
                    <button
                      type="button"
                      disabled={resetResendSeconds > 0 || isSubmitting}
                      onClick={() => void handleResendResetCode()}
                      className="text-primary hover:underline disabled:no-underline disabled:text-outline disabled:cursor-not-allowed cursor-pointer"
                    >
                      {resetResendSeconds > 0 ? `Gửi lại mã sau ${resetResendSeconds}s` : 'Gửi lại mã'}
                    </button>
                  </div>
                </form>
              )}

              {authMode === 'connect' && !isAuthenticated && (
                <div className="space-y-5">
                  <div className="text-center">
                    <h2 className="font-headline text-2xl font-bold text-primary">Kết nối hai Aura</h2>
                    <p className="mt-2 text-sm leading-relaxed text-on-surface-variant">
                      Đăng nhập hoặc xác nhận email để nhận Aura ID riêng và gửi lời mời ghép đôi.
                    </p>
                  </div>
                  <form onSubmit={handleSendInvitation} className="space-y-4">
                    <div className="flex items-center justify-between gap-4 border-b border-outline-variant/25 pb-4">
                      <div>
                        <p className="text-xs font-bold text-secondary">Aura ID của bạn</p>
                        <p className="mt-1 font-headline text-lg font-bold text-primary">
                          Xác nhận email để nhận Aura ID
                        </p>
                      </div>
                      <button
                        type="button"
                        onClick={() => void copyAuraId()}
                        disabled
                        className="flex h-9 w-9 items-center justify-center rounded-full border border-outline-variant bg-white text-primary transition hover:bg-primary-container disabled:cursor-not-allowed disabled:text-outline"
                        aria-label="Sao chép Aura ID"
                      >
                        <Copy className="h-4 w-4" />
                      </button>
                    </div>
                    <div>
                      <FieldLabel>Nhập Aura ID của người ấy</FieldLabel>
                      <div className="flex flex-col gap-3 sm:flex-row">
                        <div className="relative flex-1">
                          <KeyRound className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                          <input
                            value={partnerAuraId}
                            onChange={(event) => setPartnerAuraId(event.target.value.toUpperCase())}
                            placeholder="Ví dụ: AURA-8829"
                            className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                          />
                        </div>
                        <button
                          disabled={isSubmitting}
                          type="submit"
                          className="flex min-h-11 items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:opacity-65 cursor-pointer"
                        >
                          <Send className="h-4 w-4" />
                          Gửi lời mời
                        </button>
                      </div>
                    </div>
                  </form>
                  <NoticeMessage notice={notice} />
                </div>
              )}

              {authMode === 'connect' && isAuthenticated && !couple.isConnected && (
                <div className="space-y-5">
                  <div className="text-center">
                    <h2 className="font-headline text-2xl font-bold text-primary">
                      Chào {couple.name1 || currentUser}!
                    </h2>
                    <p className="mt-2 text-sm leading-relaxed text-on-surface-variant">
                      Gửi Aura ID của bạn cho người ấy, hoặc nhập ID của họ để bắt đầu ghép đôi.
                    </p>
                  </div>

                  <form onSubmit={handleSendInvitation} className="space-y-4">
                    <div className="flex items-center justify-between gap-4 rounded-xl border border-primary-container bg-white p-4">
                      <div>
                        <p className="text-xs font-bold text-secondary">Mã Ghép Đôi của bạn</p>
                        <p className="mt-1 font-headline text-lg font-bold text-primary">{couple.id1}</p>
                      </div>
                      <button
                        type="button"
                        onClick={() => void copyAuraId()}
                        className="flex h-10 w-10 items-center justify-center rounded-full border border-outline-variant bg-white text-primary transition hover:bg-primary-container cursor-pointer"
                        aria-label="Sao chép Aura ID"
                      >
                        <Copy className="h-4 w-4" />
                      </button>
                    </div>

                    <div>
                      <FieldLabel>ID kết nối của người ấy</FieldLabel>
                      <div className="flex flex-col gap-2 sm:flex-row">
                        <div className="relative flex-1">
                          <KeyRound className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                          <input
                            value={partnerAuraId}
                            onChange={(event) => {
                              setPartnerAuraId(event.target.value.toUpperCase());
                              setAuraPreview(null);
                            }}
                            placeholder="Ví dụ: AURA-8829"
                            className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                          />
                        </div>
                        <button
                          type="button"
                          disabled={isLookingUpAura}
                          onClick={() => void handleLookupAuraId()}
                          className="flex min-h-11 items-center justify-center gap-1.5 rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 disabled:opacity-60 cursor-pointer"
                        >
                          <Search className="h-3.5 w-3.5" />
                          Tìm
                        </button>
                        <button
                          disabled={isSubmitting}
                          type="submit"
                          className="flex min-h-11 items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:opacity-65 cursor-pointer"
                        >
                          <Send className="h-4 w-4" />
                          Gửi lời mời
                        </button>
                      </div>

                      {auraPreview && (
                        <div className="mt-2 flex items-center gap-3 rounded-xl border border-primary-container bg-white p-3">
                          <AuthImage
                            src={auraPreview.avatarUrl}
                            alt={auraPreview.displayName}
                            className="h-9 w-9 rounded-full object-cover shrink-0"
                            contextKey={`aura-preview-${contextGeneration}`}
                          />
                          <div className="min-w-0">
                            <p className="text-xs font-bold text-primary truncate">{auraPreview.displayName}</p>
                            <p className="text-[11px] text-on-surface-variant">{auraPreview.auraId}</p>
                          </div>
                        </div>
                      )}
                    </div>

                    <div>
                      <FieldLabel>Lời nhắn gửi kèm (tùy chọn, tối đa 200 ký tự)</FieldLabel>
                      <input
                        value={inviteMessage}
                        onChange={(event) => setInviteMessage(event.target.value)}
                        maxLength={200}
                        placeholder="Ví dụ: Kết nối Aura với mình nhé!"
                        className="w-full rounded-full border border-outline-variant bg-white px-4 py-2.5 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                      />
                    </div>
                  </form>

                  <NoticeMessage notice={notice} />

                  <div className="border-t border-outline-variant/25 pt-4 space-y-3">
                    <div className="flex items-center justify-between">
                      <p className="text-xs font-bold text-secondary">Lời mời ghép đôi</p>
                      <div className="flex gap-1 rounded-full bg-white p-0.5 border border-outline-variant/30">
                        <button
                          type="button"
                          onClick={() => setInvitationBox('inbox')}
                          className={`px-3 py-1 rounded-full text-[11px] font-bold cursor-pointer ${
                            invitationBox === 'inbox' ? 'bg-primary text-on-primary' : 'text-on-surface-variant'
                          }`}
                        >
                          Nhận ({Math.max(inboxTotal, inboxInvitations.length)})
                        </button>
                        <button
                          type="button"
                          onClick={() => setInvitationBox('sent')}
                          className={`px-3 py-1 rounded-full text-[11px] font-bold cursor-pointer ${
                            invitationBox === 'sent' ? 'bg-primary text-on-primary' : 'text-on-surface-variant'
                          }`}
                        >
                          Đã gửi ({Math.max(sentTotal, sentInvitations.length)})
                        </button>
                      </div>
                    </div>

                    {invitationBox === 'inbox' ? (
                      inboxInvitations.length === 0 ? (
                        <p className="text-sm text-on-surface-variant">Chưa có lời mời đến mới.</p>
                      ) : (
                        <div className="space-y-3">
                          {inboxInvitations.map((invitation) => (
                            <article key={invitation.id} className="rounded-xl border border-primary-container bg-white p-4">
                              <p className="text-sm font-bold text-primary">
                                {invitation.senderDisplayName ?? 'Một Aura đang chờ bạn'}
                              </p>
                              <p className="mt-1 text-xs text-on-surface-variant">
                                Hết hạn lúc {formatUtcDateTime(invitation.expiresAt)}
                              </p>
                              {invitation.message && (
                                <p className="mt-2 rounded-lg bg-surface-container-low px-3 py-2 text-xs italic text-on-surface">
                                  “{invitation.message}”
                                </p>
                              )}
                              <div className="mt-3 flex gap-2">
                                <button
                                  type="button"
                                  disabled={isSubmitting}
                                  onClick={() => void handleInvitationAction(invitation, 'accept')}
                                  className="flex-1 rounded-full bg-primary px-3 py-2 text-xs font-bold text-on-primary disabled:opacity-65 cursor-pointer"
                                >
                                  Đồng ý
                                </button>
                                <button
                                  type="button"
                                  disabled={isSubmitting}
                                  onClick={() => void handleInvitationAction(invitation, 'reject')}
                                  className="flex-1 rounded-full border border-outline-variant bg-white px-3 py-2 text-xs font-bold text-on-surface-variant disabled:opacity-65 cursor-pointer"
                                >
                                  Từ chối
                                </button>
                              </div>
                            </article>
                          ))}
                          {inboxHasNext && (
                            <button
                              type="button"
                              disabled={isLoadingMoreInvitations}
                              onClick={() => void loadMoreInvitations('inbox')}
                              className="w-full rounded-full border border-outline-variant bg-white py-2 text-xs font-bold text-primary hover:bg-primary-container/20 disabled:opacity-50 cursor-pointer"
                            >
                              {isLoadingMoreInvitations
                                ? 'Đang tải thêm...'
                                : `Xem thêm lời mời nhận (${inboxInvitations.length}/${inboxTotal})`}
                            </button>
                          )}
                        </div>
                      )
                    ) : sentInvitations.length === 0 ? (
                      <p className="text-sm text-on-surface-variant">Bạn chưa gửi lời mời nào đang chờ.</p>
                    ) : (
                      <div className="space-y-3">
                        {sentInvitations.map((invitation) => (
                          <article key={invitation.id} className="rounded-xl border border-outline-variant/40 bg-white p-4 flex items-center justify-between gap-3">
                            <div className="min-w-0 flex-1">
                              <p className="text-sm font-bold text-primary">
                                Tới: {invitation.receiverDisplayName ?? invitation.receiverAuraId}
                              </p>
                              <p className="mt-0.5 text-xs text-on-surface-variant">
                                {invitation.receiverAuraId} • Hết hạn {formatUtcDateTime(invitation.expiresAt)}
                              </p>
                              {invitation.message && (
                                <p
                                  className="mt-1.5 text-xs italic text-on-surface truncate"
                                  title={invitation.message}
                                >
                                  Lời nhắn: “{invitation.message}”
                                </p>
                              )}
                            </div>
                            <button
                              type="button"
                              disabled={isSubmitting}
                              onClick={() => void handleInvitationAction(invitation, 'cancel')}
                              className="rounded-full border border-error/30 bg-error-container/30 px-3 py-1.5 text-xs font-bold text-on-error-container hover:bg-error-container disabled:opacity-60 cursor-pointer"
                            >
                              Hủy lời mời
                            </button>
                          </article>
                        ))}
                        {sentHasNext && (
                          <button
                            type="button"
                            disabled={isLoadingMoreInvitations}
                            onClick={() => void loadMoreInvitations('sent')}
                            className="w-full rounded-full border border-outline-variant bg-white py-2 text-xs font-bold text-primary hover:bg-primary-container/20 disabled:opacity-50 cursor-pointer"
                          >
                            {isLoadingMoreInvitations
                              ? 'Đang tải thêm...'
                              : `Xem thêm lời mời đã gửi (${sentInvitations.length}/${sentTotal})`}
                          </button>
                        )}
                      </div>
                    )}
                  </div>

                  {coupleHistory.length > 0 && (
                    <div className="border-t border-outline-variant/25 pt-4 space-y-2">
                      <p className="text-xs font-bold text-secondary flex items-center gap-1.5">
                        <History className="h-3.5 w-3.5" /> Lịch sử cặp đôi trước đây ({coupleHistory.length})
                      </p>
                      <div className="space-y-2">
                        {(showAllCoupleHistory ? coupleHistory : coupleHistory.slice(0, 3)).map((item) => (
                          <div
                            key={item.id}
                            className="flex items-center justify-between gap-2 rounded-xl border border-outline-variant/30 bg-white p-3"
                          >
                            <div className="min-w-0">
                              <p className="text-xs font-bold text-primary truncate">
                                {item.members.map((m) => m.displayName).join(' & ')}
                              </p>
                              <p className="text-[11px] text-on-surface-variant">
                                {formatDateOnlyDisplay(item.relationshipStartDate)} • {item.daysTogether} ngày • {item.status}
                              </p>
                            </div>
                            <button
                              type="button"
                              onClick={() => onEnterHistoryCouple(item.id)}
                              className="rounded-full border border-primary/30 px-3 py-1.5 text-xs font-bold text-primary hover:bg-primary-container/30 cursor-pointer shrink-0"
                            >
                              Xem lịch sử
                            </button>
                          </div>
                        ))}
                        {coupleHistory.length > 3 && (
                          <button
                            type="button"
                            onClick={() => setShowAllCoupleHistory((prev) => !prev)}
                            className="w-full rounded-full border border-outline-variant bg-white py-1.5 text-xs font-bold text-primary hover:bg-primary-container/20 cursor-pointer"
                          >
                            {showAllCoupleHistory
                              ? 'Thu gọn lịch sử cặp đôi'
                              : `Xem thêm ${coupleHistory.length - 3} cặp đôi cũ`}
                          </button>
                        )}
                      </div>
                    </div>
                  )}

                  <div className="grid gap-3 sm:grid-cols-2">
                    <button
                      type="button"
                      onClick={onEnterApp}
                      className="flex min-h-11 items-center justify-center rounded-full border border-primary bg-white px-5 py-3 text-sm font-bold text-primary transition hover:bg-primary-container cursor-pointer"
                    >
                      Tiến vào Dashboard (Chờ ghép đôi)
                    </button>
                    <button
                      type="button"
                      onClick={() => void onLogout()}
                      className="flex min-h-11 items-center justify-center gap-2 rounded-full border border-outline-variant bg-white px-5 py-3 text-sm font-bold text-on-surface-variant transition hover:text-primary cursor-pointer"
                    >
                      <LogOut className="h-4 w-4" />
                      Đăng xuất tài khoản
                    </button>
                  </div>
                </div>
              )}

              {authMode === 'connect' && isAuthenticated && couple.isConnected && (
                <div className="space-y-6">
                  <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-full bg-primary-container text-primary">
                    <Heart className="h-7 w-7 fill-primary/20" />
                  </div>
                  <div className="text-center">
                    <h2 className="font-headline text-2xl font-bold text-primary">
                      Không gian của hai bạn đang hoạt động
                    </h2>
                    <p className="mt-2 text-sm leading-relaxed text-on-surface-variant">
                      {couple.name1} và {couple.name2 || 'người ấy'} vẫn đang kết nối ({couple.daysTogether ?? 1} ngày). Việc quay về trang này không tự hủy ghép đôi.
                    </p>
                  </div>

                  <NoticeMessage notice={notice} />

                  <button
                    type="button"
                    onClick={onEnterApp}
                    className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 cursor-pointer"
                  >
                    <Heart className="h-4 w-4" />
                    Vào Dashboard của Chúng Mình
                  </button>

                  <section className="rounded-2xl border border-error/25 bg-error-container/20 p-4 text-left space-y-3">
                    <div className="flex items-center justify-between gap-2">
                      <div>
                        <h3 className="font-headline text-lg font-bold text-primary">Hủy ghép đôi</h3>
                        <p className="mt-0.5 text-xs leading-relaxed text-on-surface-variant">
                          Yêu cầu chỉ có hiệu lực khi người ấy hoặc Admin chấp thuận. Lý do tối thiểu 10 ký tự.
                        </p>
                      </div>
                      {couple.coupleId && (
                        <button
                          type="button"
                          onClick={() => {
                            const next = !showDisconnectionHistory;
                            setShowDisconnectionHistory(next);
                            if (next && couple.coupleId) {
                              void loadDisconnectionHistory(couple.coupleId);
                            }
                          }}
                          className="inline-flex items-center gap-1 rounded-full border border-outline-variant bg-white px-3 py-1 text-[11px] font-bold text-secondary hover:text-primary cursor-pointer shrink-0"
                        >
                          <History className="h-3 w-3" />
                          Lịch sử đơn
                        </button>
                      )}
                    </div>

                    {disconnectionStateError && (
                      <div
                        role="alert"
                        className="rounded-xl border border-amber-300 bg-amber-50 px-3.5 py-2.5 text-xs font-semibold text-amber-900 flex items-center justify-between gap-2"
                      >
                        <span>{disconnectionStateError}</span>
                        <button
                          type="button"
                          onClick={() => void loadDisconnectionState()}
                          className="underline font-bold shrink-0 cursor-pointer hover:text-primary"
                        >
                          Thử lại
                        </button>
                      </div>
                    )}

                    {!disconnectionRequest && (
                      <div className="space-y-3">
                        <label className="block text-xs font-bold text-secondary" htmlFor="disconnection-request-reason">
                          Lý do yêu cầu (tối thiểu 10 ký tự)
                        </label>
                        <textarea
                          id="disconnection-request-reason"
                          value={disconnectionReason}
                          onChange={(event) => setDisconnectionReason(event.target.value)}
                          rows={3}
                          className="w-full rounded-xl border border-outline-variant bg-white px-3 py-2 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                          placeholder="Hãy nói rõ lý do để người ấy xem xét (ít nhất 10 ký tự)."
                        />
                        <button
                          type="button"
                          disabled={isDisconnectionSubmitting}
                          onClick={() => void handleCreateDisconnectionRequest()}
                          className="flex min-h-11 w-full items-center justify-center rounded-full border border-primary bg-white px-5 py-3 text-sm font-bold text-primary transition hover:bg-primary-container disabled:opacity-65 cursor-pointer"
                        >
                          Gửi yêu cầu hủy ghép đôi
                        </button>
                      </div>
                    )}

                    {disconnectionRequest && (
                      <div className="space-y-3 rounded-xl border border-outline-variant/35 bg-white p-4">
                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <p className="text-xs font-bold text-secondary">
                            {DISCONNECTION_STATUS_LABELS[disconnectionRequest.status] ?? disconnectionRequest.status}
                          </p>
                          <span className="rounded-full bg-surface-container px-2.5 py-0.5 text-[10px] font-bold text-on-surface-variant">
                            {disconnectionRequest.status}
                          </span>
                        </div>

                        <p className="text-sm text-on-surface">
                          <strong>{disconnectionRequest.requestedByDisplayName}</strong>: {disconnectionRequest.requestReason}
                        </p>

                        <div className="rounded-lg bg-surface-container-low p-2.5 text-[11px] text-on-surface-variant space-y-1">
                          {disconnectionRequest.partnerDeadlineAt && (
                            <p className="flex items-center gap-1.5">
                              <Clock className="h-3.5 w-3.5 text-primary shrink-0" />
                              Hạn phản hồi của người ấy (72 giờ):{' '}
                              <strong>{formatUtcDateTime(disconnectionRequest.partnerDeadlineAt)}</strong>
                            </p>
                          )}
                          <p className="flex items-center gap-1.5">
                            <Clock className="h-3.5 w-3.5 text-secondary shrink-0" />
                            Hết hạn yêu cầu:{' '}
                            <strong>
                              {disconnectionRequest.expiresAt
                                ? formatUtcDateTime(disconnectionRequest.expiresAt)
                                : 'Không tự hết hạn (Đang chờ Admin)'}
                            </strong>
                          </p>
                        </div>

                        {disconnectionRequest.partnerReason && (
                          <p className="text-xs text-on-surface-variant">
                            Phản hồi của người ấy: <strong>{disconnectionRequest.partnerReason}</strong>
                          </p>
                        )}
                        {disconnectionRequest.adminDecisionReason && (
                          <p className="text-xs text-on-surface-variant">
                            Quyết định của Admin: <strong>{disconnectionRequest.adminDecisionReason}</strong>
                          </p>
                        )}

                        {currentUserId === disconnectionRequest.requestedByUserId && (
                          <div className="space-y-2 pt-1">
                            {disconnectionRequest.canEscalate ? (
                              <button
                                type="button"
                                disabled={isDisconnectionSubmitting}
                                onClick={() => void handleEscalateDisconnectionRequest()}
                                className="min-h-10 w-full rounded-full border border-primary bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 disabled:opacity-65 cursor-pointer"
                              >
                                Gửi Admin xem xét (Escalate)
                              </button>
                            ) : disconnectionRequest.status === 'PendingPartnerApproval' ? (
                              <p className="text-[11px] text-on-surface-variant italic">
                                Chưa thể gửi Admin cho đến khi người ấy từ chối hoặc quá hạn phản hồi 72 giờ.
                              </p>
                            ) : null}

                            {disconnectionRequest.canWithdraw && (
                              <button
                                type="button"
                                disabled={isDisconnectionSubmitting}
                                onClick={() => void handleWithdrawDisconnectionRequest()}
                                className="flex min-h-10 w-full items-center justify-center gap-1.5 rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-bold text-on-surface-variant hover:text-primary disabled:opacity-65 cursor-pointer"
                              >
                                <RotateCcw className="h-3.5 w-3.5" />
                                Rút lại yêu cầu hủy ghép đôi (Withdraw)
                              </button>
                            )}
                          </div>
                        )}

                        {currentUserId !== disconnectionRequest.requestedByUserId &&
                          disconnectionRequest.status === 'PendingPartnerApproval' && (
                            <div className="space-y-3 pt-1">
                              <label className="block text-xs font-bold text-secondary" htmlFor="disconnection-response-reason">
                                Lý do phản hồi (tối thiểu 10 ký tự)
                              </label>
                              <textarea
                                id="disconnection-response-reason"
                                value={partnerResponseReason}
                                onChange={(event) => setPartnerResponseReason(event.target.value)}
                                rows={3}
                                className="w-full rounded-xl border border-outline-variant bg-white px-3 py-2 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                                placeholder="Hãy nêu lý do đồng ý hoặc không đồng ý (ít nhất 10 ký tự)."
                              />
                              <div className="grid gap-2 sm:grid-cols-2">
                                <button
                                  type="button"
                                  disabled={isDisconnectionSubmitting}
                                  onClick={() => void handleRespondToDisconnectionRequest(true)}
                                  className="min-h-11 rounded-full bg-primary px-4 py-2 text-sm font-bold text-on-primary disabled:opacity-65 cursor-pointer"
                                >
                                  Đồng ý hủy ghép đôi
                                </button>
                                <button
                                  type="button"
                                  disabled={isDisconnectionSubmitting}
                                  onClick={() => void handleRespondToDisconnectionRequest(false)}
                                  className="min-h-11 rounded-full border border-outline-variant bg-white px-4 py-2 text-sm font-bold text-on-surface-variant disabled:opacity-65 cursor-pointer"
                                >
                                  Không đồng ý
                                </button>
                              </div>
                            </div>
                          )}
                      </div>
                    )}

                    {showDisconnectionHistory && (
                      <div className="rounded-xl border border-outline-variant/30 bg-white p-3 space-y-2">
                        <div className="flex items-center justify-between gap-2">
                          <p className="text-xs font-bold text-secondary">
                            Lịch sử yêu cầu của couple này
                            {disconnectionHistoryTotal > 0 ? ` (${disconnectionHistory.length}/${disconnectionHistoryTotal})` : ''}
                          </p>
                          {couple.coupleId && (
                            <button
                              type="button"
                              disabled={isLoadingDisconnectionHistory}
                              onClick={() => void loadDisconnectionHistory(couple.coupleId!, 1, false)}
                              className="text-[11px] font-bold text-primary hover:underline disabled:opacity-50 cursor-pointer"
                            >
                              {isLoadingDisconnectionHistory ? 'Đang tải...' : 'Tải lại'}
                            </button>
                          )}
                        </div>
                        {disconnectionHistoryError && (
                          <div className="rounded-lg bg-error-container px-3 py-2 text-[11px] font-semibold text-on-error-container flex items-center justify-between gap-2">
                            <span>{disconnectionHistoryError}</span>
                            {couple.coupleId && (
                              <button
                                type="button"
                                onClick={() => void loadDisconnectionHistory(couple.coupleId!, 1, false)}
                                className="underline font-bold shrink-0 cursor-pointer"
                              >
                                Thử lại
                              </button>
                            )}
                          </div>
                        )}
                        {disconnectionHistory.length === 0 ? (
                          !disconnectionHistoryError && (
                            <p className="text-xs text-on-surface-variant">
                              {isLoadingDisconnectionHistory
                                ? 'Đang tải lịch sử yêu cầu...'
                                : 'Chưa có lịch sử yêu cầu nào.'}
                            </p>
                          )
                        ) : (
                          <>
                            {disconnectionHistory.map((item) => (
                              <div key={item.id} className="border-b last:border-b-0 border-outline-variant/20 pb-2 text-xs">
                                <p className="font-bold text-primary">
                                  {DISCONNECTION_STATUS_LABELS[item.status] ?? item.status} • {formatUtcDateTime(item.createdAt)}
                                </p>
                                <p className="text-on-surface-variant">{item.requestedByDisplayName}: {item.requestReason}</p>
                              </div>
                            ))}
                            {disconnectionHistoryHasNext && couple.coupleId && (
                              <button
                                type="button"
                                disabled={isLoadingDisconnectionHistory}
                                onClick={() =>
                                  void loadDisconnectionHistory(couple.coupleId!, disconnectionHistoryPage + 1, true)
                                }
                                className="w-full rounded-full border border-outline-variant py-1.5 text-xs font-bold text-primary hover:bg-primary-container/20 disabled:opacity-50 cursor-pointer"
                              >
                                {isLoadingDisconnectionHistory ? 'Đang tải thêm...' : 'Xem thêm lịch sử đơn'}
                              </button>
                            )}
                          </>
                        )}
                      </div>
                    )}
                  </section>

                  <div className="flex flex-wrap items-center justify-center gap-4">
                    <button
                      type="button"
                      onClick={() => void onLogout()}
                      className="flex min-h-10 items-center justify-center gap-2 text-sm font-bold text-on-surface-variant transition hover:text-primary cursor-pointer"
                    >
                      <LogOut className="h-4 w-4" />
                      Đăng xuất tài khoản
                    </button>
                    <button
                      type="button"
                      onClick={() => void onLogoutAll()}
                      className="flex min-h-10 items-center justify-center gap-2 text-xs font-bold text-error/80 transition hover:text-error cursor-pointer"
                    >
                      Đăng xuất tất cả thiết bị
                    </button>
                  </div>
                </div>
              )}
            </div>
          </div>
        </section>

        {!isAuthenticated && (
          <button
            type="button"
            onClick={onEnterDemoMode}
            className="mt-5 text-sm font-bold text-primary underline-offset-4 hover:underline cursor-pointer"
          >
            Vào thử Dashboard (Chế độ xem)
          </button>
        )}
      </main>

      {isRelationshipDateOpen && (
        <div className="fixed inset-0 z-30 flex items-center justify-center bg-primary/25 p-5 backdrop-blur-sm">
          <section
            role="dialog"
            aria-modal="true"
            aria-labelledby="relationship-date-title"
            className="w-full max-w-md rounded-2xl border border-outline-variant/55 bg-white p-6 shadow-2xl"
          >
            <div className="flex items-start justify-between gap-4">
              <div>
                <h2 id="relationship-date-title" className="font-headline text-2xl font-bold text-primary">
                  Ngày bắt đầu câu chuyện
                </h2>
                <p className="mt-1 text-sm text-on-surface-variant">
                  Hai bạn có thể bắt đầu từ hôm nay hoặc lưu lại ngày đã yêu từ trước.
                </p>
              </div>
              <button
                type="button"
                onClick={() => {
                  setIsRelationshipDateOpen(false);
                  setSelectedInvitation(null);
                  setRelationshipModalError(null);
                }}
                className="text-outline hover:text-primary cursor-pointer"
                aria-label="Đóng"
              >
                <X className="h-5 w-5" />
              </button>
            </div>
            <div className="mt-5 space-y-3">
              <button
                type="button"
                onClick={() => {
                  setRelationshipDateMode('today');
                  setRelationshipModalError(null);
                }}
                className={`flex w-full items-center gap-3 rounded-xl border p-4 text-left text-sm font-bold cursor-pointer ${
                  relationshipDateMode === 'today'
                    ? 'border-primary bg-primary-container text-on-primary-container'
                    : 'border-outline-variant text-on-surface-variant'
                }`}
              >
                <span className="flex h-5 w-5 items-center justify-center rounded-full border border-current">
                  {relationshipDateMode === 'today' && <span className="h-2.5 w-2.5 rounded-full bg-current" />}
                </span>
                Từ hôm nay
              </button>
              <button
                type="button"
                onClick={() => {
                  setRelationshipDateMode('custom');
                  setRelationshipModalError(null);
                }}
                className={`flex w-full items-center gap-3 rounded-xl border p-4 text-left text-sm font-bold cursor-pointer ${
                  relationshipDateMode === 'custom'
                    ? 'border-primary bg-primary-container text-on-primary-container'
                    : 'border-outline-variant text-on-surface-variant'
                }`}
              >
                <span className="flex h-5 w-5 items-center justify-center rounded-full border border-current">
                  {relationshipDateMode === 'custom' && <span className="h-2.5 w-2.5 rounded-full bg-current" />}
                </span>
                Chúng mình đã yêu từ trước
              </button>
              {relationshipDateMode === 'custom' && (
                <div>
                  <FieldLabel>Ngày bắt đầu yêu</FieldLabel>
                  <input
                    type="date"
                    max={today}
                    value={relationshipStartDate}
                    onChange={(event) => {
                      setRelationshipStartDate(event.target.value);
                      setRelationshipModalError(null);
                    }}
                    className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/15"
                  />
                </div>
              )}
              {relationshipModalError && (
                <NoticeMessage notice={{ tone: 'error', text: relationshipModalError }} />
              )}
            </div>
            <button
              disabled={isSubmitting}
              type="button"
              onClick={() => void handleAcceptInvitation()}
              className="mt-6 flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary disabled:opacity-65 cursor-pointer"
            >
              <Heart className="h-4 w-4" />
              Xác nhận ghép đôi
            </button>
          </section>
        </div>
      )}
    </div>
  );
}
