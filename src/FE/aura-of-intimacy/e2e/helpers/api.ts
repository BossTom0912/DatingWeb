import crypto from 'node:crypto';
import type {
  AuthTokenResponse,
  CreateDatePlanRequest,
  CreateOrUpdateMemoryRequest,
  CreatePiggyBankGoalRequest,
  CreatePiggyBankTransactionRequest,
  CreateReportRequest,
  CreateSupportTicketRequest,
  CurrentCoupleResponse,
  CurrentProfileResponse,
  CurrentUserResponse,
  DatePlanDetailResponse,
  MemoryDetailResponse,
  PiggyBankGoalDetailResponse,
  PiggyBankTransactionResultResponse,
  SupportTicketDetailResponse,
  UserReportDetailResponse,
} from '../../src/api/types';
import { getE2eApiUrl, getE2eSmtpInboxUrl } from './env';

interface ApiEnvelope<T> {
  success: boolean;
  message?: string | null;
  data: T | null;
  errors?: Array<{ code?: string; message?: string; field?: string | null }>;
}

export interface ApiCallResponse<T> {
  status: number;
  headers: Headers;
  data: T;
}

export async function apiFetch<T>(
  path: string,
  options: {
    method?: string;
    token?: string;
    body?: unknown;
    idempotencyKey?: string;
    allowStatuses?: number[];
  } = {},
): Promise<ApiCallResponse<T>> {
  const { method = 'GET', token, body, idempotencyKey, allowStatuses = [] } = options;
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey;
  if (body !== undefined) headers['Content-Type'] = 'application/json';

  const res = await fetch(`${getE2eApiUrl()}${path}`, {
    method,
    headers,
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });

  if (res.status === 204) {
    return { status: res.status, headers: res.headers, data: undefined as T };
  }

  const envelope = (await res.json().catch(() => null)) as ApiEnvelope<T> | null;
  const allowed = res.ok || allowStatuses.includes(res.status);
  if (!allowed) {
    const errCode = envelope?.errors?.[0]?.code || `HTTP_${res.status}`;
    const errMsg = envelope?.errors?.[0]?.message || envelope?.message || res.statusText;
    throw new Error(`API ${method} ${path} failed (${res.status} ${errCode}): ${errMsg}`);
  }

  return {
    status: res.status,
    headers: res.headers,
    data: (envelope?.data as T) ?? (undefined as T),
  };
}

export async function apiLogin(login: string, password: string): Promise<AuthTokenResponse> {
  const res = await apiFetch<AuthTokenResponse>('/api/auth/login', {
    method: 'POST',
    body: { login, password },
  });
  return res.data;
}

export async function apiGetAuthMe(token: string): Promise<CurrentUserResponse> {
  const res = await apiFetch<CurrentUserResponse>('/api/auth/me', { token });
  return res.data;
}

export async function apiGetProfile(token: string): Promise<CurrentProfileResponse> {
  const res = await apiFetch<CurrentProfileResponse>('/api/me', { token });
  return res.data;
}

export async function apiGetCurrentCouple(token: string): Promise<CurrentCoupleResponse | null> {
  const res = await apiFetch<CurrentCoupleResponse>('/api/couples/current', {
    token,
    allowStatuses: [404],
  });
  return res.status === 404 ? null : res.data;
}

export async function apiChangePassword(
  token: string,
  currentPassword: string,
  newPassword: string,
): Promise<void> {
  await apiFetch('/api/auth/change-password', {
    method: 'POST',
    token,
    body: { currentPassword, newPassword },
  });
}

export async function apiPairUsers(
  senderToken: string,
  receiverToken: string,
  receiverAuraId: string,
  relationshipStartDate?: string | null,
): Promise<CurrentCoupleResponse> {
  const invite = await apiFetch<{ id: string }>('/api/couple-invitations', {
    method: 'POST',
    token: senderToken,
    body: { receiverAuraId, message: 'E2E pairing invitation' },
  });
  await apiFetch(`/api/couple-invitations/${invite.data.id}/accept`, {
    method: 'POST',
    token: receiverToken,
    body: { relationshipStartDate: relationshipStartDate ?? null },
  });
  const couple = await apiGetCurrentCouple(senderToken);
  if (!couple) {
    throw new Error('Expected active couple immediately after invitation acceptance.');
  }
  return couple;
}

export async function apiDisconnectCouple(
  requesterToken: string,
  partnerToken: string,
  reason = 'E2E automated test disconnection flow',
): Promise<void> {
  const created = await apiFetch<{ id: string }>('/api/couples/current/disconnection-requests', {
    method: 'POST',
    token: requesterToken,
    body: { reason },
  });
  await apiFetch(`/api/couples/current/disconnection-requests/${created.data.id}/respond`, {
    method: 'POST',
    token: partnerToken,
    body: { approve: true, reason: 'E2E partner confirmed disconnection' },
  });
}

export async function apiCreateMemory(
  token: string,
  payload: CreateOrUpdateMemoryRequest,
): Promise<MemoryDetailResponse> {
  const res = await apiFetch<MemoryDetailResponse>('/api/memories', {
    method: 'POST',
    token,
    body: payload,
  });
  return res.data;
}

export async function apiCreateDatePlan(
  token: string,
  payload: CreateDatePlanRequest,
): Promise<DatePlanDetailResponse> {
  const res = await apiFetch<DatePlanDetailResponse>('/api/date-plans', {
    method: 'POST',
    token,
    body: payload,
  });
  return res.data;
}

export async function apiCreatePiggyGoal(
  token: string,
  payload: CreatePiggyBankGoalRequest,
): Promise<PiggyBankGoalDetailResponse> {
  const res = await apiFetch<PiggyBankGoalDetailResponse>('/api/piggy-bank/goals', {
    method: 'POST',
    token,
    body: payload,
  });
  return res.data;
}

export async function apiCreatePiggyTransaction(
  token: string,
  goalId: string,
  payload: CreatePiggyBankTransactionRequest,
  idempotencyKey = crypto.randomUUID(),
): Promise<PiggyBankTransactionResultResponse> {
  const res = await apiFetch<PiggyBankTransactionResultResponse>(
    `/api/piggy-bank/goals/${goalId}/transactions`,
    {
      method: 'POST',
      token,
      idempotencyKey,
      body: payload,
    },
  );
  return res.data;
}

export async function apiCreateReport(
  token: string,
  payload: CreateReportRequest,
): Promise<UserReportDetailResponse> {
  const res = await apiFetch<UserReportDetailResponse>('/api/reports', {
    method: 'POST',
    token,
    body: payload,
  });
  return res.data;
}

export async function apiCreateSupportTicket(
  token: string,
  payload: CreateSupportTicketRequest,
): Promise<SupportTicketDetailResponse> {
  const res = await apiFetch<SupportTicketDetailResponse>('/api/support-tickets', {
    method: 'POST',
    token,
    body: payload,
  });
  return res.data;
}

export async function apiFetchLatestOtpFromSink(
  email: string,
  timeoutMs = 10_000,
): Promise<string | null> {
  const sinkUrl = getE2eSmtpInboxUrl();
  if (!sinkUrl) return null;

  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const res = await fetch(`${sinkUrl}/otp?email=${encodeURIComponent(email)}`);
    if (res.ok) {
      const json = (await res.json()) as { code?: string | null };
      if (json?.code) return json.code;
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`Timed out waiting for OTP email to "${email}" at SMTP sink.`);
}
