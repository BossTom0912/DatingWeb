import { sessionManager, StoredAuthSession } from './sessionManager';
import { ApiEnvelope, ApiRequestError, AuthTokenResponse } from './types';

const viteEnv = (import.meta as ImportMeta & { env?: { VITE_API_BASE_URL?: string } }).env;
export const API_BASE_URL = (viteEnv?.VITE_API_BASE_URL ?? 'http://localhost:5229').replace(/\/$/, '');

export function resolveApiUrl(path: string): string {
  if (/^https?:\/\//i.test(path)) return path;
  return `${API_BASE_URL}${path.startsWith('/') ? path : `/${path}`}`;
}

export function isPrivateApiFileUrl(url?: string | null): boolean {
  if (!url) return false;
  const trimmed = url.trim();
  if (trimmed.startsWith('/api/files/')) return true;
  if (API_BASE_URL && trimmed.startsWith(`${API_BASE_URL}/api/files/`)) return true;
  return /^https?:\/\/[^/]+\/api\/files\//i.test(trimmed);
}

interface ValidationProblemDetails {
  title?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

function extractRetryAfterSeconds(
  response: Response,
  details?: Record<string, unknown> | null,
): number | null {
  if (response.status !== 429 && !response.headers.has('Retry-After')) {
    return null;
  }

  const headerValue = response.headers.get('Retry-After')?.trim();
  if (headerValue) {
    if (/^[+-]?\d+(\.\d+)?$/.test(headerValue)) {
      const numericSeconds = Number(headerValue);
      if (Number.isFinite(numericSeconds) && numericSeconds > 0) {
        return Math.max(1, Math.ceil(numericSeconds));
      }
    } else {
      const parsedDateMs = Date.parse(headerValue);
      if (!Number.isNaN(parsedDateMs)) {
        const deltaSeconds = Math.ceil((parsedDateMs - Date.now()) / 1000);
        return Math.max(1, deltaSeconds);
      }
    }
  }

  const detailValue = details?.retryAfterSeconds;
  if (typeof detailValue === 'number' && Number.isFinite(detailValue) && detailValue > 0) {
    return Math.max(1, Math.ceil(detailValue));
  }
  if (typeof detailValue === 'string' && detailValue.trim() !== '') {
    const parsedDetail = Number(detailValue.trim());
    if (Number.isFinite(parsedDetail) && parsedDetail > 0) {
      return Math.max(1, Math.ceil(parsedDetail));
    }
  }

  return null;
}

function mergeRetryAfterDetails(
  details: Record<string, unknown> | null | undefined,
  retryAfterSeconds: number | null,
): Record<string, unknown> | null {
  if (retryAfterSeconds === null) {
    return details ?? null;
  }
  return {
    ...(details ?? {}),
    retryAfterSeconds,
  };
}

async function parseErrorResponse(response: Response): Promise<ApiRequestError> {
  const isRateLimited = response.status === 429;
  const rawJson = (await response.json().catch(() => null)) as
    | (Omit<ApiEnvelope<unknown>, 'errors'> &
        Pick<ValidationProblemDetails, 'title' | 'status'> & {
          errors?: ApiEnvelope<unknown>['errors'] | ValidationProblemDetails['errors'];
        })
    | null;

  if (rawJson && Array.isArray(rawJson.errors) && rawJson.errors.length > 0) {
    const first = rawJson.errors[0];
    const retryAfterSeconds = isRateLimited
      ? extractRetryAfterSeconds(response, first.details ?? null)
      : null;
    const defaultCode = isRateLimited ? 'COMMON_RATE_LIMITED' : `API_HTTP_${response.status}`;

    return new ApiRequestError(
      first.code || defaultCode,
      first.message || rawJson.message || `Yêu cầu thất bại (${response.status}).`,
      response.status,
      first.field ?? null,
      mergeRetryAfterDetails(first.details, retryAfterSeconds),
      response.status >= 500,
      retryAfterSeconds,
    );
  }

  // Handle ASP.NET Core ValidationProblemDetails fallback (RFC 7807)
  if (rawJson && rawJson.errors && !Array.isArray(rawJson.errors) && typeof rawJson.errors === 'object') {
    const firstEntry = Object.entries(rawJson.errors)[0];
    const firstField = firstEntry?.[0] ?? null;
    const firstMessages = firstEntry?.[1];
    const firstMsg =
      (Array.isArray(firstMessages) && typeof firstMessages[0] === 'string'
        ? firstMessages[0]
        : null) ??
      rawJson.title ??
      'Dữ liệu không hợp lệ.';
    const retryAfterSeconds = isRateLimited ? extractRetryAfterSeconds(response, null) : null;

    return new ApiRequestError(
      isRateLimited ? 'COMMON_RATE_LIMITED' : `VALIDATION_HTTP_${response.status}`,
      firstMsg,
      response.status,
      firstField,
      mergeRetryAfterDetails(null, retryAfterSeconds),
      false,
      retryAfterSeconds,
    );
  }

  const retryAfterSeconds = isRateLimited ? extractRetryAfterSeconds(response, null) : null;
  return new ApiRequestError(
    isRateLimited ? 'COMMON_RATE_LIMITED' : `API_HTTP_${response.status}`,
    rawJson?.message || `Máy chủ trả về mã lỗi ${response.status}.`,
    response.status,
    null,
    mergeRetryAfterDetails(null, retryAfterSeconds),
    response.status >= 500,
    retryAfterSeconds,
  );
}

async function callRefreshEndpoint(refreshToken: string): Promise<AuthTokenResponse> {
  let response: Response;
  try {
    response = await fetch(resolveApiUrl('/api/auth/refresh'), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken }),
    });
  } catch {
    throw new ApiRequestError(
      'API_NETWORK_UNREACHABLE',
      'Không kết nối được máy chủ khi làm mới phiên đăng nhập.',
      undefined,
      null,
      null,
      true,
    );
  }

  if (!response.ok) {
    throw await parseErrorResponse(response);
  }

  const envelope = (await response.json().catch(() => null)) as ApiEnvelope<AuthTokenResponse> | null;
  if (!envelope?.success || !envelope.data?.accessToken) {
    throw new ApiRequestError(
      'AUTH_REFRESH_FAILED',
      envelope?.message || 'Không thể làm mới phiên đăng nhập.',
      response.status,
    );
  }

  return envelope.data;
}

