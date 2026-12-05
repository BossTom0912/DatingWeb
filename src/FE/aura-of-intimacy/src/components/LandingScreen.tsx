import { ClipboardEvent, FormEvent, useEffect, useRef, useState } from 'react';
import {
  Check,
  ChevronLeft,
  Clock,
  Copy,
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

type AuthMode = 'connect' | 'login' | 'register' | 'verify';
type Notice = { tone: 'error' | 'success'; text: string } | null;

interface LandingScreenProps {
  couple: Couple;
  currentUser: string | null;
  currentUserId: string | null;
  isAuthenticated: boolean;
  coupleHistory: CoupleHistorySummaryResponse[];
  contextGeneration: number;
  externalNotice?: string | null;
  onEnterApp: () => void;
  onEnterHistoryCouple: (coupleId: string) => void;
  onAuthenticated: (tokens: AuthTokenResponse, profile: CurrentProfileResponse) => Promise<void>;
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
  coupleHistory,
  contextGeneration,
  externalNotice,
  onEnterApp,
  onEnterHistoryCouple,
  onAuthenticated,
  onRefreshCoupleState,
  onEnterDemoMode,
  onLogout,
  onLogoutAll,
}: LandingScreenProps) {
  const [authMode, setAuthMode] = useState<AuthMode>('connect');
  const [notice, setNotice] = useState<Notice>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  const [partnerAuraId, setPartnerAuraId] = useState('');
  const [inviteMessage, setInviteMessage] = useState('');
  const [auraPreview, setAuraPreview] = useState<AuraLookupResponse | null>(null);
  const [isLookingUpAura, setIsLookingUpAura] = useState(false);

  const [authLogin, setAuthLogin] = useState('');
  const [authPassword, setAuthPassword] = useState('');
  const [regUserName, setRegUserName] = useState('');
  const [regPassword, setRegPassword] = useState('');
  const [regDisplayName, setRegDisplayName] = useState('');
  const [regEmail, setRegEmail] = useState('');
  const [verificationEmail, setVerificationEmail] = useState('');
  const [verificationExpiresAt, setVerificationExpiresAt] = useState('');
  const [otp, setOtp] = useState(['', '', '', '', '', '']);
  const [resendSeconds, setResendSeconds] = useState(0);

  const [invitationBox, setInvitationBox] = useState<'inbox' | 'sent'>('inbox');
  const [inboxInvitations, setInboxInvitations] = useState<CoupleInvitationSummaryResponse[]>([]);
  const [sentInvitations, setSentInvitations] = useState<CoupleInvitationSummaryResponse[]>([]);
  const [selectedInvitation, setSelectedInvitation] = useState<CoupleInvitationSummaryResponse | null>(null);
  const [isRelationshipDateOpen, setIsRelationshipDateOpen] = useState(false);
  const [relationshipDateMode, setRelationshipDateMode] = useState<'today' | 'custom'>('today');
  const [relationshipStartDate, setRelationshipStartDate] = useState('');

  const [disconnectionRequest, setDisconnectionRequest] = useState<CoupleDisconnectionRequestResponse | null>(null);
  const [disconnectionHistory, setDisconnectionHistory] = useState<CoupleDisconnectionRequestResponse[]>([]);
  const [showDisconnectionHistory, setShowDisconnectionHistory] = useState(false);
  const [disconnectionReason, setDisconnectionReason] = useState('');
  const [partnerResponseReason, setPartnerResponseReason] = useState('');
  const [isDisconnectionSubmitting, setIsDisconnectionSubmitting] = useState(false);

  const otpRefs = useRef<Array<HTMLInputElement | null>>([]);
  const today = getLocalDateOnlyToday();

  useEffect(() => {
    if (externalNotice) {
      setNotice({ tone: 'error', text: externalNotice });
    }
  }, [externalNotice]);

  useEffect(() => {
    setInboxInvitations([]);
    setSentInvitations([]);
    setDisconnectionRequest(null);
    setDisconnectionHistory([]);
    setAuraPreview(null);
  }, [contextGeneration, currentUserId]);

  useEffect(() => {
    if (resendSeconds === 0) return;

    const timerId = window.setInterval(() => {
      setResendSeconds((seconds) => Math.max(seconds - 1, 0));
    }, 1000);

    return () => window.clearInterval(timerId);
  }, [resendSeconds]);

  useEffect(() => {
    if (authMode !== 'verify' || !verificationExpiresAt) return;

    const delay = new Date(verificationExpiresAt).getTime() - Date.now();
    if (delay <= 0) {
      setNotice({
        tone: 'error',
        text: '[AUTH_EMAIL_OTP_EXPIRED] Mã xác nhận đã hết hạn. Hãy bấm gửi lại mã hoặc đăng ký lại.',
      });
      return;
    }

    const timeoutId = window.setTimeout(() => {
      setNotice({
        tone: 'error',
        text: '[AUTH_EMAIL_OTP_EXPIRED] Mã xác nhận đã hết hạn. Hãy bấm gửi lại mã hoặc đăng ký lại.',
      });
    }, delay);

    return () => window.clearTimeout(timeoutId);
  }, [authMode, verificationExpiresAt]);

  const loadInvitations = async () => {
    const gen = sessionManager.getGeneration();
    try {
      const [inbox, sent, currentCouple] = await Promise.all([
        invitationsApi.list({ box: 'inbox', status: 'Pending', pageNumber: 1, pageSize: 20 }),
        invitationsApi.list({ box: 'sent', status: 'Pending', pageNumber: 1, pageSize: 20 }),
        couplesApi.getCurrent().catch((err) => {
          if (err instanceof ApiRequestError && err.status === 404) return null;
          throw err;
        }),
      ]);
      if (gen !== sessionManager.getGeneration()) return;
      setInboxInvitations(inbox.items);
      setSentInvitations(sent.items);

      if (currentCouple && currentCouple.status === 'Active' && !couple.isConnected) {
        await onRefreshCoupleState();
      }
    } catch (err) {
      if (isAbortError(err)) return;
      // Do not break landing UI on background poll
    }
  };

  useEffect(() => {
    if (!isAuthenticated || couple.isConnected) return;

    void loadInvitations();
    const pollId = window.setInterval(() => void loadInvitations(), 15000);
    const unsubEvent = realtimeClient.subscribe((event) => {
      if (event.eventType === 'InvitationChanged' || event.eventType === 'CoupleStateChanged') {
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
  }, [isAuthenticated, couple.isConnected, contextGeneration]);

  const loadDisconnectionState = async () => {
    if (!couple.coupleId) return;
    const gen = sessionManager.getGeneration();
    try {
      const req = await couplesApi.getCurrentDisconnectionRequest();
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionRequest(req);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      if (err instanceof ApiRequestError && err.code === 'COUPLE_NOT_FOUND') {
        setDisconnectionRequest(null);
        await onRefreshCoupleState();
        return;
      }
      setDisconnectionRequest(null);
    }
  };

  const loadDisconnectionHistory = async (targetCoupleId: string) => {
    const gen = sessionManager.getGeneration();
    try {
      const res = await couplesApi.getDisconnectionRequests(targetCoupleId, { pageNumber: 1, pageSize: 10 });
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionHistory(res.items);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
    }
  };

  useEffect(() => {
    if (!isAuthenticated || !couple.isConnected || !couple.coupleId) {
      setDisconnectionRequest(null);
      setDisconnectionHistory([]);
      return;
    }

    void loadDisconnectionState();
    const pollId = window.setInterval(() => void loadDisconnectionState(), 15000);
    const unsubEvent = realtimeClient.subscribe((event) => {
      if (event.eventType === 'DisconnectionChanged' || event.eventType === 'CoupleStateChanged') {
        void loadDisconnectionState();
        if (couple.coupleId) {
          void loadDisconnectionHistory(couple.coupleId);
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

  const selectMode = (mode: Exclude<AuthMode, 'verify'>) => {
    setAuthMode(mode);
    setNotice(null);
  };

  const completeAuthentication = async (tokens: AuthTokenResponse, successText: string) => {
    sessionManager.setAuthSession(tokens);
    const profile = await profileApi.getMe();
    await onAuthenticated(tokens, profile);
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
    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await couplesApi.respondToDisconnectionRequest(
        disconnectionRequest.id,
        approve,
        partnerResponseReason,
      );
      if (gen !== sessionManager.getGeneration()) return;
      setDisconnectionRequest(request);
      setPartnerResponseReason('');
      if (approve) {
        sessionManager.invalidateContext('couple-disconnected');
        await onRefreshCoupleState();
        setNotice({ tone: 'success', text: 'Hai bạn đã xác nhận hủy ghép đôi. Dữ liệu cũ vẫn giữ ở chế độ Lịch sử (Chỉ đọc).' });
        return;
      }
      setNotice({ tone: 'success', text: 'Bạn đã gửi phản hồi từ chối. Couple vẫn đang hoạt động.' });
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Chưa thể gửi phản hồi hủy ghép đôi.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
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
      setVerificationEmail(dispatch.email);
      setVerificationExpiresAt(dispatch.verificationCodeExpiresAt);
      setOtp(['', '', '', '', '', '']);
      setResendSeconds(60);
      setAuthMode('verify');
    } catch (err) {
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể tạo tài khoản.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleLogin = async (event: FormEvent) => {
    event.preventDefault();
    if (!authLogin.trim() || !authPassword) {
      setNotice({ tone: 'error', text: 'Nhập tên đăng nhập hoặc Gmail và mật khẩu.' });
      return;
    }

    setIsSubmitting(true);
    setNotice(null);
    try {
      const tokens = await authApi.login({ login: authLogin.trim(), password: authPassword });
      await completeAuthentication(tokens, 'Đăng nhập thành công.');
    } catch (err) {
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể đăng nhập.') });
    } finally {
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
      setVerificationExpiresAt(dispatch.verificationCodeExpiresAt);
      setOtp(['', '', '', '', '', '']);
      setResendSeconds(60);
      otpRefs.current[0]?.focus();
      setNotice({ tone: 'success', text: 'Mã mới đã được gửi đến Gmail của bạn.' });
    } catch (err) {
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
      await invitationsApi.send(partnerAuraId.trim().toUpperCase(), inviteMessage);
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
        setNotice({ tone: 'success', text: 'Đã từ chối lời mời.' });
      } else {
        await invitationsApi.cancel(invitation.id);
        setSentInvitations((current) => current.filter((item) => item.id !== invitation.id));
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
    const selectedDate = relationshipDateMode === 'today' ? today : relationshipStartDate;
    if (!selectedDate || selectedDate > today) {
      setNotice({ tone: 'error', text: 'Ngày bắt đầu yêu không thể ở tương lai.' });
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsSubmitting(true);
    setNotice(null);
    try {
      await invitationsApi.accept(selectedInvitation.id, selectedDate);
      if (gen !== sessionManager.getGeneration()) return;
      setIsRelationshipDateOpen(false);
      setInboxInvitations((current) => current.filter((item) => item.id !== selectedInvitation.id));
      sessionManager.invalidateContext('couple-paired');
      await onRefreshCoupleState();
      setNotice({ tone: 'success', text: 'Hai bạn đã chính thức ghép đôi!' });
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setNotice({ tone: 'error', text: formatApiErrorMessage(err, 'Không thể xác nhận ghép đôi.') });
    } finally {
      if (gen === sessionManager.getGeneration()) {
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
          backgroundImage:
            "url('https://lh3.googleusercontent.com/aida-public/AB6AXuBqR8-75l8a04j24pGbOB0jgEMfkKrBavH7kK6TF-nxp4TxxOePHOLN3n3fOkdb36FAW6fMRVy23CbSi8n2TrTRD9c9agTLAXmtdvYegs_HLzzfwxQcg8KSHjlgX9_ZWLaa62CLfzVcbCcNzY7TTdVg4aUINYXzK8tcMitL-zHSiIVyQO8EmcMz6NHSDxA91Ui9cfNfntHSCyPgR6_ZcZfzhmGcIrSUC2p9wkbjSvjAs07IljfUAJwLtUVEKgM8pwle7Oi_kk82jB3H')",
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

          {!isAuthenticated && authMode !== 'verify' && (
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
                        setAuthMode('register');
                        setNotice(null);
                      }}
                      className="flex items-center gap-1 text-on-surface-variant hover:text-primary cursor-pointer"
                    >
                      <ChevronLeft className="h-3.5 w-3.5" />
                      Quay lại chỉnh email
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
                    <FieldLabel>Mật khẩu</FieldLabel>
                    <div className="relative">
                      <Lock className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" />
                      <input
                        type="password"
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
                      <FieldLabel>Lời nhắn (tùy chọn)</FieldLabel>
                      <input
                        value={inviteMessage}
                        maxLength={200}
                        onChange={(e) => setInviteMessage(e.target.value)}
                        placeholder="Kết đôi cùng mình nhé!"
                        className="w-full rounded-full border border-outline-variant bg-white px-4 py-2.5 text-sm outline-none transition focus:border-primary"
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
                          Nhận ({inboxInvitations.length})
                        </button>
                        <button
                          type="button"
                          onClick={() => setInvitationBox('sent')}
                          className={`px-3 py-1 rounded-full text-[11px] font-bold cursor-pointer ${
                            invitationBox === 'sent' ? 'bg-primary text-on-primary' : 'text-on-surface-variant'
                          }`}
                        >
                          Đã gửi ({sentInvitations.length})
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
                        </div>
                      )
                    ) : sentInvitations.length === 0 ? (
                      <p className="text-sm text-on-surface-variant">Bạn chưa gửi lời mời nào đang chờ.</p>
                    ) : (
                      <div className="space-y-3">
                        {sentInvitations.map((invitation) => (
                          <article key={invitation.id} className="rounded-xl border border-outline-variant/40 bg-white p-4 flex items-center justify-between gap-3">
                            <div>
                              <p className="text-sm font-bold text-primary">
                                Tới: {invitation.receiverDisplayName ?? invitation.receiverAuraId}
                              </p>
                              <p className="mt-0.5 text-xs text-on-surface-variant">
                                {invitation.receiverAuraId} • Hết hạn {formatUtcDateTime(invitation.expiresAt)}
                              </p>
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
                      </div>
                    )}
                  </div>

                  {coupleHistory.length > 0 && (
                    <div className="border-t border-outline-variant/25 pt-4 space-y-2">
                      <p className="text-xs font-bold text-secondary flex items-center gap-1.5">
                        <History className="h-3.5 w-3.5" /> Lịch sử cặp đôi trước đây ({coupleHistory.length})
                      </p>
                      <div className="space-y-2">
                        {coupleHistory.slice(0, 3).map((item) => (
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
                        <p className="text-xs font-bold text-secondary">Lịch sử yêu cầu của couple này</p>
                        {disconnectionHistory.length === 0 ? (
                          <p className="text-xs text-on-surface-variant">Chưa có lịch sử yêu cầu nào.</p>
                        ) : (
                          disconnectionHistory.map((item) => (
                            <div key={item.id} className="border-b last:border-b-0 border-outline-variant/20 pb-2 text-xs">
                              <p className="font-bold text-primary">
                                {DISCONNECTION_STATUS_LABELS[item.status] ?? item.status} • {formatUtcDateTime(item.createdAt)}
                              </p>
                              <p className="text-on-surface-variant">{item.requestedByDisplayName}: {item.requestReason}</p>
                            </div>
                          ))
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
                onClick={() => setIsRelationshipDateOpen(false)}
                className="text-outline hover:text-primary cursor-pointer"
                aria-label="Đóng"
              >
                <X className="h-5 w-5" />
              </button>
            </div>
            <div className="mt-5 space-y-3">
              <button
                type="button"
                onClick={() => setRelationshipDateMode('today')}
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
                onClick={() => setRelationshipDateMode('custom')}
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
                    onChange={(event) => setRelationshipStartDate(event.target.value)}
                    className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/15"
                  />
                </div>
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
