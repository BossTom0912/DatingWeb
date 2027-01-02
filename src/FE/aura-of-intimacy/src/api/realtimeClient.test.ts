import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CoupleRealtimeClient, createSignalRLoader, type SignalRModule } from './realtimeClient';
import { sessionManager } from './sessionManager';
import type { AuthTokenResponse } from './types';

function makeFreshJwt(expOffsetSeconds = 600): string {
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

function makeAuthResponse(): AuthTokenResponse {
  return {
    accessToken: makeFreshJwt(600),
    refreshToken: 'RT_SIGNALR_TEST',
    expiresAt: new Date(Date.now() + 600_000).toISOString(),
    user: {
      id: 'user-signalr-1',
      email: 'signalr@aura.test',
      userName: 'signalruser',
      displayName: 'SignalR Tester',
      roles: ['USER'],
    },
  };
}

function createFakeSignalRModule(startSpy: ReturnType<typeof vi.fn>, stopSpy: ReturnType<typeof vi.fn>): SignalRModule {
  const HubConnectionState = {
    Disconnected: 'Disconnected',
    Connecting: 'Connecting',
    Connected: 'Connected',
    Disconnecting: 'Disconnecting',
    Reconnecting: 'Reconnecting',
  };

  class FakeHubConnectionBuilder {
    withUrl() {
      return this;
    }
    withAutomaticReconnect() {
      return this;
    }
    configureLogging() {
      return this;
    }
    build() {
      return {
        state: HubConnectionState.Connected,
        on: vi.fn(),
        onreconnected: vi.fn(),
        onclose: vi.fn(),
        start: startSpy,
        stop: stopSpy,
      };
    }
  }

  return {
    HubConnectionBuilder: FakeHubConnectionBuilder,
    HubConnectionState,
    LogLevel: { Warning: 4 },
  } as unknown as SignalRModule;
}

describe('CoupleRealtimeClient loadSignalR resilience', () => {
  const unhandledRejections: unknown[] = [];
  const onUnhandledRejection = (reason: unknown) => {
    unhandledRejections.push(reason);
  };

  beforeEach(() => {
    unhandledRejections.length = 0;
    process.on('unhandledRejection', onUnhandledRejection);
    vi.useFakeTimers();
    localStorage.clear();
    sessionManager.setSessionExpiredListener(null);
    sessionManager.endPasswordChange(true);
    sessionManager.clearAuthSession();
  });

  afterEach(() => {
    process.off('unhandledRejection', onUnhandledRejection);
    vi.useRealTimers();
    sessionManager.setSessionExpiredListener(null);
    sessionManager.endPasswordChange(true);
    sessionManager.clearAuthSession();
    vi.restoreAllMocks();
  });

  it('schedules automatic retry without unhandled rejection when loadSignalR fails transiently and recovers on retry', async () => {
    sessionManager.setAuthSession(makeAuthResponse());
    const authEpoch = sessionManager.getAuthEpoch();

    const startSpy = vi.fn().mockResolvedValue(undefined);
    const stopSpy = vi.fn().mockResolvedValue(undefined);
    const fakeModule = createFakeSignalRModule(startSpy, stopSpy);

    const importer = vi
      .fn<() => Promise<SignalRModule>>()
      .mockRejectedValueOnce(new Error('Failed to fetch dynamically imported module: vendor-signalr.js'))
      .mockResolvedValueOnce(fakeModule);

    const client = new CoupleRealtimeClient(createSignalRLoader(importer));
    const reconnectListener = vi.fn();
    client.onReconnected(reconnectListener);

    client.syncSession(true, authEpoch);

    // Let initial queued startInternal attempt complete and schedule the 2000ms retry
    await vi.advanceTimersByTimeAsync(0);
    expect(importer).toHaveBeenCalledTimes(1);
    expect(startSpy).not.toHaveBeenCalled();
    expect(reconnectListener).not.toHaveBeenCalled();
    expect(unhandledRejections).toEqual([]);

    // Advance past first INITIAL_RETRY_DELAYS_MS (2000ms)
    await vi.advanceTimersByTimeAsync(2000);
    expect(importer).toHaveBeenCalledTimes(2);
    expect(startSpy).toHaveBeenCalledTimes(1);
    expect(reconnectListener).toHaveBeenCalledTimes(1);
    expect(unhandledRejections).toEqual([]);

    await client.disconnect();
  });

  it('does not schedule retry or throw unhandled rejection if loadSignalR fails after logout', async () => {
    sessionManager.setAuthSession(makeAuthResponse());
    const authEpoch = sessionManager.getAuthEpoch();

    let rejectImport!: (err: Error) => void;
    const importer = vi.fn<() => Promise<SignalRModule>>(
      () =>
        new Promise<SignalRModule>((_resolve, reject) => {
          rejectImport = reject;
        }),
    );

    const client = new CoupleRealtimeClient(createSignalRLoader(importer));
    client.syncSession(true, authEpoch);

    await vi.advanceTimersByTimeAsync(0);
    expect(importer).toHaveBeenCalledTimes(1);

    // User logs out while dynamic SignalR chunk import is still in flight
    sessionManager.clearAuthSession();
    const disconnectPromise = client.disconnect();
    rejectImport(new Error('Aborted chunk fetch on logout'));
    await disconnectPromise;

    await vi.advanceTimersByTimeAsync(20_000);
    expect(importer).toHaveBeenCalledTimes(1);
    expect(unhandledRejections).toEqual([]);
  });
});
