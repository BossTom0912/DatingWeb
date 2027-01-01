import { AuthTokenResponse, AuthUserDto } from './types';

const AUTH_SESSION_STORAGE_KEY = 'aura_auth_session_v1';
const DEMO_MODE_STORAGE_KEY = 'aura_demo_mode_v1';
const DEMO_STATE_STORAGE_KEY = 'aura_demo_state_v1';
const LEGACY_SHARED_KEYS_TO_PURGE = [
  'aura_current_user',
  'aura_is_demo',
  'aura_has_entered',
  'aura_access_token',
  'aura_refresh_token',
  'aura_couple',
  'aura_memories',
  'aura_savings_goal',
  'aura_savings_transactions',
  'aura_planner',
  'aura_foods',
  'aura_last_eaten',
];

export interface StoredAuthSession {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: AuthUserDto;
}

type SessionInvalidationListener = (reason?: string) => void;

class SessionContextManager {
  private generation = 1;
  private authEpoch = 1;
  private currentAuthUserId: string | null = null;
  private coupleScopeKey = 'none';
  private readonly activeControllers = new Set<AbortController>();
  private readonly authControllers = new Set<AbortController>();
  private readonly blobUrlsToRevoke = new Set<string>();
  private readonly blobCache = new Map<string, { blobUrl: string; generation: number; refCount: number }>();
  private readonly inFlightBlobs = new Map<
    string,
    { promise: Promise<string>; reservedRefs: number; promotedToCache: boolean }
  >();
  private refreshPromise: Promise<StoredAuthSession> | null = null;
  private refreshAuthEpoch = 0;
  private sessionExpiredListener: SessionInvalidationListener | null = null;
  private passwordChangeInFlightCount = 0;
  private deferredSessionRevokeReason: string | null = null;

  beginPasswordChange(): void {
    this.passwordChangeInFlightCount += 1;
  }

  deferSessionRevoke(reason: string): void {
    this.deferredSessionRevokeReason = reason;
  }

  endPasswordChange(succeeded: boolean): void {
    this.passwordChangeInFlightCount = Math.max(0, this.passwordChangeInFlightCount - 1);
    if (succeeded) {
      this.deferredSessionRevokeReason = null;
      return;
    }
    if (this.passwordChangeInFlightCount === 0 && this.deferredSessionRevokeReason) {
      const pendingReason = this.deferredSessionRevokeReason;
      this.deferredSessionRevokeReason = null;
      this.clearAuthSession(pendingReason);
    }
  }

  isPasswordChangeInFlight(): boolean {
    return this.passwordChangeInFlightCount > 0;
  }

  getGeneration(): number {
    return this.generation;
  }

  getAuthEpoch(): number {
    return this.authEpoch;
  }

  getCoupleScopeKey(): string {
    return this.coupleScopeKey;
  }

  setCoupleScopeKey(scopeKey: string): void {
    if (this.coupleScopeKey !== scopeKey) {
      this.coupleScopeKey = scopeKey;
      this.invalidateContext('couple-scope-changed');
    }
  }

  setSessionExpiredListener(listener: SessionInvalidationListener | null): void {
    this.sessionExpiredListener = listener;
  }

  /**
   * Increment context generation, abort ALL in-flight requests, and revoke ALL cached private blob URLs.
   * Must be called on user change, couple change, logout, disconnect, or mode switch.
   */
  invalidateContext(_reason = 'context-reset'): number {
    this.generation += 1;

    for (const controller of this.activeControllers) {
      try {
        controller.abort();
      } catch {
        // Ignore abort errors
      }
    }
    this.activeControllers.clear();
    this.inFlightBlobs.clear();

    for (const entry of this.blobCache.values()) {
      URL.revokeObjectURL(entry.blobUrl);
      this.blobUrlsToRevoke.delete(entry.blobUrl);
    }
    this.blobCache.clear();

    for (const url of this.blobUrlsToRevoke) {
      URL.revokeObjectURL(url);
    }
    this.blobUrlsToRevoke.clear();

    return this.generation;
  }