function handleAuthRefreshFailure(error: unknown, fallbackReason: string): void {
  if (error instanceof ApiRequestError && (error.status === 401 || error.status === 409)) {
    const reason = `[${error.code}] ${fallbackReason}`;
    if (sessionManager.isPasswordChangeInFlight()) {
      sessionManager.deferSessionRevoke(reason);
    } else {
      sessionManager.clearAuthSession(reason);
    }
  }
}

async function ensureValidSession(expectedAuthEpoch: number): Promise<StoredAuthSession | null> {
  const session = sessionManager.getAuthSession();
  if (!session) return null;

  if (!sessionManager.isAccessTokenExpiringOrExpired(session)) {
    return session;
  }

  try {
    return await sessionManager.runSingleFlightRefresh(
      session.accessToken,
      expectedAuthEpoch,
      callRefreshEndpoint,
    );
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') {
      throw error;
    }
    handleAuthRefreshFailure(
      error,
      'Phiên đăng nhập đã hết hạn hoặc bị thu hồi. Vui lòng đăng nhập lại.',
    );
    throw error;
  }
}

/**
 * Ensures the active session has a fresh non-expiring access token, reusing the
 * single-flight refresh lock so SignalR reconnects never race HTTP requests.
 */
export async function ensureValidAccessToken(expectedAuthEpoch?: number): Promise<string | null> {
  const targetAuthEpoch = expectedAuthEpoch ?? sessionManager.getAuthEpoch();
  if (sessionManager.getAuthEpoch() !== targetAuthEpoch) {
    return null;
  }
  const session = await ensureValidSession(targetAuthEpoch);
  if (sessionManager.getAuthEpoch() !== targetAuthEpoch) {
    return null;
  }
  return session?.accessToken ?? null;
}

export interface ApiRequestOptions extends Omit<RequestInit, 'headers'> {
  headers?: HeadersInit;
  requireAuth?: boolean;
  idempotencyKey?: string;
  signal?: AbortSignal;
  abortOnContextInvalidation?: boolean;
}

export interface ApiCallResult<T> {
  data: T;
  headers: Headers;
  status: number;
  generation: number;
}

