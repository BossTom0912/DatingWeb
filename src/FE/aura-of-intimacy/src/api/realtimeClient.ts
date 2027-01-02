import type { HubConnection } from '@microsoft/signalr';
import { isAbortError } from './adapters';
import { API_BASE_URL, ensureValidAccessToken } from './client';
import { sessionManager } from './sessionManager';

export type SignalRModule = typeof import('@microsoft/signalr');

export function createSignalRLoader(
  importer: () => Promise<SignalRModule> = () => import('@microsoft/signalr'),
): () => Promise<SignalRModule> {
  let signalRModulePromise: Promise<SignalRModule> | null = null;
  return () => {
    if (!signalRModulePromise) {
      signalRModulePromise = importer().catch((err) => {
        signalRModulePromise = null;
        throw err;
      });
    }
    return signalRModulePromise;
  };
}

const loadSignalR = createSignalRLoader();

export type RealtimeCoupleEventType =
  | 'CoupleStateChanged'
  | 'InvitationChanged'
  | 'DisconnectionChanged'
  | 'NotificationChanged'
  | 'HeroBackgroundChanged'
  | 'DatePlanChanged'
  | 'PiggyBankChanged'
  | 'SessionRevoked'
  | 'ReportUpdated'
  | 'SupportTicketUpdated'
  | 'ContentModerated'
  | 'AdminQueueChanged';

export interface RealtimeCoupleEventMessage {
  eventType: RealtimeCoupleEventType;
  payload?: unknown;
  sentAtUtc: string;
}

type EventListener = (event: RealtimeCoupleEventMessage) => void;
type ReconnectListener = () => void;

const HUB_PATH = '/hubs/couple-sync';
const RECONNECT_DELAYS_MS = [0, 1500, 3000, 7000, 15000];
const INITIAL_RETRY_DELAYS_MS = [2000, 5000, 10000, 20000];

/**
 * Manages the per-user authenticated SignalR hub connection with single-flight token
 * acquisition and serialized connect/disconnect transitions across login/logout boundaries.
 */
export class CoupleRealtimeClient {
  private connection: HubConnection | null = null;
  private activeAuthEpoch: number | null = null;
  private desiredAuthEpoch: number | null = null;
  private retryTimer: number | null = null;
  private retryAttempt = 0;
  private hadPriorDisconnect = false;
  private lifecycleQueue: Promise<void> = Promise.resolve();
  private readonly listeners = new Set<EventListener>();
  private readonly reconnectListeners = new Set<ReconnectListener>();

  constructor(private readonly signalRLoader: () => Promise<SignalRModule> = loadSignalR) {}

  subscribe(listener: EventListener): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  onReconnected(listener: ReconnectListener): () => void {
    this.reconnectListeners.add(listener);
    return () => {
      this.reconnectListeners.delete(listener);
    };
  }

  syncSession(isAuthenticated: boolean, authEpoch: number): void {
    if (!isAuthenticated) {
      void this.disconnect();
      return;
    }

    if (this.desiredAuthEpoch !== authEpoch) {
      this.hadPriorDisconnect = false;
      this.retryAttempt = 0;
      this.clearRetryTimer();
    }

    this.desiredAuthEpoch = authEpoch;
    this.enqueue(async () => {
      await this.startInternal(authEpoch);
    });
  }

  async disconnect(): Promise<void> {
    this.desiredAuthEpoch = null;
    this.hadPriorDisconnect = false;
    this.clearRetryTimer();
    this.retryAttempt = 0;
    await this.enqueue(async () => {
      await this.stopInternal();
    });
  }

  private notifyReconnectListeners(): void {
    this.reconnectListeners.forEach((listener) => {
      try {
        listener();
      } catch {
        // Ignore subscriber errors on reconnect sync.
      }
    });
  }

  private enqueue(operation: () => Promise<void>): Promise<void> {
    this.lifecycleQueue = this.lifecycleQueue.then(operation, operation);
    return this.lifecycleQueue;
  }