  createTrackedAbortController(
    externalSignal?: AbortSignal,
    abortOnContextInvalidation = true,
  ): {
    controller: AbortController;
    cleanup: () => void;
    generation: number;
    authEpoch: number;
  } {
    const controller = new AbortController();
    const generation = this.generation;
    const authEpoch = this.authEpoch;
    this.authControllers.add(controller);
    if (abortOnContextInvalidation) {
      this.activeControllers.add(controller);
    }

    const onExternalAbort = () => controller.abort();
    if (externalSignal) {
      if (externalSignal.aborted) {
        controller.abort();
      } else {
        externalSignal.addEventListener('abort', onExternalAbort, { once: true });
      }
    }

    const cleanup = () => {
      this.activeControllers.delete(controller);
      this.authControllers.delete(controller);
      if (externalSignal) {
        externalSignal.removeEventListener('abort', onExternalAbort);
      }
    };

    return { controller, cleanup, generation, authEpoch };
  }

  // Auth Token Persistence (ONLY tokens + minimal auth identity, NEVER shared couple data)
  getAuthSession(): StoredAuthSession | null {
    try {
      const raw = localStorage.getItem(AUTH_SESSION_STORAGE_KEY);
      if (!raw) return null;
      const parsed = JSON.parse(raw) as StoredAuthSession;
      if (!parsed?.accessToken || !parsed?.refreshToken || !parsed?.user?.id) {
        return null;
      }
      return parsed;
    } catch {
      return null;
    }
  }

  setAuthSession(response: AuthTokenResponse): StoredAuthSession {
    const previousUserId = this.getAuthSession()?.user.id ?? this.currentAuthUserId;
    if (previousUserId !== response.user.id) {
      this.authEpoch += 1;
      this.refreshPromise = null;
      this.refreshAuthEpoch = 0;
    }
    this.currentAuthUserId = response.user.id;
    const session: StoredAuthSession = {
      accessToken: response.accessToken,
      refreshToken: response.refreshToken,
      expiresAt: response.expiresAt,
      user: response.user,
    };
    localStorage.setItem(AUTH_SESSION_STORAGE_KEY, JSON.stringify(session));
    localStorage.removeItem(DEMO_MODE_STORAGE_KEY);
    localStorage.removeItem(DEMO_STATE_STORAGE_KEY);
    return session;
  }

  private resetAuthTracking(reason: string): void {
    this.authEpoch += 1;
    this.refreshPromise = null;
    this.refreshAuthEpoch = 0;
    this.coupleScopeKey = 'none';
    for (const controller of this.authControllers) {
      try {
        controller.abort();
      } catch {
        // Ignore abort errors
      }
    }
    this.authControllers.clear();
    this.invalidateContext(reason);
  }

  clearAuthSession(notifyReason?: string): void {
    // Never interrupt an active password-change request because of an async background 401/revoke;
    // defer notification/cleanup until endPasswordChange resolves.
    if (notifyReason && this.isPasswordChangeInFlight()) {
      this.deferSessionRevoke(notifyReason);
      return;
    }
    this.currentAuthUserId = null;
    localStorage.removeItem(AUTH_SESSION_STORAGE_KEY);
    this.resetAuthTracking(notifyReason ?? 'auth-cleared');
    if (notifyReason && this.sessionExpiredListener) {
      this.sessionExpiredListener(notifyReason);
    }
  }

  syncExternalAccountSwitch(nextUserId: string | null): void {
    this.currentAuthUserId = nextUserId;
    this.resetAuthTracking('external-account-switched');
  }

  // Demo Mode Isolation (strictly separate keys from authenticated accounts)
  isDemoModeActive(): boolean {
    if (this.getAuthSession()) return false;
    return localStorage.getItem(DEMO_MODE_STORAGE_KEY) === 'true';
  }

  setDemoModeActive(active: boolean): void {
    if (active) {
      localStorage.removeItem(AUTH_SESSION_STORAGE_KEY);
      localStorage.setItem(DEMO_MODE_STORAGE_KEY, 'true');
    } else {
      localStorage.removeItem(DEMO_MODE_STORAGE_KEY);
    }
  }

  loadDemoState<T>(fallback: T): T {
    try {
      const raw = localStorage.getItem(DEMO_STATE_STORAGE_KEY);
      if (!raw) return fallback;
      return JSON.parse(raw) as T;
    } catch {
      return fallback;
    }
  }

