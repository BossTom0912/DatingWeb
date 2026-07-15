import { ClipboardEvent, FormEvent, useEffect, useRef, useState } from 'react';
import {
  Check,
  ChevronLeft,
  Copy,
  Heart,
  KeyRound,
  Lock,
  LogIn,
  LogOut,
  Mail,
  Send,
  User,
  UserPlus,
  X,
} from 'lucide-react';
import { Couple } from '../types';

type AuthMode = 'connect' | 'login' | 'register' | 'verify';
type Notice = { tone: 'error' | 'success'; text: string } | null;

interface ApiEnvelope<T> {
  success: boolean;
  message: string;
  data: T;
  errors?: Array<{ code?: string; message?: string }>;
}

interface AuthTokenResponse {
  accessToken: string;
  refreshToken: string;
  user: { userName: string; displayName?: string | null };
}

interface EmailVerificationDispatchResponse {
  email: string;
  verificationCodeExpiresAt: string;
}

interface CurrentProfile {
  id: string;
  userName: string;
  displayName: string;
  auraId: string;
}

interface CurrentCouple {
  relationshipStartDate: string;
  members: Array<{
    userId: string;
    displayName: string;
    avatarUrl?: string | null;
  }>;
}

interface CoupleDisconnectionRequest {
  id: string;
  requestedByUserId: string;
  requestedByDisplayName: string;
  requestReason: string;
  respondedByUserId?: string | null;
  partnerReason?: string | null;
  adminReviewedByUserId?: string | null;
  adminDecisionReason?: string | null;
  status: string;
  createdAt: string;
  respondedAt?: string | null;
  adminReviewedAt?: string | null;
}

interface Invitation {
  id: string;
  senderDisplayName?: string | null;
  receiverDisplayName?: string | null;
  status: string;
}

interface LandingScreenProps {
  couple: Couple;
  setCouple: (couple: Couple) => void;
  currentUser: string | null;
  isAuthenticated: boolean;
  onEnterApp: () => void;
  onLoginSuccess: (username: string, coupleData: Couple) => void;
  onEnterDemoMode: () => void;
  onLogout: () => void;
}

const viteEnvironment = (import.meta as ImportMeta & { env?: { VITE_API_BASE_URL?: string } }).env;
const API_BASE_URL = (viteEnvironment?.VITE_API_BASE_URL ?? '').replace(/\/$/, '');
const AVATAR_ONE = 'https://images.unsplash.com/photo-1534528741775-53994a69daeb?q=80&w=200&auto=format&fit=cover';
const AVATAR_TWO = 'https://images.unsplash.com/photo-1507003211169-0a1dd7228f2d?q=80&w=200&auto=format&fit=cover';
const DISCONNECTION_REQUEST_STATUS = {
  pendingPartnerApproval: 'PendingPartnerApproval',
  partnerRejected: 'PartnerRejected',
} as const;
const DISCONNECTION_STATUS_LABELS: Record<string, string> = {
  PendingPartnerApproval: 'Đang chờ người ấy phản hồi',
  PartnerApproved: 'Đã đồng ý hủy ghép đôi',
  PartnerRejected: 'Người ấy chưa đồng ý hủy ghép đôi',
  PendingAdminReview: 'Đang chờ Admin xem xét',
  AdminApproved: 'Admin đã xác nhận hủy ghép đôi',
  AdminRejected: 'Admin chưa chấp thuận yêu cầu',
};

class ApiRequestError extends Error {
  constructor(
    public readonly code: string,
    message: string,
    public readonly status?: number,
  ) {
    super(message);
    this.name = 'ApiRequestError';
  }
}

function formatApiError(error: unknown, fallback: string): string {
  if (error instanceof ApiRequestError) {
    return `[${error.code}] ${error.message}`;
  }

  return `[UI_UNEXPECTED_ERROR] ${fallback}`;
}