  private clearRetryTimer(): void {
    if (this.retryTimer !== null) {
      window.clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
  }

  private async stopInternal(): Promise<void> {
    const existing = this.connection;
    this.connection = null;
    this.activeAuthEpoch = null;
    if (!existing) return;

    try {
      await existing.stop();
    } catch {
      // Ignore stop failures during teardown or expired handshakes.
    }
  }

  private async loadSignalRForEpoch(targetAuthEpoch: number): Promise<SignalRModule | null> {
    try {
      return await this.signalRLoader();
    } catch {
      if (
        this.desiredAuthEpoch === targetAuthEpoch &&
        sessionManager.getAuthEpoch() === targetAuthEpoch &&
        Boolean(sessionManager.getAuthSession())
      ) {
        this.hadPriorDisconnect = true;
        this.scheduleInitialRetry(targetAuthEpoch);
      }
      return null;
    }
  }

  private async startInternal(targetAuthEpoch: number): Promise<void> {
    if (this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
      return;
    }

    let signalR: SignalRModule | null = null;

    if (this.connection && this.activeAuthEpoch === targetAuthEpoch) {
      signalR = await this.loadSignalRForEpoch(targetAuthEpoch);
      if (!signalR || this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
        return;
      }
      if (this.connection && this.connection.state !== signalR.HubConnectionState.Disconnected) {
        return;
      }
    }

    await this.stopInternal();

    let token: string | null;
    try {
      token = await ensureValidAccessToken(targetAuthEpoch);
    } catch (err) {
      if (
        isAbortError(err) ||
        this.desiredAuthEpoch !== targetAuthEpoch ||
        sessionManager.getAuthEpoch() !== targetAuthEpoch ||
        !sessionManager.getAuthSession()
      ) {
        return;
      }
      this.hadPriorDisconnect = true;
      this.scheduleInitialRetry(targetAuthEpoch);
      return;
    }
    if (!token || this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
      return;
    }

    if (!signalR) {
      signalR = await this.loadSignalRForEpoch(targetAuthEpoch);
      if (!signalR || this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
        return;
      }
    }

    const { HubConnectionBuilder, LogLevel } = signalR;

    const hubConnection = new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}${HUB_PATH}`, {
        accessTokenFactory: async () => {
          if (this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
            return '';
          }
          try {
            return (await ensureValidAccessToken(targetAuthEpoch)) ?? '';
          } catch {
            return '';
          }
        },
      })
      .withAutomaticReconnect(RECONNECT_DELAYS_MS)
      .configureLogging(LogLevel.Warning)
      .build();

    hubConnection.on('CoupleEvent', (message: RealtimeCoupleEventMessage) => {
      if (this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
        return;
      }
      this.listeners.forEach((listener) => {
        try {
          listener(message);
        } catch {
          // Isolate listener failures from SignalR dispatch loop.
        }
      });
    });

    hubConnection.onreconnected(() => {
      if (this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
        return;
      }
      this.hadPriorDisconnect = false;
      this.notifyReconnectListeners();
    });

    hubConnection.onclose(() => {
      if (this.connection === hubConnection && this.desiredAuthEpoch === targetAuthEpoch) {
        this.hadPriorDisconnect = true;
        this.scheduleInitialRetry(targetAuthEpoch);
      }
    });

    this.connection = hubConnection;
    this.activeAuthEpoch = targetAuthEpoch;

    try {
      await hubConnection.start();
      this.clearRetryTimer();
      this.retryAttempt = 0;
      if (
        this.hadPriorDisconnect &&
        this.desiredAuthEpoch === targetAuthEpoch &&
        sessionManager.getAuthEpoch() === targetAuthEpoch
      ) {
        this.hadPriorDisconnect = false;
        this.notifyReconnectListeners();
      }
    } catch {
      if (this.connection === hubConnection && this.desiredAuthEpoch === targetAuthEpoch) {
        this.hadPriorDisconnect = true;
        this.scheduleInitialRetry(targetAuthEpoch);
      }
    }
  }

  private scheduleInitialRetry(targetAuthEpoch: number): void {
    this.clearRetryTimer();
    if (this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
      return;
    }

    const delay =
      INITIAL_RETRY_DELAYS_MS[Math.min(this.retryAttempt, INITIAL_RETRY_DELAYS_MS.length - 1)];
    this.retryAttempt += 1;

    this.retryTimer = window.setTimeout(() => {
      this.retryTimer = null;
      if (this.desiredAuthEpoch !== targetAuthEpoch || sessionManager.getAuthEpoch() !== targetAuthEpoch) {
        return;
      }
      this.enqueue(async () => {
        await this.startInternal(targetAuthEpoch);
      });
    }, delay);
  }
}

export const realtimeClient = new CoupleRealtimeClient();