  saveDemoState<T>(state: T): void {
    try {
      localStorage.setItem(DEMO_STATE_STORAGE_KEY, JSON.stringify(state));
    } catch {
      // Ignore storage quota errors in demo mode
    }
  }

  /**
   * Remove legacy mixed localStorage keys created before server integration so authenticated
   * sessions never read stale shared data from localStorage.
   */
  purgeLegacySharedLocalStorage(): void {
    try {
      const keysToDelete: string[] = [];
      for (let i = 0; i < localStorage.length; i += 1) {
        const key = localStorage.key(i);
        if (!key) continue;
        const isAllowedV1Key =
          key === AUTH_SESSION_STORAGE_KEY ||
          key === DEMO_MODE_STORAGE_KEY ||
          key === DEMO_STATE_STORAGE_KEY;
        if (LEGACY_SHARED_KEYS_TO_PURGE.includes(key) || (key.startsWith('aura_') && !isAllowedV1Key)) {
          keysToDelete.push(key);
        }
      }
      for (const key of keysToDelete) {
        localStorage.removeItem(key);
      }
    } catch {
      // Ignore storage errors
    }
  }

  // Token Expiry & Single-Flight Refresh
  isAccessTokenExpiringOrExpired(session: StoredAuthSession, bufferMs = 15_000): boolean {
    const now = Date.now();
    const jwtExpMs = decodeJwtExpMs(session.accessToken);
    if (jwtExpMs !== null && now >= jwtExpMs - bufferMs) {
      return true;
    }

    const storedExpMs = Date.parse(session.expiresAt);
    if (!Number.isNaN(storedExpMs) && now >= storedExpMs - bufferMs) {
      return true;
    }

    return false;
  }

  async runSingleFlightRefresh(
    usedAccessToken: string | null,
    expectedAuthEpoch: number,
    performRefresh: (refreshToken: string) => Promise<AuthTokenResponse>,
  ): Promise<StoredAuthSession> {
    if (expectedAuthEpoch !== this.authEpoch) {
      throw new DOMException('Session auth epoch changed before token refresh.', 'AbortError');
    }

    const latestSession = this.getAuthSession();
    if (!latestSession?.refreshToken) {
      throw new Error('NO_REFRESH_TOKEN');
    }

    // If a concurrent request already refreshed the token while we were waiting on 401,
    // immediately adopt the new token WITHOUT hitting /api/auth/refresh again (prevents token reuse!).
    if (
      usedAccessToken &&
      latestSession.accessToken !== usedAccessToken &&
      !this.isAccessTokenExpiringOrExpired(latestSession, 5_000)
    ) {
      return latestSession;
    }

    if (this.refreshPromise && this.refreshAuthEpoch === expectedAuthEpoch) {
      return this.refreshPromise;
    }

    const capturedRefreshToken = latestSession.refreshToken;
    const capturedUserId = latestSession.user.id;
    const capturedAuthEpoch = expectedAuthEpoch;

    const executeLockedRefresh = async (): Promise<StoredAuthSession> => {
      if (capturedAuthEpoch !== this.authEpoch) {
        throw new DOMException('Session changed before token refresh lock.', 'AbortError');
      }

      // Re-read localStorage inside the cross-tab lock so another tab's rotation is adopted instead of re-sending consumed RT_1.
      const currentBefore = this.getAuthSession();
      if (!currentBefore?.refreshToken) {
        throw new Error('NO_REFRESH_TOKEN');
      }
      if (currentBefore.user.id !== capturedUserId) {
        throw new DOMException('Session changed during token refresh.', 'AbortError');
      }

      const tokenChangedAcrossTabs =
        currentBefore.refreshToken !== capturedRefreshToken ||
        (Boolean(usedAccessToken) && currentBefore.accessToken !== usedAccessToken);

      if (tokenChangedAcrossTabs && !this.isAccessTokenExpiringOrExpired(currentBefore, 5_000)) {
        this.currentAuthUserId = currentBefore.user.id;
        return currentBefore;
      }

      const refreshed = await performRefresh(currentBefore.refreshToken);
      // Guard against logout / user switch completing while refresh was in flight
      const currentAfter = this.getAuthSession();
      if (
        capturedAuthEpoch !== this.authEpoch ||
        !currentAfter ||
        currentAfter.user.id !== capturedUserId
      ) {
        throw new DOMException('Session changed during token refresh.', 'AbortError');
      }
      return this.setAuthSession(refreshed);
    };

    let promise: Promise<StoredAuthSession> | undefined;
    promise = (async () => {
      try {
        const locksApi = typeof navigator !== 'undefined' ? navigator.locks : undefined;
        if (locksApi && typeof locksApi.request === 'function') {
          let enteredLock = false;
          try {
            return await locksApi.request('aura_auth_refresh', async () => {
              enteredLock = true;
              return await executeLockedRefresh();
            });
          } catch (lockErr) {
            if (enteredLock) {
              throw lockErr;
            }
            return await executeLockedRefresh();
          }
        }
        return await executeLockedRefresh();
      } finally {
        if (promise && this.refreshPromise === promise) {
          this.refreshPromise = null;
          this.refreshAuthEpoch = 0;
        }
      }
    })();

    this.refreshAuthEpoch = capturedAuthEpoch;
    this.refreshPromise = promise;
    return promise;
  }