export async function apiRequestWithMeta<T>(
  path: string,
  options: ApiRequestOptions = {},
): Promise<ApiCallResult<T>> {
  const {
    requireAuth = true,
    idempotencyKey,
    signal: externalSignal,
    abortOnContextInvalidation = true,
    method = 'GET',
    headers: customHeaders,
    body,
    ...rest
  } = options;

  const upperMethod = method.toUpperCase();
  const isSafeRead = upperMethod === 'GET' || upperMethod === 'HEAD';
  const hasIdempotencyKey = Boolean(idempotencyKey);

  const tracked = sessionManager.createTrackedAbortController(externalSignal, abortOnContextInvalidation);
  const expectedGeneration = tracked.generation;
  const expectedAuthEpoch = tracked.authEpoch;

  try {
    let activeToken: string | null = null;
    if (requireAuth) {
      const session = await ensureValidSession(expectedAuthEpoch);
      if (!session) {
        throw new ApiRequestError(
          'AUTH_ACCESS_TOKEN_MISSING',
          'Bạn chưa đăng nhập hoặc phiên đã kết thúc.',
          401,
        );
      }
      activeToken = session.accessToken;
    }

    const executeFetch = async (bearerToken: string | null): Promise<Response> => {
      const headers = new Headers(customHeaders);
      if (bearerToken) {
        headers.set('Authorization', `Bearer ${bearerToken}`);
      }
      if (idempotencyKey) {
        headers.set('Idempotency-Key', idempotencyKey);
      }
      if (body && !(body instanceof FormData) && !headers.has('Content-Type')) {
        headers.set('Content-Type', 'application/json');
      }

      try {
        return await fetch(resolveApiUrl(path), {
          ...rest,
          method: upperMethod,
          headers,
          body,
          signal: tracked.controller.signal,
        });
      } catch (err) {
        if (err instanceof DOMException && err.name === 'AbortError') {
          throw err;
        }
        throw new ApiRequestError(
          'API_NETWORK_UNREACHABLE',
          `Không kết nối được Backend (${API_BASE_URL}). Hãy kiểm tra kết nối mạng hoặc trạng thái API.`,
          undefined,
          null,
          null,
          true,
        );
      }
    };

    let response = await executeFetch(activeToken);

    if (response.status === 401 && requireAuth) {
      // Single-flight refresh after 401
      let refreshed: StoredAuthSession;
      try {
        refreshed = await sessionManager.runSingleFlightRefresh(
          activeToken,
          expectedAuthEpoch,
          callRefreshEndpoint,
        );
      } catch (refreshError) {
        if (refreshError instanceof DOMException && refreshError.name === 'AbortError') {
          throw refreshError;
        }
        handleAuthRefreshFailure(
          refreshError,
          'Phiên đăng nhập đã hết hạn hoặc bị thu hồi. Vui lòng đăng nhập lại.',
        );
        throw refreshError;
      }

      // Only retry automatically on safe reads OR mutations covered by Idempotency-Key!
      // Non-idempotent mutations are NEVER automatically retried.
      if (isSafeRead || hasIdempotencyKey) {
        response = await executeFetch(refreshed.accessToken);
      } else {
        throw new ApiRequestError(
          'AUTH_SESSION_REFRESHED_RETRY',
          'Phiên đăng nhập vừa được làm mới. Vui lòng xác nhận thực hiện lại thao tác.',
          401,
        );
      }
    }

    if (response.status === 204) {
      return {
        data: undefined as T,
        headers: response.headers,
        status: response.status,
        generation: expectedGeneration,
      };
    }

    if (!response.ok) {
      throw await parseErrorResponse(response);
    }

    const envelope = (await response.json().catch(() => null)) as ApiEnvelope<T> | null;
    if (!envelope?.success) {
      const firstErr = envelope?.errors?.[0];
      throw new ApiRequestError(
        firstErr?.code || `API_HTTP_${response.status}`,
        firstErr?.message || envelope?.message || 'Backend trả về phản hồi không hợp lệ.',
        response.status,
        firstErr?.field ?? null,
        firstErr?.details ?? null,
        response.status >= 500,
      );
    }

    return {
      data: envelope.data as T,
      headers: response.headers,
      status: response.status,
      generation: expectedGeneration,
    };
  } finally {
    tracked.cleanup();
  }
}

export async function apiRequest<T>(
  path: string,
  options: ApiRequestOptions = {},
): Promise<T> {
  const result = await apiRequestWithMeta<T>(path, options);
  return result.data;
}

export async function apiFetchAuthenticatedBlob(
  path: string,
  expectedGeneration: number,
  externalSignal?: AbortSignal,
): Promise<Blob> {
  if (expectedGeneration !== sessionManager.getGeneration()) {
    throw new DOMException('Context invalidated before private image load.', 'AbortError');
  }

  const tracked = sessionManager.createTrackedAbortController(externalSignal);
  const expectedAuthEpoch = tracked.authEpoch;

  try {
    const session = await ensureValidSession(expectedAuthEpoch);
    if (!session) {
      throw new ApiRequestError('AUTH_ACCESS_TOKEN_MISSING', 'Chưa đăng nhập.', 401);
    }

    const performBlobFetch = async (token: string): Promise<Response> => {
      return fetch(resolveApiUrl(path), {
        method: 'GET',
        headers: { Authorization: `Bearer ${token}` },
        signal: tracked.controller.signal,
      });
    };

    let response = await performBlobFetch(session.accessToken);

    if (response.status === 401) {
      const refreshed = await sessionManager.runSingleFlightRefresh(
        session.accessToken,
        expectedAuthEpoch,
        callRefreshEndpoint,
      ).catch((err) => {
        handleAuthRefreshFailure(err, 'Phiên đăng nhập đã hết hạn.');
        throw err;
      });
      response = await performBlobFetch(refreshed.accessToken);
    }

    if (!response.ok) {
      throw await parseErrorResponse(response);
    }

    return await response.blob();
  } finally {
    tracked.cleanup();
  }
}
