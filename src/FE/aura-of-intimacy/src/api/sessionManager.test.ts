import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { sessionManager } from './sessionManager';
import type { AuthTokenResponse } from './types';

const AUTH_SESSION_STORAGE_KEY = 'aura_auth_session_v1';

function makeJwt(expOffsetSeconds: number): string {
  const header = btoa(JSON.stringify({ alg: 'HS256', typ: 'JWT' }))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');
  const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + expOffsetSeconds }))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');
  return `${header}.${payload}.sig`;
}

function makeAuthResponse(overrides: Partial<AuthTokenResponse> = {}): AuthTokenResponse {
  return {
    accessToken: makeJwt(600),
    refreshToken: 'RT_1',
    expiresAt: new Date(Date.now() + 600_000).toISOString(),
    user: {
      id: 'user-1',
      email: 'user1@aura.test',
      userName: 'user1',
      displayName: 'User One',
      roles: ['USER'],
    },
    ...overrides,
  };
}

describe('sessionManager', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionManager.setSessionExpiredListener(null);
    sessionManager.endPasswordChange(true);
    sessionManager.clearAuthSession();
  });

  afterEach(() => {
    sessionManager.setSessionExpiredListener(null);
    sessionManager.endPasswordChange(true);
    sessionManager.clearAuthSession();
    vi.restoreAllMocks();
  });

  it('runSingleFlightRefresh preserves RT_2 when invalidateContext() increments generation without changing authEpoch', async () => {
    sessionManager.setAuthSession(
      makeAuthResponse({
        accessToken: makeJwt(-60),
        refreshToken: 'RT_1',
      }),
    );

    const authEpochBefore = sessionManager.getAuthEpoch();
    const generationBefore = sessionManager.getGeneration();

    const performRefresh = vi.fn(async (rt: string): Promise<AuthTokenResponse> => {
      expect(rt).toBe('RT_1');
      // Simulate couple-scope / UI context invalidation while refresh HTTP call is in-flight
      sessionManager.invalidateContext('couple-scope-changed');
      expect(sessionManager.getGeneration()).toBe(generationBefore + 1);
      expect(sessionManager.getAuthEpoch()).toBe(authEpochBefore);

      return makeAuthResponse({
        accessToken: makeJwt(900),
        refreshToken: 'RT_2',
      });
    });

    const refreshed = await sessionManager.runSingleFlightRefresh(null, authEpochBefore, performRefresh);

    expect(performRefresh).toHaveBeenCalledTimes(1);
    expect(refreshed.refreshToken).toBe('RT_2');
    expect(sessionManager.getAuthSession()?.refreshToken).toBe('RT_2');
  });

  it('runSingleFlightRefresh aborts and discards result if authEpoch changes (logout or user switch) during refresh', async () => {
    sessionManager.setAuthSession(
      makeAuthResponse({
        accessToken: makeJwt(-60),
        refreshToken: 'RT_1',
      }),
    );
    const epoch = sessionManager.getAuthEpoch();

    const performRefresh = vi.fn(async (): Promise<AuthTokenResponse> => {
      // Simulate user switching account while refresh is in-flight
      sessionManager.setAuthSession(
        makeAuthResponse({
          accessToken: makeJwt(900),
          refreshToken: 'RT_USER_2',
          user: {
            id: 'user-2',
            email: 'user2@aura.test',
            userName: 'user2',
            displayName: 'User Two',
            roles: ['USER'],
          },
        }),
      );
      return makeAuthResponse({
        accessToken: makeJwt(900),
        refreshToken: 'RT_STALE',
      });
    });

    await expect(sessionManager.runSingleFlightRefresh(null, epoch, performRefresh)).rejects.toMatchObject({
      name: 'AbortError',
    });

    expect(sessionManager.getAuthSession()?.refreshToken).toBe('RT_USER_2');
    expect(sessionManager.getAuthSession()?.user.id).toBe('user-2');
  });

  it('runSingleFlightRefresh re-reads localStorage inside the cross-tab lock and adopts RT_2 without calling performRefresh', async () => {
    const initialAccessToken = makeJwt(-60);
    sessionManager.setAuthSession(
      makeAuthResponse({
        accessToken: initialAccessToken,
        refreshToken: 'RT_1',
      }),
    );
    const epoch = sessionManager.getAuthEpoch();

    const rotatedByOtherTab = makeAuthResponse({
      accessToken: makeJwt(1200),
      refreshToken: 'RT_2_FROM_TAB_B',
    });

    const originalNavigatorLocks = navigator.locks;
    const mockRequest = vi.fn(async (_name: string, callback: () => Promise<unknown>) => {
      // Another tab completed token rotation before this tab acquired the lock
      localStorage.setItem(
        AUTH_SESSION_STORAGE_KEY,
        JSON.stringify({
          accessToken: rotatedByOtherTab.accessToken,
          refreshToken: rotatedByOtherTab.refreshToken,
          expiresAt: rotatedByOtherTab.expiresAt,
          user: rotatedByOtherTab.user,
        }),
      );
      return await callback();
    });

    Object.defineProperty(navigator, 'locks', {
      configurable: true,
      value: { request: mockRequest },
    });

    try {
      const performRefresh = vi.fn(async () => makeAuthResponse({ refreshToken: 'RT_SHOULD_NOT_RUN' }));
      const result = await sessionManager.runSingleFlightRefresh(initialAccessToken, epoch, performRefresh);

      expect(mockRequest).toHaveBeenCalledTimes(1);
      expect(performRefresh).not.toHaveBeenCalled();
      expect(result.refreshToken).toBe('RT_2_FROM_TAB_B');
      expect(result.accessToken).toBe(rotatedByOtherTab.accessToken);
    } finally {
      Object.defineProperty(navigator, 'locks', {
        configurable: true,
        value: originalNavigatorLocks,
      });
    }
  });

  it('runSingleFlightRefresh coalesces concurrent callers within the same authEpoch', async () => {
    const expiredAccessToken = makeJwt(-60);
    sessionManager.setAuthSession(
      makeAuthResponse({
        accessToken: expiredAccessToken,
        refreshToken: 'RT_1',
      }),
    );
    const epoch = sessionManager.getAuthEpoch();

    let resolveRefresh!: (val: AuthTokenResponse) => void;
    const performRefresh = vi.fn(
      () =>
        new Promise<AuthTokenResponse>((resolve) => {
          resolveRefresh = resolve;
        }),
    );

    const p1 = sessionManager.runSingleFlightRefresh(expiredAccessToken, epoch, performRefresh);
    const p2 = sessionManager.runSingleFlightRefresh(expiredAccessToken, epoch, performRefresh);

    // Wait a microtask so lock acquisition enters performRefresh
    await vi.waitFor(() => {
      expect(performRefresh).toHaveBeenCalledTimes(1);
    });

    resolveRefresh(makeAuthResponse({ accessToken: makeJwt(900), refreshToken: 'RT_COALESCED' }));
    const [r1, r2] = await Promise.all([p1, p2]);

    expect(r1.refreshToken).toBe('RT_COALESCED');
    expect(r2.refreshToken).toBe('RT_COALESCED');
    expect(performRefresh).toHaveBeenCalledTimes(1);
  });

  it('isPasswordChangeInFlight defers clearAuthSession notification until endPasswordChange resolves', () => {
    const expiredListener = vi.fn();
    sessionManager.setAuthSession(makeAuthResponse());
    sessionManager.setSessionExpiredListener(expiredListener);

    sessionManager.beginPasswordChange();
    expect(sessionManager.isPasswordChangeInFlight()).toBe(true);

    // Background 401/revoke arrives while password change HTTP call is in-flight
    sessionManager.clearAuthSession('Session revoked during password change');

    // Session must NOT be cleared or listener fired yet
    expect(expiredListener).not.toHaveBeenCalled();
    expect(sessionManager.getAuthSession()).not.toBeNull();

    // If password change succeeded, deferred revoke is discarded (caller handles success banner)
    sessionManager.endPasswordChange(true);
    expect(sessionManager.isPasswordChangeInFlight()).toBe(false);
    expect(expiredListener).not.toHaveBeenCalled();
    expect(sessionManager.getAuthSession()).not.toBeNull();

    // Now test failure case: deferred revoke must execute on endPasswordChange(false)
    sessionManager.beginPasswordChange();
    sessionManager.clearAuthSession('Session revoked after failed password change');
    expect(expiredListener).not.toHaveBeenCalled();

    sessionManager.endPasswordChange(false);
    expect(sessionManager.isPasswordChangeInFlight()).toBe(false);
    expect(expiredListener).toHaveBeenCalledTimes(1);
    expect(expiredListener).toHaveBeenCalledWith('Session revoked after failed password change');
    expect(sessionManager.getAuthSession()).toBeNull();
  });
});