async function requestApi<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  if (init.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${path}`, { ...init, headers });
  } catch {
    const endpoint = API_BASE_URL || 'cùng địa chỉ với giao diện';
    throw new ApiRequestError(
      'API_NETWORK_UNREACHABLE',
      `Không kết nối được Backend (${endpoint}). Hãy kiểm tra API đang chạy và VITE_API_BASE_URL.`,
    );
  }
  const payload = (await response.json().catch(() => null)) as ApiEnvelope<T> | null;

  if (!response.ok || !payload?.success) {
    const apiError = payload?.errors?.[0];
    const code = apiError?.code ?? `API_HTTP_${response.status}`;
    const detail = apiError?.message ?? payload?.message ?? 'Backend trả về phản hồi không hợp lệ.';
    throw new ApiRequestError(code, detail, response.status);
  }

  return payload.data;
}

function FieldLabel({ children }: { children: string }) {
  return <label className="mb-1.5 block font-body text-xs font-bold text-secondary">{children}</label>;
}

function NoticeMessage({ notice }: { notice: Notice }) {
  if (!notice) return null;

  return (
    <p className={`rounded-xl px-3 py-2 text-xs font-semibold ${notice.tone === 'error' ? 'bg-error-container text-on-error-container' : 'bg-primary-container text-on-primary-container'}`}>
      {notice.text}
    </p>
  );
}

export default function LandingScreen({
  couple,
  setCouple,
  currentUser,
  isAuthenticated,
  onEnterApp,
  onLoginSuccess,
  onEnterDemoMode,
  onLogout,
}: LandingScreenProps) {
  const [authMode, setAuthMode] = useState<AuthMode>('connect');
  const [notice, setNotice] = useState<Notice>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [accessToken, setAccessToken] = useState(() => localStorage.getItem('aura_access_token') ?? '');
  const [partnerAuraId, setPartnerAuraId] = useState('');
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
  const [invitations, setInvitations] = useState<Invitation[]>([]);
  const [selectedInvitation, setSelectedInvitation] = useState<Invitation | null>(null);
  const [isRelationshipDateOpen, setIsRelationshipDateOpen] = useState(false);
  const [relationshipDateMode, setRelationshipDateMode] = useState<'today' | 'custom'>('today');
  const [relationshipStartDate, setRelationshipStartDate] = useState('');
  const [authenticatedUserId, setAuthenticatedUserId] = useState<string | null>(null);
  const [disconnectionRequest, setDisconnectionRequest] = useState<CoupleDisconnectionRequest | null>(null);
  const [disconnectionReason, setDisconnectionReason] = useState('');
  const [partnerResponseReason, setPartnerResponseReason] = useState('');
  const [isDisconnectionSubmitting, setIsDisconnectionSubmitting] = useState(false);
  const otpRefs = useRef<Array<HTMLInputElement | null>>([]);

  const today = new Date().toISOString().slice(0, 10);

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
      setNotice({ tone: 'error', text: '[AUTH_EMAIL_OTP_EXPIRED] Mã xác nhận đã hết hạn. Hãy đăng ký lại để nhận mã mới.' });
      return;
    }

    const timeoutId = window.setTimeout(() => {
      setNotice({ tone: 'error', text: '[AUTH_EMAIL_OTP_EXPIRED] Mã xác nhận đã hết hạn. Hãy đăng ký lại để nhận mã mới.' });
    }, delay);

    return () => window.clearTimeout(timeoutId);
  }, [authMode, verificationExpiresAt]);

  const refreshCoupleState = async () => {
    if (!accessToken) return;

    const profile = await requestApi<CurrentProfile>('/api/me', {
      headers: { Authorization: `Bearer ${accessToken}` },
    });
    setAuthenticatedUserId(profile.id);
    const baseCouple: Couple = {
      name1: profile.displayName,
      name2: '',
      startDate: today,
      avatar1: AVATAR_ONE,
      avatar2: AVATAR_TWO,
      id1: profile.auraId,
      id2: '',
      isConnected: false,
      soloSince: couple.soloSince ?? today,
    };

    try {
      const currentCouple = await requestApi<CurrentCouple>('/api/couples/current', {
        headers: { Authorization: `Bearer ${accessToken}` },
      });
      const self = currentCouple.members.find((member) => member.userId === profile.id);
      const partner = currentCouple.members.find((member) => member.userId !== profile.id);
      setCouple({
        ...baseCouple,
        name1: self?.displayName ?? profile.displayName,
        name2: partner?.displayName ?? '',
        avatar1: self?.avatarUrl ?? AVATAR_ONE,
        avatar2: partner?.avatarUrl ?? AVATAR_TWO,
        startDate: currentCouple.relationshipStartDate,
        isConnected: true,
      });
    } catch (error) {
      if (!(error instanceof ApiRequestError) || error.status !== 404) throw error;
      setCouple(baseCouple);
    }
  };

  useEffect(() => {
    if (!isAuthenticated || !accessToken) return;

    void refreshCoupleState().catch(() => {
      // The session is still usable when the profile refresh is temporarily unavailable.
    });
  }, [accessToken, isAuthenticated]);

  useEffect(() => {
    if (!accessToken || couple.isConnected) return;

    const loadInvitations = async () => {
      try {
        const result = await requestApi<{ items: Invitation[] }>('/api/couple-invitations?box=inbox&status=Pending&pageNumber=1&pageSize=10', {
          headers: { Authorization: `Bearer ${accessToken}` },
        });
        setInvitations(result.items);
      } catch {
        // A missing local API must not interrupt the visible registration UI.
      }
    };

    void loadInvitations();
    const pollId = window.setInterval(() => void loadInvitations(), 15000);
    return () => window.clearInterval(pollId);
  }, [accessToken, couple.isConnected]);

  useEffect(() => {
    if (!accessToken || !couple.isConnected) {
      setDisconnectionRequest(null);
      return;
    }

    const loadDisconnectionRequest = async () => {
      try {
        const request = await requestApi<CoupleDisconnectionRequest>('/api/couples/current/disconnection-request', {
          headers: { Authorization: `Bearer ${accessToken}` },
        });
        setDisconnectionRequest(request);
      } catch (error) {
        if (error instanceof ApiRequestError && error.status === 404) {
          setDisconnectionRequest(null);
        }
      }
    };

    void loadDisconnectionRequest();
    const pollId = window.setInterval(() => void loadDisconnectionRequest(), 15000);
    return () => window.clearInterval(pollId);
  }, [accessToken, couple.isConnected]);

  const selectMode = (mode: Exclude<AuthMode, 'verify'>) => {
    setAuthMode(mode);
    setNotice(null);
  };

  const persistTokens = (tokens: AuthTokenResponse) => {
    localStorage.setItem('aura_access_token', tokens.accessToken);
    localStorage.setItem('aura_refresh_token', tokens.refreshToken);
    setAccessToken(tokens.accessToken);
  };

  const handleLogoutClick = () => {
    setAccessToken('');
    setPartnerAuraId('');
    setInvitations([]);
    onLogout();
  };

  const completeAuthentication = async (tokens: AuthTokenResponse) => {
    persistTokens(tokens);
    const profile = await requestApi<CurrentProfile>('/api/me', {
      headers: { Authorization: `Bearer ${tokens.accessToken}` },
    });
    setAuthenticatedUserId(profile.id);

    const unpairedCouple: Couple = {
      name1: profile.displayName,
      name2: '',
      startDate: today,
      avatar1: AVATAR_ONE,
      avatar2: AVATAR_TWO,
      id1: profile.auraId,
      id2: '',
      isConnected: false,
      soloSince: couple.soloSince ?? today,
    };

    onLoginSuccess(profile.userName, unpairedCouple);
    setNotice({ tone: 'success', text: 'Email đã được xác nhận. Hãy ghép Aura ID của hai bạn.' });
    setAuthMode('connect');
  };

  const handleCreateDisconnectionRequest = async () => {
    if (!accessToken) return;

    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await requestApi<CoupleDisconnectionRequest>('/api/couples/current/disconnection-requests', {
        method: 'POST',
        headers: { Authorization: `Bearer ${accessToken}` },
        body: JSON.stringify({ reason: disconnectionReason }),
      });
      setDisconnectionRequest(request);
      setDisconnectionReason('');
      setNotice({ tone: 'success', text: 'Đã gửi yêu cầu hủy ghép đôi. Người ấy sẽ nhận được yêu cầu phản hồi.' });
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Chưa thể gửi yêu cầu hủy ghép đôi.') });
    } finally {
      setIsDisconnectionSubmitting(false);
    }
  };

  const handleRespondToDisconnectionRequest = async (approve: boolean) => {
    if (!accessToken || !disconnectionRequest) return;

    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await requestApi<CoupleDisconnectionRequest>(`/api/couples/current/disconnection-requests/${disconnectionRequest.id}/respond`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${accessToken}` },
        body: JSON.stringify({ approve, reason: partnerResponseReason }),
      });
      setDisconnectionRequest(request);
      setPartnerResponseReason('');
      if (approve) {
        await refreshCoupleState();
        setNotice({ tone: 'success', text: 'Hai bạn đã xác nhận hủy ghép đôi.' });
        return;
      }

      setNotice({ tone: 'success', text: 'Bạn đã gửi phản hồi. Couple vẫn đang hoạt động.' });
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Chưa thể gửi phản hồi hủy ghép đôi.') });
    } finally {
      setIsDisconnectionSubmitting(false);
    }
  };

  const handleEscalateDisconnectionRequest = async () => {
    if (!accessToken || !disconnectionRequest) return;

    setIsDisconnectionSubmitting(true);
    setNotice(null);
    try {
      const request = await requestApi<CoupleDisconnectionRequest>(`/api/couples/current/disconnection-requests/${disconnectionRequest.id}/escalate`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${accessToken}` },
      });
      setDisconnectionRequest(request);
      setNotice({ tone: 'success', text: 'Đã chuyển yêu cầu cùng hai lý do sang Admin xem xét.' });
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Chưa thể chuyển yêu cầu sang Admin.') });
    } finally {
      setIsDisconnectionSubmitting(false);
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
      const dispatch = await requestApi<EmailVerificationDispatchResponse>('/api/auth/register', {
        method: 'POST',
        body: JSON.stringify({
          email,
          userName: regUserName.trim(),
          password: regPassword,
          displayName: regDisplayName.trim(),
        }),
      });
      setVerificationEmail(dispatch.email);
      setVerificationExpiresAt(dispatch.verificationCodeExpiresAt);
      setOtp(['', '', '', '', '', '']);
      setResendSeconds(60);
      setAuthMode('verify');
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Không thể tạo tài khoản.') });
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
      const tokens = await requestApi<AuthTokenResponse>('/api/auth/login', {
        method: 'POST',
        body: JSON.stringify({ login: authLogin.trim(), password: authPassword }),
      });
      await completeAuthentication(tokens);
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Không thể đăng nhập.') });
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
      const tokens = await requestApi<AuthTokenResponse>('/api/auth/verify-email', {
        method: 'POST',
        body: JSON.stringify({ email: verificationEmail, code }),
      });
      await completeAuthentication(tokens);
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Mã xác nhận không hợp lệ.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleResendCode = async () => {
    if (resendSeconds > 0 || !verificationEmail) return;

    setIsSubmitting(true);
    setNotice(null);
    try {
      const dispatch = await requestApi<EmailVerificationDispatchResponse>('/api/auth/resend-email-verification', {
        method: 'POST',
        body: JSON.stringify({ email: verificationEmail }),
      });
      setVerificationExpiresAt(dispatch.verificationCodeExpiresAt);
      setOtp(['', '', '', '', '', '']);
      setResendSeconds(60);
      otpRefs.current[0]?.focus();
      setNotice({ tone: 'success', text: 'Mã mới đã được gửi đến Gmail của bạn.' });
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Không thể gửi lại mã.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleSendInvitation = async (event: FormEvent) => {
    event.preventDefault();
    if (!accessToken) {
      setNotice({ tone: 'error', text: 'Hãy đăng nhập và xác nhận email trước khi ghép đôi.' });
      setAuthMode('login');
      return;
    }
    if (!partnerAuraId.trim()) {
      setNotice({ tone: 'error', text: 'Nhập Aura ID của người ấy để gửi lời mời.' });
      return;
    }

    setIsSubmitting(true);
    setNotice(null);
    try {
      await requestApi('/api/couple-invitations', {
        method: 'POST',
        headers: { Authorization: `Bearer ${accessToken}` },
        body: JSON.stringify({ receiverAuraId: partnerAuraId.trim().toUpperCase() }),
      });
      setNotice({ tone: 'success', text: 'Lời mời đã được gửi. Aura sẽ cập nhật khi người ấy phản hồi.' });
      setPartnerAuraId('');
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Không thể gửi lời mời.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleInvitationAction = async (invitation: Invitation, action: 'accept' | 'reject') => {
    if (action === 'accept') {
      setSelectedInvitation(invitation);
      setRelationshipDateMode('today');
      setRelationshipStartDate(today);
      setIsRelationshipDateOpen(true);
      return;
    }

    setIsSubmitting(true);
    try {
      await requestApi(`/api/couple-invitations/${invitation.id}/reject`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${accessToken}` },
      });
      setInvitations((current) => current.filter((item) => item.id !== invitation.id));
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Không thể từ chối lời mời.') });
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleAcceptInvitation = async () => {
    if (!selectedInvitation) return;
    const selectedDate = relationshipDateMode === 'today' ? today : relationshipStartDate;
    if (!selectedDate || selectedDate > today) {
      setNotice({ tone: 'error', text: 'Ngày bắt đầu yêu không thể ở tương lai.' });
      return;
    }

    setIsSubmitting(true);
    try {
      await requestApi(`/api/couple-invitations/${selectedInvitation.id}/accept`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${accessToken}` },
        body: JSON.stringify({ relationshipStartDate: selectedDate }),
      });
      setIsRelationshipDateOpen(false);
      setInvitations((current) => current.filter((item) => item.id !== selectedInvitation.id));
      await refreshCoupleState();
    } catch (error) {
      setNotice({ tone: 'error', text: formatApiError(error, 'Không thể xác nhận ghép đôi.') });
    } finally {
      setIsSubmitting(false);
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
      <div className="pointer-events-none absolute inset-0 opacity-30" style={{ backgroundImage: "url('https://lh3.googleusercontent.com/aida-public/AB6AXuBqR8-75l8a04j24pGbOB0jgEMfkKrBavH7kK6TF-nxp4TxxOePHOLN3n3fOkdb36FAW6fMRVy23CbSi8n2TrTRD9c9agTLAXmtdvYegs_HLzzfwxQcg8KSHjlgX9_ZWLaa62CLfzVcbCcNzY7TTdVg4aUINYXzK8tcMitL-zHSiIVyQO8EmcMz6NHSDxA91Ui9cfNfntHSCyPgR6_ZcZfzhmGcIrSUC2p9wkbjSvjAs07IljfUAJwLtUVEKgM8pwle7Oi_kk82jB3H')", backgroundSize: 'cover', backgroundPosition: 'center' }} />
      <div className="pointer-events-none absolute inset-0 bg-background/70" />

      <main className="relative mx-auto flex min-h-[calc(100vh-4rem)] max-w-2xl flex-col items-center justify-center">
        <Heart className="mb-8 h-12 w-12 text-primary" strokeWidth={1.8} />
        <section className="w-full rounded-[28px] border border-outline-variant/55 bg-white/85 p-6 shadow-[0_20px_60px_rgba(120,85,94,0.16)] backdrop-blur-md sm:p-9">
          <header className="mx-auto mb-7 max-w-lg text-center">
            <h1 className="font-headline text-3xl font-bold leading-tight text-primary sm:text-4xl">Cùng nhau viết tiếp câu chuyện tình yêu...</h1>
            <p className="mt-3 text-sm leading-relaxed text-on-surface-variant">Kết nối với nửa kia qua Mã ghép đôi hoặc tạo Tài khoản riêng để bắt đầu lưu giữ kỷ niệm vĩnh viễn.</p>
          </header>

          {!isAuthenticated && authMode !== 'verify' && (
            <div className="mb-7 grid grid-cols-3 rounded-full border border-outline-variant/35 bg-surface-container p-1">
              <button type="button" onClick={() => selectMode('connect')} className={`flex min-h-10 items-center justify-center gap-0.5 rounded-full px-1 text-[10px] font-bold transition sm:gap-1 sm:px-2 sm:text-xs ${authMode === 'connect' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'}`}><KeyRound className="h-3.5 w-3.5" />Mã Ghép Đôi</button>
              <button type="button" onClick={() => selectMode('login')} className={`flex min-h-10 items-center justify-center gap-0.5 rounded-full px-1 text-[10px] font-bold transition sm:gap-1 sm:px-2 sm:text-xs ${authMode === 'login' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'}`}><LogIn className="h-3.5 w-3.5" />Đăng Nhập</button>
              <button type="button" onClick={() => selectMode('register')} className={`flex min-h-10 items-center justify-center gap-0.5 rounded-full px-1 text-[10px] font-bold transition sm:gap-1 sm:px-2 sm:text-xs ${authMode === 'register' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'}`}><UserPlus className="h-3.5 w-3.5" />Đăng Ký</button>
            </div>
          )}

          <div className="rounded-2xl border border-outline-variant/35 bg-surface-container-low p-5 sm:p-6">
            <div key={authMode} className="auth-state-enter">
            {authMode === 'register' && (
              <form onSubmit={handleRegister} className="space-y-4" noValidate>
                <div className="grid gap-4 sm:grid-cols-2">
                  <div><FieldLabel>Tên đăng ký</FieldLabel><div className="relative"><User className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input value={regUserName} onChange={(event) => setRegUserName(event.target.value)} placeholder="Chọn tên đăng nhập" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div></div>
                  <div><FieldLabel>Mật khẩu</FieldLabel><div className="relative"><Lock className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input type="password" value={regPassword} onChange={(event) => setRegPassword(event.target.value)} placeholder="Tối thiểu 8 ký tự" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div></div>
                </div>
                <div><FieldLabel>Gmail của bạn</FieldLabel><div className="relative"><Mail className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input type="email" value={regEmail} onChange={(event) => setRegEmail(event.target.value)} placeholder="you@gmail.com" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div></div>
                <div><FieldLabel>Tên của bạn</FieldLabel><input value={regDisplayName} onChange={(event) => setRegDisplayName(event.target.value)} placeholder="Ví dụ: Minh" className="w-full rounded-full border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div>
                <NoticeMessage notice={notice} />
                <button disabled={isSubmitting} type="submit" className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65"><Mail className="h-4 w-4" />{isSubmitting ? 'Đang gửi mã...' : 'Tiếp tục xác nhận email'}</button>
              </form>
            )}

            {authMode === 'verify' && (
              <form onSubmit={handleVerifyEmail} className="space-y-5 text-center">
                <div><h2 className="font-headline text-2xl font-bold text-primary">Xác nhận email của bạn</h2><p className="mx-auto mt-2 max-w-sm text-sm leading-relaxed text-on-surface-variant">Chúng mình đã gửi mã 6 số đến <strong className="font-bold text-primary">{verificationEmail}</strong>.</p></div>
                <div className="flex justify-center gap-2 sm:gap-3">
                  {otp.map((digit, index) => <input key={index} ref={(element) => { otpRefs.current[index] = element; }} value={digit} onChange={(event) => handleOtpChange(index, event.target.value)} onPaste={handleOtpPaste} onKeyDown={(event) => { if (event.key === 'Backspace' && !otp[index] && index > 0) otpRefs.current[index - 1]?.focus(); }} inputMode="numeric" maxLength={1} aria-label={`Chữ số ${index + 1} của mã xác nhận`} className="h-12 w-10 rounded-xl border border-outline-variant bg-white text-center text-lg font-bold text-primary outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15 sm:h-14 sm:w-12" />)}
                </div>
                <NoticeMessage notice={notice} />
                <button disabled={isSubmitting} type="submit" className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65"><Check className="h-4 w-4" />{isSubmitting ? 'Đang xác nhận...' : 'Xác nhận và vào Aura'}</button>
                <div className="flex flex-wrap items-center justify-center gap-x-5 gap-y-2 text-xs font-bold"><button type="button" disabled={resendSeconds > 0 || isSubmitting} onClick={() => void handleResendCode()} className="text-primary disabled:text-outline">{resendSeconds > 0 ? `Gửi lại mã sau ${resendSeconds}s` : 'Gửi lại mã'}</button><button type="button" onClick={() => { setAuthMode('register'); setNotice(null); }} className="flex items-center gap-1 text-on-surface-variant hover:text-primary"><ChevronLeft className="h-3.5 w-3.5" />Quay lại chỉnh email</button></div>
              </form>
            )}

            {authMode === 'login' && (
              <form onSubmit={handleLogin} className="space-y-4">
                <div><FieldLabel>Tên đăng nhập hoặc Gmail</FieldLabel><div className="relative"><User className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input value={authLogin} onChange={(event) => setAuthLogin(event.target.value)} placeholder="Nhập tên hoặc Gmail" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div></div>
                <div><FieldLabel>Mật khẩu</FieldLabel><div className="relative"><Lock className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input type="password" value={authPassword} onChange={(event) => setAuthPassword(event.target.value)} placeholder="Mật khẩu bảo mật" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div></div>
                <NoticeMessage notice={notice} />
                <button disabled={isSubmitting} type="submit" className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-65"><LogIn className="h-4 w-4" />{isSubmitting ? 'Đang đăng nhập...' : 'Đăng Nhập'}</button>
              </form>
            )}

            {authMode === 'connect' && !isAuthenticated && (
              <div className="space-y-5">
                <div className="text-center">
                  <h2 className="font-headline text-2xl font-bold text-primary">Kết nối hai Aura</h2>
                  <p className="mt-2 text-sm leading-relaxed text-on-surface-variant">Đăng nhập hoặc xác nhận email để nhận Aura ID riêng và gửi lời mời ghép đôi.</p>
                </div>
                <form onSubmit={handleSendInvitation} className="space-y-4">
                  <div className="flex items-center justify-between gap-4 border-b border-outline-variant/25 pb-4"><div><p className="text-xs font-bold text-secondary">Aura ID của bạn</p><p className="mt-1 font-headline text-lg font-bold text-primary">Xác nhận email để nhận Aura ID</p></div><button type="button" onClick={() => void copyAuraId()} disabled className="flex h-9 w-9 items-center justify-center rounded-full border border-outline-variant bg-white text-primary transition hover:bg-primary-container disabled:cursor-not-allowed disabled:text-outline" aria-label="Sao chép Aura ID"><Copy className="h-4 w-4" /></button></div>
                  <div><FieldLabel>Nhập Aura ID của người ấy</FieldLabel><div className="flex flex-col gap-3 sm:flex-row"><div className="relative flex-1"><KeyRound className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input value={partnerAuraId} onChange={(event) => setPartnerAuraId(event.target.value.toUpperCase())} placeholder="Ví dụ: AURA-8829" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div><button disabled={isSubmitting} type="submit" className="flex min-h-11 items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:opacity-65"><Send className="h-4 w-4" />Gửi lời mời</button></div></div>
                </form>
                <NoticeMessage notice={notice} />
                {invitations.length > 0 && <div className="border-t border-outline-variant/25 pt-4"><p className="mb-3 text-xs font-bold text-secondary">Lời mời đang chờ bạn</p><div className="space-y-3">{invitations.map((invitation) => <article key={invitation.id} className="rounded-xl border border-primary-container bg-white p-4"><p className="text-sm font-bold text-primary">{invitation.senderDisplayName ?? 'Một Aura đang chờ bạn'}</p><p className="mt-1 text-xs text-on-surface-variant">Muốn cùng bạn bắt đầu một không gian chung.</p><div className="mt-3 flex gap-2"><button type="button" onClick={() => void handleInvitationAction(invitation, 'accept')} className="flex-1 rounded-full bg-primary px-3 py-2 text-xs font-bold text-on-primary">Đồng ý</button><button type="button" disabled={isSubmitting} onClick={() => void handleInvitationAction(invitation, 'reject')} className="flex-1 rounded-full border border-outline-variant bg-white px-3 py-2 text-xs font-bold text-on-surface-variant">Từ chối</button></div></article>)}</div></div>}
              </div>
            )}

            {authMode === 'connect' && isAuthenticated && !couple.isConnected && (
              <div className="space-y-5">
                <div className="text-center">
                  <h2 className="font-headline text-2xl font-bold text-primary">Chào {currentUser ?? couple.name1}!</h2>
                  <p className="mt-2 text-sm leading-relaxed text-on-surface-variant">Gửi Aura ID của bạn cho người ấy, hoặc nhập ID của họ để bắt đầu ghép đôi.</p>
                </div>
                <form onSubmit={handleSendInvitation} className="space-y-4">
                  <div className="flex items-center justify-between gap-4 rounded-xl border border-primary-container bg-white p-4"><div><p className="text-xs font-bold text-secondary">Mã Ghép Đôi của bạn</p><p className="mt-1 font-headline text-lg font-bold text-primary">{couple.id1}</p></div><button type="button" onClick={() => void copyAuraId()} className="flex h-10 w-10 items-center justify-center rounded-full border border-outline-variant bg-white text-primary transition hover:bg-primary-container" aria-label="Sao chép Aura ID"><Copy className="h-4 w-4" /></button></div>
                  <div><FieldLabel>ID kết nối của người ấy</FieldLabel><div className="flex flex-col gap-3 sm:flex-row"><div className="relative flex-1"><KeyRound className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-outline" /><input value={partnerAuraId} onChange={(event) => setPartnerAuraId(event.target.value.toUpperCase())} placeholder="Ví dụ: AURA-8829" className="w-full rounded-full border border-outline-variant bg-white py-3 pl-10 pr-4 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div><button disabled={isSubmitting} type="submit" className="flex min-h-11 items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:opacity-65"><Send className="h-4 w-4" />Gửi lời mời</button></div></div>
                </form>
                <NoticeMessage notice={notice} />
                <div className="border-t border-outline-variant/25 pt-4"><p className="mb-3 text-xs font-bold text-secondary">Lời mời ghép đôi đang chờ</p>{invitations.length === 0 ? <p className="text-sm text-on-surface-variant">Chưa có lời mời mới.</p> : <div className="space-y-3">{invitations.map((invitation) => <article key={invitation.id} className="rounded-xl border border-primary-container bg-white p-4"><p className="text-sm font-bold text-primary">{invitation.senderDisplayName ?? 'Một Aura đang chờ bạn'}</p><p className="mt-1 text-xs text-on-surface-variant">Muốn cùng bạn bắt đầu một không gian chung.</p><div className="mt-3 flex gap-2"><button type="button" disabled={isSubmitting} onClick={() => void handleInvitationAction(invitation, 'accept')} className="flex-1 rounded-full bg-primary px-3 py-2 text-xs font-bold text-on-primary disabled:opacity-65">Đồng ý</button><button type="button" disabled={isSubmitting} onClick={() => void handleInvitationAction(invitation, 'reject')} className="flex-1 rounded-full border border-outline-variant bg-white px-3 py-2 text-xs font-bold text-on-surface-variant disabled:opacity-65">Từ chối</button></div></article>)}</div>}</div>
                <div className="grid gap-3 sm:grid-cols-2"><button type="button" onClick={onEnterApp} className="flex min-h-11 items-center justify-center rounded-full border border-primary bg-white px-5 py-3 text-sm font-bold text-primary transition hover:bg-primary-container">Tiến vào Dashboard (Chờ ghép đôi)</button><button type="button" onClick={handleLogoutClick} className="flex min-h-11 items-center justify-center gap-2 rounded-full border border-outline-variant bg-white px-5 py-3 text-sm font-bold text-on-surface-variant transition hover:text-primary"><LogOut className="h-4 w-4" />Đăng xuất tài khoản</button></div>
              </div>
            )}

            {authMode === 'connect' && isAuthenticated && couple.isConnected && (
              <div className="space-y-6">
                <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-full bg-primary-container text-primary"><Heart className="h-7 w-7 fill-primary/20" /></div>
                <div className="text-center"><h2 className="font-headline text-2xl font-bold text-primary">Không gian của hai bạn đang hoạt động</h2><p className="mt-2 text-sm leading-relaxed text-on-surface-variant">{couple.name1} và {couple.name2 || 'người ấy'} vẫn đang kết nối. Việc quay về trang này không tự hủy ghép đôi.</p></div>
                <NoticeMessage notice={notice} />
                <button type="button" onClick={onEnterApp} className="flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90"><Heart className="h-4 w-4" />Vào Dashboard của Chúng Mình</button>
                <section className="rounded-2xl border border-error/25 bg-error-container/20 p-4 text-left">
                  <h3 className="font-headline text-lg font-bold text-primary">Hủy ghép đôi</h3>
                  <p className="mt-1 text-xs leading-relaxed text-on-surface-variant">Yêu cầu chỉ có hiệu lực khi người ấy đồng ý. Cả hai bên đều cần nêu lý do.</p>
                  {!disconnectionRequest && (
                    <div className="mt-4 space-y-3">
                      <label className="block text-xs font-bold text-secondary" htmlFor="disconnection-request-reason">Lý do yêu cầu</label>
                      <textarea id="disconnection-request-reason" value={disconnectionReason} onChange={(event) => setDisconnectionReason(event.target.value)} rows={4} className="w-full rounded-xl border border-outline-variant bg-white px-3 py-2 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" placeholder="Hãy nói rõ lý do để người ấy xem xét." />
                      <button type="button" disabled={isDisconnectionSubmitting} onClick={() => void handleCreateDisconnectionRequest()} className="flex min-h-11 w-full items-center justify-center rounded-full border border-primary bg-white px-5 py-3 text-sm font-bold text-primary transition hover:bg-primary-container disabled:opacity-65">Gửi yêu cầu hủy ghép đôi</button>
                    </div>
                  )}
                  {disconnectionRequest && (
                    <div className="mt-4 space-y-3 rounded-xl border border-outline-variant/35 bg-white p-3">
                      <p className="text-xs font-bold text-secondary">{DISCONNECTION_STATUS_LABELS[disconnectionRequest.status] ?? disconnectionRequest.status}</p>
                      <p className="text-sm text-on-surface"><strong>{disconnectionRequest.requestedByDisplayName}</strong>: {disconnectionRequest.requestReason}</p>
                      {authenticatedUserId === disconnectionRequest.requestedByUserId && <p className="text-xs text-on-surface-variant">Đã gửi yêu cầu. Bạn sẽ nhận được phản hồi từ người ấy tại đây.</p>}
                      {authenticatedUserId === disconnectionRequest.requestedByUserId && (disconnectionRequest.status === DISCONNECTION_REQUEST_STATUS.partnerRejected || disconnectionRequest.status === DISCONNECTION_REQUEST_STATUS.pendingPartnerApproval) && (
                        <button type="button" disabled={isDisconnectionSubmitting} onClick={() => void handleEscalateDisconnectionRequest()} className="min-h-11 w-full rounded-full border border-primary bg-white px-4 py-2 text-sm font-bold text-primary disabled:opacity-65">Gửi Admin xem xét nếu quá hạn phản hồi</button>
                      )}
                      {authenticatedUserId !== disconnectionRequest.requestedByUserId && disconnectionRequest.status === DISCONNECTION_REQUEST_STATUS.pendingPartnerApproval && (
                        <div className="space-y-3">
                          <label className="block text-xs font-bold text-secondary" htmlFor="disconnection-response-reason">Lý do phản hồi</label>
                          <textarea id="disconnection-response-reason" value={partnerResponseReason} onChange={(event) => setPartnerResponseReason(event.target.value)} rows={3} className="w-full rounded-xl border border-outline-variant bg-white px-3 py-2 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" placeholder="Hãy nêu lý do đồng ý hoặc không đồng ý." />
                          <div className="grid gap-2 sm:grid-cols-2">
                            <button type="button" disabled={isDisconnectionSubmitting} onClick={() => void handleRespondToDisconnectionRequest(true)} className="min-h-11 rounded-full bg-primary px-4 py-2 text-sm font-bold text-on-primary disabled:opacity-65">Đồng ý hủy ghép đôi</button>
                            <button type="button" disabled={isDisconnectionSubmitting} onClick={() => void handleRespondToDisconnectionRequest(false)} className="min-h-11 rounded-full border border-outline-variant bg-white px-4 py-2 text-sm font-bold text-on-surface-variant disabled:opacity-65">Không đồng ý</button>
                          </div>
                        </div>
                      )}
                      {disconnectionRequest.partnerReason && <p className="text-sm text-on-surface-variant">Phản hồi: {disconnectionRequest.partnerReason}</p>}
                      {disconnectionRequest.adminDecisionReason && <p className="text-sm text-on-surface-variant">Quyết định của Admin: {disconnectionRequest.adminDecisionReason}</p>}
                    </div>
                  )}
                </section>
                <button type="button" onClick={handleLogoutClick} className="flex min-h-10 w-full items-center justify-center gap-2 text-sm font-bold text-on-surface-variant transition hover:text-primary"><LogOut className="h-4 w-4" />Đăng xuất tài khoản</button>
              </div>
            )}
            </div>
          </div>
        </section>
        {!isAuthenticated && <button type="button" onClick={onEnterDemoMode} className="mt-5 text-sm font-bold text-primary underline-offset-4 hover:underline">Vào thử Dashboard (Chế độ xem)</button>}
      </main>

      {isRelationshipDateOpen && <div className="fixed inset-0 z-30 flex items-center justify-center bg-primary/25 p-5 backdrop-blur-sm"><section role="dialog" aria-modal="true" aria-labelledby="relationship-date-title" className="w-full max-w-md rounded-2xl border border-outline-variant/55 bg-white p-6 shadow-2xl"><div className="flex items-start justify-between gap-4"><div><h2 id="relationship-date-title" className="font-headline text-2xl font-bold text-primary">Ngày bắt đầu câu chuyện</h2><p className="mt-1 text-sm text-on-surface-variant">Hai bạn có thể bắt đầu từ hôm nay hoặc lưu lại ngày đã yêu từ trước.</p></div><button type="button" onClick={() => setIsRelationshipDateOpen(false)} className="text-outline hover:text-primary" aria-label="Đóng"><X className="h-5 w-5" /></button></div><div className="mt-5 space-y-3"><button type="button" onClick={() => setRelationshipDateMode('today')} className={`flex w-full items-center gap-3 rounded-xl border p-4 text-left text-sm font-bold ${relationshipDateMode === 'today' ? 'border-primary bg-primary-container text-on-primary-container' : 'border-outline-variant text-on-surface-variant'}`}><span className="flex h-5 w-5 items-center justify-center rounded-full border border-current">{relationshipDateMode === 'today' && <span className="h-2.5 w-2.5 rounded-full bg-current" />}</span>Từ hôm nay</button><button type="button" onClick={() => setRelationshipDateMode('custom')} className={`flex w-full items-center gap-3 rounded-xl border p-4 text-left text-sm font-bold ${relationshipDateMode === 'custom' ? 'border-primary bg-primary-container text-on-primary-container' : 'border-outline-variant text-on-surface-variant'}`}><span className="flex h-5 w-5 items-center justify-center rounded-full border border-current">{relationshipDateMode === 'custom' && <span className="h-2.5 w-2.5 rounded-full bg-current" />}</span>Chúng mình đã yêu từ trước</button>{relationshipDateMode === 'custom' && <div><FieldLabel>Ngày bắt đầu yêu</FieldLabel><input type="date" max={today} value={relationshipStartDate} onChange={(event) => setRelationshipStartDate(event.target.value)} className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/15" /></div>}</div><button disabled={isSubmitting} type="button" onClick={() => void handleAcceptInvitation()} className="mt-6 flex min-h-11 w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-sm font-bold text-on-primary disabled:opacity-65"><Heart className="h-4 w-4" />Xác nhận ghép đôi</button></section></div>}
    </div>
  );
}