  // Context-Scoped Private Blob URL Registry (StrictMode & concurrent mount/unmount safe)
  private makeBlobCacheKey(path: string, generation: number): string {
    return `${generation}::${path}`;
  }

  releaseCachedBlob(path: string, generation: number): void {
    const key = this.makeBlobCacheKey(path, generation);
    const entry = this.blobCache.get(key);
    if (!entry) return;
    entry.refCount -= 1;
    if (entry.refCount <= 0) {
      this.blobCache.delete(key);
      this.blobUrlsToRevoke.delete(entry.blobUrl);
      URL.revokeObjectURL(entry.blobUrl);
    }
  }

  acquireBlobSlot(
    path: string,
    generation: number,
    loader: () => Promise<string>,
  ): { cachedUrl?: string; promise?: Promise<string>; release: () => void } {
    const key = this.makeBlobCacheKey(path, generation);
    const existingEntry = this.blobCache.get(key);
    if (existingEntry) {
      existingEntry.refCount += 1;
      let released = false;
      return {
        cachedUrl: existingEntry.blobUrl,
        release: () => {
          if (released) return;
          released = true;
          this.releaseCachedBlob(path, generation);
        },
      };
    }

    let flight = this.inFlightBlobs.get(key);
    if (flight) {
      flight.reservedRefs += 1;
    } else {
      const newFlight = {
        reservedRefs: 1,
        promotedToCache: false,
        promise: null as unknown as Promise<string>,
      };
      newFlight.promise = loader()
        .then((blobUrl) => {
          if (this.inFlightBlobs.get(key) === newFlight) {
            this.inFlightBlobs.delete(key);
          }
          if (generation !== this.generation || newFlight.reservedRefs <= 0) {
            URL.revokeObjectURL(blobUrl);
            throw new DOMException('Context invalidated or unmounted before private image loaded.', 'AbortError');
          }
          this.blobUrlsToRevoke.add(blobUrl);
          this.blobCache.set(key, { blobUrl, generation, refCount: newFlight.reservedRefs });
          newFlight.promotedToCache = true;
          return blobUrl;
        })
        .catch((err) => {
          if (this.inFlightBlobs.get(key) === newFlight) {
            this.inFlightBlobs.delete(key);
          }
          throw err;
        });

      this.inFlightBlobs.set(key, newFlight);
      flight = newFlight;
    }

    const activeFlight = flight;
    let released = false;
    return {
      promise: activeFlight.promise,
      release: () => {
        if (released) return;
        released = true;
        if (activeFlight.promotedToCache) {
          this.releaseCachedBlob(path, generation);
        } else {
          activeFlight.reservedRefs = Math.max(0, activeFlight.reservedRefs - 1);
        }
      },
    };
  }
}

function decodeJwtExpMs(token: string): number | null {
  try {
    const parts = token.split('.');
    if (parts.length < 2) return null;
    const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
    const json = atob(padded);
    const payload = JSON.parse(json) as { exp?: number };
    return typeof payload.exp === 'number' ? payload.exp * 1000 : null;
  } catch {
    return null;
  }
}

export const sessionManager = new SessionContextManager();
