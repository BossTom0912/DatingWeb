import React, { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react';
import {
  Heart,
  LayoutDashboard,
  Map,
  Utensils,
  CalendarDays,
  PiggyBank as PiggyIcon,
  X,
  Menu,
  Plus,
  LogOut,
  Bell,
  History,
  Lock,
  LifeBuoy,
  Shield,
  ShieldCheck,
  Loader2,
} from 'lucide-react';
import {
  Couple,
  MemoryLocation,
  SavingsGoal,
  SavingsTransaction,
  DatePlanner,
  FoodOption,
  LastEaten,
} from './types';
import {
  authApi,
  couplesApi,
  dashboardApi,
  memoriesApi,
  notificationsApi,
  piggyBankApi,
  profileApi,
} from './api/endpoints';
import {
  adaptServerCoupleToView,
  adaptServerMemoryToView,
  DEFAULT_USER_AVATAR_FALLBACK,
  formatApiErrorMessage,
  isAbortError,
} from './api/adapters';
import { realtimeClient, RealtimeCoupleEventMessage } from './api/realtimeClient';
import { sessionManager, StoredAuthSession } from './api/sessionManager';
import {
  ApiRequestError,
  AuthTokenResponse,
  CoupleDetailResponse,
  CoupleHeroBackgroundStateResponse,
  CoupleHistorySummaryResponse,
  CurrentCoupleResponse,
  CurrentProfileResponse,
  CurrentUserResponse,
  DashboardResponse,
  PiggyBankGoalSummaryResponse,
  ReportTargetType,
} from './api/types';
import {
  canAccessAdminConsole,
  canAccessManagerConsole,
  canUseUserApp,
  parseWorkspaceHash,
  resolveDefaultWorkspace,
  syncWorkspaceHash,
  WorkspaceMode,
} from './utils/permissions';
import { formatDateOnlyDisplay } from './utils/dateTime';
import Sidebar from './components/Sidebar';
import type { LandingAuthTransition } from './components/LandingScreen';
import AuthImage from './components/AuthImage';
import ChunkErrorBoundary from './components/ChunkErrorBoundary';

function createRetryableLazy<P extends object>(
  importer: () => Promise<{ default: React.ComponentType<P> }>,
) {
  let failed = false;
  const wrappedImporter = () =>
    importer().then(
      (mod) => {
        failed = false;
        return mod;
      },
      (err) => {
        failed = true;
        throw err;
      },
    );
  let CurrentLazy = lazy(wrappedImporter);
  const Component: React.FC<P> = (props) => <CurrentLazy {...props} />;
  const reset = () => {
    if (failed) {
      failed = false;
      CurrentLazy = lazy(wrappedImporter);
    }
  };
  return { Component, reset };
}

const landingScreenLazy = createRetryableLazy(() => import('./components/LandingScreen'));
const dashboardScreenLazy = createRetryableLazy(() => import('./components/DashboardScreen'));
const memoryMapLazy = createRetryableLazy(() => import('./components/MemoryMapScreen'));
const foodRouletteLazy = createRetryableLazy(() => import('./components/FoodRouletteScreen'));
const datePlannerLazy = createRetryableLazy(() => import('./components/DatePlannerScreen'));
const personalProfileLazy = createRetryableLazy(() => import('./components/PersonalProfileScreen'));
const piggyBankLazy = createRetryableLazy(() => import('./components/PiggyBankScreen'));
const supportCenterLazy = createRetryableLazy(() => import('./components/SupportCenterScreen'));
const notificationsPanelLazy = createRetryableLazy(() => import('./components/NotificationsPanel'));
const memoryFormModalLazy = createRetryableLazy(() => import('./components/MemoryFormModal'));
const reportContentModalLazy = createRetryableLazy(() => import('./components/ReportContentModal'));
const managerConsoleLazy = createRetryableLazy(() => import('./components/manager/ManagerConsole'));
const adminConsoleLazy = createRetryableLazy(() => import('./components/admin/AdminConsole'));

const LandingScreen = landingScreenLazy.Component;
const DashboardScreen = dashboardScreenLazy.Component;
const MemoryMapScreen = memoryMapLazy.Component;
const FoodRouletteScreen = foodRouletteLazy.Component;
const DatePlannerScreen = datePlannerLazy.Component;
const PersonalProfileScreen = personalProfileLazy.Component;
const PiggyBankScreen = piggyBankLazy.Component;
const SupportCenterScreen = supportCenterLazy.Component;
const NotificationsPanel = notificationsPanelLazy.Component;
const MemoryFormModal = memoryFormModalLazy.Component;
const ReportContentModal = reportContentModalLazy.Component;
const ManagerConsole = managerConsoleLazy.Component;
const AdminConsole = adminConsoleLazy.Component;

const resetFailedAppTabChunks = () => {
  dashboardScreenLazy.reset();
  memoryMapLazy.reset();
  foodRouletteLazy.reset();
  datePlannerLazy.reset();
  personalProfileLazy.reset();
  piggyBankLazy.reset();
  supportCenterLazy.reset();
};

const TAB_SECTION_LABELS: Record<string, string> = {
  dashboard: 'Bảng điều khiển',
  map: 'Bản đồ Kỷ niệm',
  food: 'Vòng quay Món ăn',
  planner: 'Kế hoạch Hẹn hò',
  piggy: 'Heo đất Tiết kiệm',
  support: 'Trung tâm Hỗ trợ',
  profile: 'Hồ sơ Cá nhân',
};

const VALID_APP_TABS = new Set(Object.keys(TAB_SECTION_LABELS));

function RouteLoadingFallback({
  variant = 'embedded',
  label = 'màn hình',
}: {
  variant?: 'fullscreen' | 'embedded' | 'modal';
  label?: string;
}) {
  if (variant === 'modal') {
    return (
      <div
        className="fixed inset-0 z-[60] bg-black/20 backdrop-blur-[1px] flex items-center justify-center p-6 font-body"
        role="status"
        aria-live="polite"
      >
        <div className="rounded-full border border-outline-variant/30 bg-white/95 px-5 py-3 shadow-lg flex items-center gap-2.5 text-primary">
          <Loader2 className="h-4 w-4 animate-spin shrink-0" />
          <span className="text-xs font-bold">Đang tải {label}...</span>
        </div>
      </div>
    );
  }

  if (variant === 'fullscreen') {
    return (
      <div className="min-h-screen bg-background flex items-center justify-center p-6 font-body">
        <div className="w-full max-w-sm rounded-3xl border border-outline-variant/30 bg-white/90 px-8 py-10 shadow-lg flex flex-col items-center gap-4 text-center">
          <div className="flex h-12 w-12 items-center justify-center rounded-full bg-primary-container/60 text-primary">
            <Loader2 className="h-6 w-6 animate-spin" />
          </div>
          <div className="space-y-1">
            <p className="font-headline text-lg font-bold text-primary">Đang tải {label}...</p>
            <p className="text-xs text-on-surface-variant">Vui lòng chờ trong giây lát.</p>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="min-h-[60vh] py-6 space-y-5 font-body" role="status" aria-live="polite">
      <div className="flex items-center gap-3 text-primary">
        <Loader2 className="h-4 w-4 animate-spin shrink-0" />
        <span className="text-xs font-bold tracking-wide">Đang tải {label}...</span>
      </div>
      <div className="h-28 rounded-3xl bg-surface-container-low/80 border border-outline-variant/20 animate-pulse" />
      <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
        <div className="h-44 rounded-3xl bg-surface-container-low/65 border border-outline-variant/20 animate-pulse" />
        <div className="h-44 rounded-3xl bg-surface-container-low/65 border border-outline-variant/20 animate-pulse" />
      </div>
    </div>
  );
}

// PRESET DEMO DATA (Strictly isolated to Demo mode; NEVER imported to server or used for authenticated sessions)
const PASSWORD_CHANGED_NOTICE =
  'Đổi mật khẩu thành công. Vì lý do bảo mật, vui lòng đăng nhập lại bằng mật khẩu mới.';
const SESSION_REVOKED_NOTICE =
  'Phiên đăng nhập đã hết hiệu lực do mật khẩu vừa được thay đổi/đặt lại hoặc phiên bị thu hồi. Vui lòng đăng nhập lại.';

const DEMO_DEFAULT_COUPLE: Couple = {
  name1: 'Minh',
  name2: 'Thảo',
  startDate: '2023-02-15',
  avatar1:
    'https://lh3.googleusercontent.com/aida-public/AB6AXuDveXqts8VFju0kiC8T26yGDM7WSQ9aHG3U_0FbcwtelVgye_EIexYWHxk3T_OBMkVBvpS9FABHy8g4QdT8WV4fARNsbmOi9_ic8gukB4OnpijdKmxVW8gDW0RRbxYFnNyPubcWWFxBLQKuhT1K-twQ0LR_RZMMNmb2YXGp_fe8JYK5tuwNNnliwRMJh2aopqFXscFn5vWDshzYLS7r50rXTS6wtJdUeAtY18AD1XjBH5Yi8QfpZPuYB_DBuwi3vWISY-ooiR3SgDyN',
  avatar2:
    'https://lh3.googleusercontent.com/aida-public/AB6AXuDvlU4KqX9s-H66BC8DDJ9eQ4U2_yisyTAoGCT_T209jb9GOGemj5y2KvY_CfEbvBw4I8P-LRCOTaJwVu6I4xArGx8wPvY7rfiDNdsIZZmXYvy5he7Enjtyv2TkYhKgcO8xnO1xftH9wQ8kRLwWZejrkFjF_FVudc4no09YUv-6vjJKobnF0vWN2bIogCTG7C5drWQ1mFOMmQgOU1H0iQRomc19B7Vq6IfCmMuoDST1LPsi8YTzxY58Jw_zKwCJZHc-6sBY8qbynKig',
  id1: 'AURA-DEMO1',
  id2: 'AURA-DEMO2',
  isConnected: true,
};

const DEMO_DEFAULT_SAVINGS_GOAL: SavingsGoal = {
  name: 'Du lịch Đà Lạt',
  currentAmount: 12500000,
  targetAmount: 20000000,
};

const DEMO_DEFAULT_TRANSACTIONS: SavingsTransaction[] = [
  {
    id: 'demo-tx-1',
    amount: 5000000,
    date: '12/05/2023',
    note: 'Góp quỹ đi Đà Lạt ngắm mây thung lũng ☁️',
    sender: 'Minh',
  },
  {
    id: 'demo-tx-2',
    amount: 7500000,
    date: '10/04/2023',
    note: 'Tiết kiệm thưởng quý để hai đứa đi chơi',
    sender: 'Thảo',
  },
];

interface DemoStateSnapshot {
  couple: Couple;
  memories: MemoryLocation[];
  savingsGoal: SavingsGoal;
  savingsTransactions: SavingsTransaction[];
  plannerData: DatePlanner | null;
  foodOptions: FoodOption[];
  lastEaten: LastEaten | null;
}

const DEMO_INITIAL_SNAPSHOT: DemoStateSnapshot = {
  couple: DEMO_DEFAULT_COUPLE,
  memories: [],
  savingsGoal: DEMO_DEFAULT_SAVINGS_GOAL,
  savingsTransactions: DEMO_DEFAULT_TRANSACTIONS,
  plannerData: null,
  foodOptions: [],
  lastEaten: null,
};

const EMPTY_UNAUTH_COUPLE: Couple = {
  name1: 'Bạn',
  name2: '',
  startDate: '',
  avatar1: '',
  avatar2: '',
  id1: '',
  id2: '',
  isConnected: false,
};

export default function App() {
  // Navigation & Mode State (never stores shared couple data in localStorage)
  const [isAuthenticated, setIsAuthenticated] = useState(false);
  const [isDemoMode, setIsDemoMode] = useState(false);
  const [hasEntered, setHasEntered] = useState(false);
  const [isRestoringSession, setIsRestoringSession] = useState(() => Boolean(sessionManager.getAuthSession()));
  const [restoreError, setRestoreError] = useState<string | null>(null);
  const [sessionNotice, setSessionNotice] = useState<string | null>(null);
  const [authTransition, setAuthTransition] = useState<LandingAuthTransition | null>(null);
  const authTransitionNonceRef = useRef(0);
  const pushAuthTransition = useCallback(
    (transition: Omit<LandingAuthTransition, 'nonce'>) => {
      authTransitionNonceRef.current += 1;
      setSessionNotice(null);
      setAuthTransition({ ...transition, nonce: authTransitionNonceRef.current });
    },
    [],
  );
  const [contextGeneration, setContextGeneration] = useState(() => sessionManager.getGeneration());

  // Authenticated Server Identity & Couple State
  const [currentAuthUser, setCurrentAuthUser] = useState<CurrentUserResponse | null>(null);
  const [workspaceMode, setWorkspaceMode] = useState<WorkspaceMode>('app');
  const [initialConsoleSubTab, setInitialConsoleSubTab] = useState<string | undefined>(undefined);
  const [consoleSubTabNonce, setConsoleSubTabNonce] = useState(0);
  const activeConsoleSubTabRef = useRef<string | undefined>(undefined);
  const [reportTarget, setReportTarget] = useState<{
    targetType: ReportTargetType;
    targetId: string;
    title: string;
  } | null>(null);
  const [profile, setProfile] = useState<CurrentProfileResponse | null>(null);
  const [activeCoupleDto, setActiveCoupleDto] = useState<CurrentCoupleResponse | null>(null);
  const [coupleHistory, setCoupleHistory] = useState<CoupleHistorySummaryResponse[]>([]);
  const [selectedHistoryCoupleId, setSelectedHistoryCoupleId] = useState<string | null>(null);
  const [selectedHistoryCoupleDto, setSelectedHistoryCoupleDto] = useState<CoupleDetailResponse | null>(null);
  const selectedHistoryCoupleIdRef = useRef<string | null>(selectedHistoryCoupleId);
  selectedHistoryCoupleIdRef.current = selectedHistoryCoupleId;

  const coupleRefreshInFlightRef = useRef<Promise<void> | null>(null);
  const coupleRefreshPendingRef = useRef(false);
  const lastCoupleRefreshStartedAtRef = useRef(0);
  const lastLocalRefreshTriggeredAtRef = useRef(0);

  // Authenticated Server Feature Summaries
  const [dashboardData, setDashboardData] = useState<DashboardResponse | null>(null);
  const [isDashboardLoading, setIsDashboardLoading] = useState(false);
  const [dashboardError, setDashboardError] = useState<string | null>(null);
  const [serverPreviewMemories, setServerPreviewMemories] = useState<MemoryLocation[]>([]);
  const [serverPiggyGoals, setServerPiggyGoals] = useState<PiggyBankGoalSummaryResponse[]>([]);
  const [unreadNotificationsCount, setUnreadNotificationsCount] = useState(0);

  // Isolated Demo-only State
  const [demoCouple, setDemoCouple] = useState<Couple>(DEMO_DEFAULT_COUPLE);
  const [demoMemories, setDemoMemories] = useState<MemoryLocation[]>([]);
  const [demoSavingsGoal, setDemoSavingsGoal] = useState<SavingsGoal>(DEMO_DEFAULT_SAVINGS_GOAL);
  const [demoSavingsTransactions, setDemoSavingsTransactions] =
    useState<SavingsTransaction[]>(DEMO_DEFAULT_TRANSACTIONS);
  const [demoPlannerData, setDemoPlannerData] = useState<DatePlanner | null>(null);
  const [demoFoodOptions, setDemoFoodOptions] = useState<FoodOption[]>([]);
  const [demoLastEaten, setDemoLastEaten] = useState<LastEaten | null>(null);

  // UI Navigation & Modal State
  const [activeTab, setActiveTab] = useState<string>('dashboard');
  const [focusedPlanId, setFocusedPlanId] = useState<string | null>(null);
  const [focusedPiggyGoalId, setFocusedPiggyGoalId] = useState<string | null>(null);
  const [showAddMemoryModal, setShowAddMemoryModal] = useState(false);
  const [editingMemory, setEditingMemory] = useState<MemoryLocation | null>(null);
  const [memoryRefreshNonce, setMemoryRefreshNonce] = useState(0);
  const [isMobileMenuOpen, setIsMobileMenuOpen] = useState(false);
  const [isNotificationsOpen, setIsNotificationsOpen] = useState(false);

  const clearWindowHash = useCallback(() => {
    if (typeof window !== 'undefined' && window.location.hash) {
      window.history.replaceState(null, '', window.location.pathname + window.location.search);
    }
  }, []);

  const applyWorkspaceRouting = useCallback((defaultWs: WorkspaceMode) => {
    const parsedHash = parseWorkspaceHash();
    activeConsoleSubTabRef.current = undefined;
    setWorkspaceMode(defaultWs);
    if (parsedHash?.workspace === defaultWs && defaultWs !== 'app') {
      setInitialConsoleSubTab(parsedHash.subTab);
      return;
    }
    setInitialConsoleSubTab(undefined);
    if (parsedHash && parsedHash.workspace !== defaultWs) {
      syncWorkspaceHash(defaultWs, defaultWs === 'app' ? 'dashboard' : undefined);
    } else if (
      defaultWs === 'app' &&
      parsedHash?.workspace === 'app' &&
      parsedHash.subTab &&
      !VALID_APP_TABS.has(parsedHash.subTab)
    ) {
      syncWorkspaceHash('app', 'dashboard');
    }
  }, []);

  const resetAuthenticatedCaches = useCallback(() => {
    selectedHistoryCoupleIdRef.current = null;
    activeConsoleSubTabRef.current = undefined;
    coupleRefreshPendingRef.current = false;
    lastCoupleRefreshStartedAtRef.current = 0;
    lastLocalRefreshTriggeredAtRef.current = 0;
    setProfile(null);
    setActiveCoupleDto(null);
    setCoupleHistory([]);
    setSelectedHistoryCoupleId(null);
    setSelectedHistoryCoupleDto(null);
    setDashboardData(null);
    setDashboardError(null);
    setServerPreviewMemories([]);
    setServerPiggyGoals([]);
    setUnreadNotificationsCount(0);
    setFocusedPlanId(null);
    setFocusedPiggyGoalId(null);
    setShowAddMemoryModal(false);
    setEditingMemory(null);
    setReportTarget(null);
    setIsMobileMenuOpen(false);
    setIsNotificationsOpen(false);
    setInitialConsoleSubTab(undefined);
  }, []);

  // Listen for forced session expiration (e.g. refresh token expired or reused)
  useEffect(() => {
    sessionManager.purgeLegacySharedLocalStorage();
    sessionManager.setSessionExpiredListener((reason) => {
      void realtimeClient.disconnect();
      sessionStorage.removeItem('aura_ui_entered');
      setIsAuthenticated(false);
      setIsDemoMode(false);
      setHasEntered(false);
      setActiveTab('dashboard');
      resetAuthenticatedCaches();
      setCurrentAuthUser(null);
      setWorkspaceMode('app');
      clearWindowHash();
      setContextGeneration(sessionManager.getGeneration());
      pushAuthTransition({
        mode: 'login',
        tone: 'error',
        text: reason || 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.',
      });
    });
    return () => sessionManager.setSessionExpiredListener(null);
  }, [resetAuthenticatedCaches, clearWindowHash, pushAuthTransition]);

  const refreshUnreadCount = useCallback(async () => {
    const gen = sessionManager.getGeneration();
    try {
      const unread = await notificationsApi.list({ pageNumber: 1, pageSize: 1, isRead: false });
      if (gen !== sessionManager.getGeneration()) return;
      setUnreadNotificationsCount(unread.totalItems);
    } catch {
      // Ignore background unread count errors
    }
  }, []);

  const loadAuthenticatedOverview = useCallback(
    async (overrideHistoryCoupleId: string | null = selectedHistoryCoupleIdRef.current) => {
      const gen = sessionManager.getGeneration();
      setIsDashboardLoading(true);
      setDashboardError(null);

      try {
        const [meProfile, historyRes, unreadRes] = await Promise.all([
          profileApi.getMe(),
          couplesApi.getHistory({ pageNumber: 1, pageSize: 20 }),
          notificationsApi.list({ pageNumber: 1, pageSize: 1, isRead: false }).catch(() => null),
        ]);
        if (gen !== sessionManager.getGeneration()) return;

        setProfile(meProfile);
        setCoupleHistory(historyRes.items);
        if (unreadRes) {
          setUnreadNotificationsCount(unreadRes.totalItems);
        }

        let currentCouple: CurrentCoupleResponse | null = null;
        try {
          currentCouple = await couplesApi.getCurrent();
        } catch (err) {
          if (!(err instanceof ApiRequestError) || err.status !== 404) {
            throw err;
          }
        }
        if (gen !== sessionManager.getGeneration()) return;
        setActiveCoupleDto(currentCouple);

        if (overrideHistoryCoupleId) {
          const [histDetail, mems, goals] = await Promise.all([
            couplesApi.getById(overrideHistoryCoupleId),
            memoriesApi.list({ pageNumber: 1, pageSize: 3, coupleId: overrideHistoryCoupleId }),
            piggyBankApi.listGoals({ coupleId: overrideHistoryCoupleId, includeArchived: true }),
          ]);
          if (gen !== sessionManager.getGeneration()) return;
          setSelectedHistoryCoupleDto(histDetail);
          setDashboardData(null);
          setServerPreviewMemories(mems.items.map(adaptServerMemoryToView));
          setServerPiggyGoals(goals);
        } else {
          setSelectedHistoryCoupleDto(null);
          const dash = await dashboardApi.get();
          if (gen !== sessionManager.getGeneration()) return;
          setDashboardData(dash);

          if (dash.hasActiveCouple) {
            const [mems, goals] = await Promise.all([
              memoriesApi.list({ pageNumber: 1, pageSize: 3 }),
              piggyBankApi.listGoals(),
            ]);
            if (gen !== sessionManager.getGeneration()) return;
            setServerPreviewMemories(mems.items.map(adaptServerMemoryToView));
            setServerPiggyGoals(goals);
          } else {
            setServerPreviewMemories([]);
            setServerPiggyGoals([]);
          }
        }
      } catch (err) {
        if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
        setDashboardError(formatApiErrorMessage(err, 'Không thể tải dữ liệu từ máy chủ.'));
      } finally {
        if (gen === sessionManager.getGeneration()) {
          setIsDashboardLoading(false);
        }
      }
    },
    [],
  );

  const runSessionRestore = useCallback(
    async (isCancelled: () => boolean = () => false) => {
      const authSession = sessionManager.getAuthSession();
      if (!authSession) {
        if (sessionManager.isDemoModeActive()) {
          const snap = sessionManager.loadDemoState(DEMO_INITIAL_SNAPSHOT);
          setDemoCouple(snap.couple);
          setDemoMemories(snap.memories);
          setDemoSavingsGoal(snap.savingsGoal);
          setDemoSavingsTransactions(snap.savingsTransactions);
          setDemoPlannerData(snap.plannerData);
          setDemoFoodOptions(snap.foodOptions);
          setDemoLastEaten(snap.lastEaten);
          setIsDemoMode(true);
          setHasEntered(true);
        }
        setRestoreError(null);
        setIsRestoringSession(false);
        return;
      }

      setIsRestoringSession(true);
      setRestoreError(null);
      try {
        const meAuth = await authApi.me();
        if (isCancelled()) return;
        setCurrentAuthUser(meAuth);

        const userAppAllowed = canUseUserApp(meAuth);
        let meProfile: CurrentProfileResponse | null = null;
        if (userAppAllowed) {
          meProfile = await profileApi.getMe().catch((err) => {
            if (err instanceof ApiRequestError && err.status === 403) return null;
            throw err;
          });
        }
        if (isCancelled()) return;

        setProfile(meProfile);
        setIsAuthenticated(true);
        setIsDemoMode(false);
        setRestoreError(null);

        const defaultWs = resolveDefaultWorkspace(meAuth);
        applyWorkspaceRouting(defaultWs);

        if (userAppAllowed) {
          await loadAuthenticatedOverview(null);
        }
        if (isCancelled()) return;
        if (defaultWs !== 'app' || sessionStorage.getItem('aura_ui_entered') === 'true') {
          setHasEntered(true);
        }
      } catch (err) {
        if (isCancelled() || isAbortError(err)) return;
        const isInvalidAuth =
          err instanceof ApiRequestError && (err.status === 401 || err.status === 409);

        if (isInvalidAuth || !sessionManager.getAuthSession()) {
          sessionManager.clearAuthSession();
          resetAuthenticatedCaches();
          setCurrentAuthUser(null);
          setWorkspaceMode('app');
          setIsAuthenticated(false);
          setHasEntered(false);
          setRestoreError(null);
          setAuthTransition(null);
          setSessionNotice(
            formatApiErrorMessage(err, 'Phiên đăng nhập đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại.'),
          );
        } else {
          // Preserve tokens in localStorage on network or 5xx errors so the user can retry safely.
          setRestoreError(
            formatApiErrorMessage(
              err,
              'Không thể kết nối máy chủ để khôi phục phiên đăng nhập. Vui lòng thử lại.',
            ),
          );
        }
      } finally {
        if (!isCancelled()) {
          setIsRestoringSession(false);
        }
      }
    },
    [applyWorkspaceRouting, loadAuthenticatedOverview, resetAuthenticatedCaches],
  );

  const initialRestoreCompletedRef = useRef(false);
  const runSessionRestoreRef = useRef(runSessionRestore);
  runSessionRestoreRef.current = runSessionRestore;

  // Restore session ONCE on mount (StrictMode-safe; manual retry calls runSessionRestore() directly)
  useEffect(() => {
    if (initialRestoreCompletedRef.current) return;
    let cancelled = false;
    void runSessionRestoreRef.current(() => cancelled).finally(() => {
      if (!cancelled) {
        initialRestoreCompletedRef.current = true;
      }
    });
    return () => {
      cancelled = true;
    };
  }, []);

  // Persist Demo state ONLY when in Demo mode (strictly isolated under aura_demo_state_v1)
  useEffect(() => {
    if (!isDemoMode || isAuthenticated) return;
    sessionManager.saveDemoState<DemoStateSnapshot>({
      couple: demoCouple,
      memories: demoMemories,
      savingsGoal: demoSavingsGoal,
      savingsTransactions: demoSavingsTransactions,
      plannerData: demoPlannerData,
      foodOptions: demoFoodOptions,
      lastEaten: demoLastEaten,
    });
  }, [
    isDemoMode,
    isAuthenticated,
    demoCouple,
    demoMemories,
    demoSavingsGoal,
    demoSavingsTransactions,
    demoPlannerData,
    demoFoodOptions,
    demoLastEaten,
  ]);

  const handleAuthenticated = async (
    _tokens: AuthTokenResponse,
    loadedProfile: CurrentProfileResponse | null,
  ): Promise<boolean> => {
    const newGen = sessionManager.invalidateContext('user-authenticated');

    let meAuth: CurrentUserResponse;
    try {
      meAuth = await authApi.me();
    } catch (err) {
      const isInvalidAuth =
        err instanceof ApiRequestError && (err.status === 401 || err.status === 409);

      if (isInvalidAuth || !sessionManager.getAuthSession()) {
        sessionManager.clearAuthSession();
        setContextGeneration(sessionManager.getGeneration());
        resetAuthenticatedCaches();
        setCurrentAuthUser(null);
        setWorkspaceMode('app');
        setIsAuthenticated(false);
        setIsDemoMode(false);
        setHasEntered(false);
        setRestoreError(null);
        throw err;
      }

      const errorText = isAbortError(err)
        ? 'Yêu cầu xác thực tài khoản bị gián đoạn. Vui lòng thử tải lại.'
        : formatApiErrorMessage(
            err,
            'Không thể tải thông tin quyền hạn tài khoản từ máy chủ. Vui lòng thử lại.',
          );

      setContextGeneration(newGen);
      resetAuthenticatedCaches();
      setCurrentAuthUser(null);
      setWorkspaceMode('app');
      setIsAuthenticated(false);
      setIsDemoMode(false);
      setHasEntered(false);
      setSessionNotice(null);
      setAuthTransition(null);
      setRestoreError(
        errorText || 'Không thể tải thông tin quyền hạn tài khoản từ máy chủ. Vui lòng thử lại.',
      );
      return false;
    }

    const defaultWs = resolveDefaultWorkspace(meAuth);
    setContextGeneration(newGen);
    resetAuthenticatedCaches();
    setRestoreError(null);
    setSessionNotice(null);
    setAuthTransition(null);
    setIsDemoMode(false);
    setProfile(loadedProfile);
    setCurrentAuthUser(meAuth);
    applyWorkspaceRouting(defaultWs);
    setIsAuthenticated(true);

    if (defaultWs !== 'app') {
      setHasEntered(true);
      sessionStorage.setItem('aura_ui_entered', 'true');
    } else {
      setHasEntered(false);
      sessionStorage.removeItem('aura_ui_entered');
    }

    if (canUseUserApp(meAuth)) {
      await loadAuthenticatedOverview(null);
    }
    return true;
  };

  const COUPLE_REFRESH_COALESCE_MS = 1500;

  const handleRefreshCoupleState = useCallback(
    async (source: 'local' | 'realtime' = 'local') => {
      const now = Date.now();
      if (source === 'local') {
        lastLocalRefreshTriggeredAtRef.current = now;
      } else if (now - lastLocalRefreshTriggeredAtRef.current < COUPLE_REFRESH_COALESCE_MS) {
        // Suppress duplicate SignalR CoupleStateChanged echo from the same local couple transition
        return coupleRefreshInFlightRef.current ?? Promise.resolve();
      }

      if (coupleRefreshInFlightRef.current) {
        if (now - lastCoupleRefreshStartedAtRef.current >= COUPLE_REFRESH_COALESCE_MS) {
          coupleRefreshPendingRef.current = true;
        }
        return coupleRefreshInFlightRef.current;
      }

      const run = (async () => {
        do {
          coupleRefreshPendingRef.current = false;
          lastCoupleRefreshStartedAtRef.current = Date.now();
          const newGen = sessionManager.invalidateContext('couple-refreshed');
          setContextGeneration(newGen);
          selectedHistoryCoupleIdRef.current = null;
          setSelectedHistoryCoupleId(null);
          setSelectedHistoryCoupleDto(null);
          await loadAuthenticatedOverview(null);
        } while (coupleRefreshPendingRef.current);
      })();

      coupleRefreshInFlightRef.current = run;
      try {
        await run;
      } finally {
        if (coupleRefreshInFlightRef.current === run) {
          coupleRefreshInFlightRef.current = null;
        }
      }
    },
    [loadAuthenticatedOverview],
  );

  const handleHeroBackgroundUpdated = useCallback(
    (state?: CoupleHeroBackgroundStateResponse) => {
      if (state) {
        setDashboardData((prev) =>
          prev
            ? {
                ...prev,
                heroBackgroundUrl: state.heroBackgroundUrl ?? null,
                pendingHeroSync: state.pendingHeroSync ?? null,
              }
            : prev,
        );
      } else {
        void loadAuthenticatedOverview(selectedHistoryCoupleIdRef.current);
      }
    },
    [loadAuthenticatedOverview],
  );

  const latestOverviewLoaderRef = useRef(loadAuthenticatedOverview);
  latestOverviewLoaderRef.current = loadAuthenticatedOverview;

  const latestRefreshCoupleRef = useRef(handleRefreshCoupleState);
  latestRefreshCoupleRef.current = handleRefreshCoupleState;

  const latestRefreshUnreadRef = useRef(refreshUnreadCount);
  latestRefreshUnreadRef.current = refreshUnreadCount;

  useEffect(() => {
    realtimeClient.syncSession(
      isAuthenticated && Boolean(profile?.id || currentAuthUser?.id),
      sessionManager.getAuthEpoch(),
    );
  }, [isAuthenticated, profile?.id, currentAuthUser?.id]);

  useEffect(() => {
    if (!isAuthenticated || !(profile?.id || currentAuthUser?.id)) return;
    const subscribedAuthEpoch = sessionManager.getAuthEpoch();

    const refreshHeroDashboardSilently = async () => {
      if (selectedHistoryCoupleIdRef.current) return;
      const gen = sessionManager.getGeneration();
      try {
        const dash = await dashboardApi.get();
        if (gen !== sessionManager.getGeneration() || selectedHistoryCoupleIdRef.current) return;
        setDashboardData(dash);
      } catch {
        // Ignore silent dashboard hero refresh failures
      }
    };

    const refreshPiggySummarySilently = async () => {
      if (selectedHistoryCoupleIdRef.current) return;
      const gen = sessionManager.getGeneration();
      try {
        const [dash, goals] = await Promise.all([
          dashboardApi.get(),
          piggyBankApi.listGoals().catch(() => null),
        ]);
        if (gen !== sessionManager.getGeneration() || selectedHistoryCoupleIdRef.current) return;
        setDashboardData(dash);
        if (goals) {
          setServerPiggyGoals(goals);
        }
      } catch {
        // Ignore silent piggy summary refresh failures
      }
    };

    const revokeLocalSession = () => {
      // Ignore late events after this tab already ended the session (e.g. own password change cleanup).
      if (sessionManager.getAuthEpoch() !== subscribedAuthEpoch) return;
      // This tab is the one changing the password: let the HTTP result decide (success banner vs. revoke notice).
      if (sessionManager.isPasswordChangeInFlight()) {
        sessionManager.deferSessionRevoke(SESSION_REVOKED_NOTICE);
        return;
      }
      void realtimeClient.disconnect();
      sessionManager.clearAuthSession();
      sessionStorage.removeItem('aura_ui_entered');
      setContextGeneration(sessionManager.getGeneration());
      resetAuthenticatedCaches();
      setCurrentAuthUser(null);
      setWorkspaceMode('app');
      setIsAuthenticated(false);
      setIsDemoMode(false);
      setHasEntered(false);
      setActiveTab('dashboard');
      clearWindowHash();
      pushAuthTransition({ mode: 'login', tone: 'error', text: SESSION_REVOKED_NOTICE });
    };

    const handleRealtimeEvent = (event: RealtimeCoupleEventMessage) => {
      if (event.eventType === 'SessionRevoked') {
        revokeLocalSession();
        return;
      }

      if (event.eventType === 'CoupleStateChanged') {
        void latestRefreshCoupleRef.current('realtime');
        return;
      }

      if (event.eventType === 'ContentModerated') {
        setMemoryRefreshNonce((n) => n + 1);
        void latestRefreshUnreadRef.current();
        return;
      }

      if (event.eventType === 'HeroBackgroundChanged') {
        void refreshHeroDashboardSilently();
        void latestRefreshUnreadRef.current();
        return;
      }

      if (event.eventType === 'DatePlanChanged' || event.eventType === 'PiggyBankChanged') {
        void refreshPiggySummarySilently();
        return;
      }

      if (
        event.eventType === 'NotificationChanged' ||
        event.eventType === 'InvitationChanged' ||
        event.eventType === 'DisconnectionChanged' ||
        event.eventType === 'ReportUpdated' ||
        event.eventType === 'SupportTicketUpdated'
      ) {
        void latestRefreshUnreadRef.current();
      }
    };

    const unsubEvent = realtimeClient.subscribe(handleRealtimeEvent);
    const unsubReconnect = realtimeClient.onReconnected(() => {
      if (!selectedHistoryCoupleIdRef.current) {
        void latestOverviewLoaderRef.current(null);
      }
      void latestRefreshUnreadRef.current();
    });

    const handleVisibility = () => {
      if (document.visibilityState === 'visible') {
        void latestRefreshUnreadRef.current();
      }
    };
    const handleStorage = (event: StorageEvent) => {
      if (event.key === null) {
        revokeLocalSession();
        return;
      }
      if (event.key !== 'aura_auth_session_v1') return;

      if (event.newValue === null) {
        revokeLocalSession();
        return;
      }

      let parsed: Partial<StoredAuthSession> | null = null;
      try {
        parsed = JSON.parse(event.newValue) as Partial<StoredAuthSession>;
      } catch {
        parsed = null;
      }

      if (!parsed?.accessToken || !parsed?.refreshToken || !parsed?.user?.id) {
        revokeLocalSession();
        return;
      }

      const activeUserId = currentAuthUser?.id ?? profile?.id ?? null;
      if (activeUserId && parsed.user.id !== activeUserId) {
        void realtimeClient.disconnect();
        sessionManager.syncExternalAccountSwitch(parsed.user.id);
        sessionStorage.removeItem('aura_ui_entered');
        setContextGeneration(sessionManager.getGeneration());
        resetAuthenticatedCaches();
        setCurrentAuthUser(null);
        setWorkspaceMode('app');
        setRestoreError(null);
        setIsAuthenticated(false);
        setIsDemoMode(false);
        setHasEntered(false);
        setActiveTab('dashboard');
        clearWindowHash();
        void runSessionRestoreRef.current();
      }
    };
    document.addEventListener('visibilitychange', handleVisibility);
    window.addEventListener('storage', handleStorage);

    return () => {
      unsubEvent();
      unsubReconnect();
      document.removeEventListener('visibilitychange', handleVisibility);
      window.removeEventListener('storage', handleStorage);
    };
  }, [isAuthenticated, profile?.id, currentAuthUser?.id, resetAuthenticatedCaches, clearWindowHash, pushAuthTransition]);

  const handleSelectCoupleScope = async (coupleId: string | null) => {
    if (coupleId === selectedHistoryCoupleIdRef.current) return;
    const newGen = sessionManager.invalidateContext('couple-history-switched');
    setContextGeneration(newGen);
    selectedHistoryCoupleIdRef.current = coupleId;
    setSelectedHistoryCoupleId(coupleId);
    setSelectedHistoryCoupleDto(null);
    setDashboardData(null);
    setServerPreviewMemories([]);
    setServerPiggyGoals([]);
    await loadAuthenticatedOverview(coupleId);
  };

  const handleEnterDemoMode = () => {
    void realtimeClient.disconnect();
    const newGen = sessionManager.invalidateContext('enter-demo');
    setContextGeneration(newGen);
    resetAuthenticatedCaches();
    sessionManager.setDemoModeActive(true);
    setAuthTransition(null);
    setSessionNotice(null);
    const snap = sessionManager.loadDemoState(DEMO_INITIAL_SNAPSHOT);
    setDemoCouple(snap.couple);
    setDemoMemories(snap.memories);
    setDemoSavingsGoal(snap.savingsGoal);
    setDemoSavingsTransactions(snap.savingsTransactions);
    setDemoPlannerData(snap.plannerData);
    setDemoFoodOptions(snap.foodOptions);
    setDemoLastEaten(snap.lastEaten);
    setIsAuthenticated(false);
    setIsDemoMode(true);
    setHasEntered(true);
    setActiveTab('dashboard');
  };

  const handleLogout = async () => {
    void realtimeClient.disconnect();
    const authSession = sessionManager.getAuthSession();
    if (authSession?.refreshToken && isAuthenticated) {
      try {
        await authApi.logout(authSession.refreshToken);
      } catch {
        // Always clear local session even if server logout fails
      }
    }

    sessionManager.clearAuthSession();
    sessionManager.setDemoModeActive(false);
    sessionStorage.removeItem('aura_ui_entered');
    setContextGeneration(sessionManager.getGeneration());
    resetAuthenticatedCaches();
    setCurrentAuthUser(null);
    setWorkspaceMode('app');
    setRestoreError(null);
    setIsAuthenticated(false);
    setIsDemoMode(false);
    setHasEntered(false);
    setActiveTab('dashboard');
    setAuthTransition(null);
    clearWindowHash();
  };

  const handlePasswordChanged = useCallback(async () => {
    // BE already revoked every refresh token and rotated SecurityStamp, so no server logout call is needed.
    const storedSession = sessionManager.getAuthSession();
    const prefillLogin =
      currentAuthUser?.email ??
      profile?.email ??
      currentAuthUser?.userName ??
      storedSession?.user.email ??
      storedSession?.user.userName ??
      undefined;
    void realtimeClient.disconnect();
    sessionManager.clearAuthSession();
    sessionManager.setDemoModeActive(false);
    sessionStorage.removeItem('aura_ui_entered');
    setContextGeneration(sessionManager.getGeneration());
    resetAuthenticatedCaches();
    setCurrentAuthUser(null);
    setWorkspaceMode('app');
    setRestoreError(null);
    setIsAuthenticated(false);
    setIsDemoMode(false);
    setHasEntered(false);
    setActiveTab('dashboard');
    clearWindowHash();
    pushAuthTransition({
      mode: 'login',
      tone: 'success',
      text: PASSWORD_CHANGED_NOTICE,
      prefillLogin: prefillLogin || undefined,
    });
  }, [
    currentAuthUser?.email,
    currentAuthUser?.userName,
    profile?.email,
    resetAuthenticatedCaches,
    clearWindowHash,
    pushAuthTransition,
  ]);

  const canSwitchToWorkspace = useCallback(
    (mode: WorkspaceMode, user: CurrentUserResponse | null): boolean => {
      if (!user) return false;
      if (mode === 'admin') return canAccessAdminConsole(user);
      if (mode === 'manager') return canAccessManagerConsole(user);
      return canUseUserApp(user);
    },
    [],
  );

  const handleSwitchWorkspace = useCallback(
    (mode: WorkspaceMode) => {
      if (!canSwitchToWorkspace(mode, currentAuthUser)) {
        return;
      }
      activeConsoleSubTabRef.current = undefined;
      setWorkspaceMode(mode);
      setInitialConsoleSubTab(undefined);
      if (mode !== 'app') {
        setHasEntered(true);
        sessionStorage.setItem('aura_ui_entered', 'true');
      } else {
        syncWorkspaceHash('app', activeTab);
      }
    },
    [activeTab, canSwitchToWorkspace, currentAuthUser],
  );

  useEffect(() => {
    if (!isAuthenticated || !currentAuthUser) return;

    const handleHashChange = () => {
      const parsed = parseWorkspaceHash();
      if (!parsed) return;

      if (!canSwitchToWorkspace(parsed.workspace, currentAuthUser)) {
        if (workspaceMode === 'app') {
          syncWorkspaceHash('app', activeTab);
        } else {
          syncWorkspaceHash(workspaceMode, activeConsoleSubTabRef.current);
        }
        return;
      }

      if (parsed.workspace === 'app') {
        const nextTab =
          parsed.subTab && VALID_APP_TABS.has(parsed.subTab) ? parsed.subTab : activeTab;
        activeConsoleSubTabRef.current = undefined;
        setInitialConsoleSubTab(undefined);
        setWorkspaceMode('app');
        setActiveTab(nextTab);
        setHasEntered(true);
        sessionStorage.setItem('aura_ui_entered', 'true');
        if (parsed.subTab && !VALID_APP_TABS.has(parsed.subTab)) {
          syncWorkspaceHash('app', nextTab);
        }
        return;
      }

      setWorkspaceMode(parsed.workspace);
      setHasEntered(true);
      sessionStorage.setItem('aura_ui_entered', 'true');
      if (parsed.subTab) {
        setInitialConsoleSubTab(parsed.subTab);
        setConsoleSubTabNonce((n) => n + 1);
      } else if (workspaceMode === parsed.workspace && activeConsoleSubTabRef.current) {
        syncWorkspaceHash(parsed.workspace, activeConsoleSubTabRef.current);
      } else {
        activeConsoleSubTabRef.current = undefined;
        setInitialConsoleSubTab(undefined);
      }
    };

    window.addEventListener('hashchange', handleHashChange);
    return () => window.removeEventListener('hashchange', handleHashChange);
  }, [
    isAuthenticated,
    currentAuthUser,
    workspaceMode,
    activeTab,
    canSwitchToWorkspace,
  ]);

  const handleLogoutAll = async () => {
    void realtimeClient.disconnect();
    if (isAuthenticated) {
      try {
        await authApi.logoutAll();
      } catch {
        // Proceed to clear local session
      }
    }
    sessionManager.clearAuthSession();
    sessionManager.setDemoModeActive(false);
    sessionStorage.removeItem('aura_ui_entered');
    setContextGeneration(sessionManager.getGeneration());
    resetAuthenticatedCaches();
    setCurrentAuthUser(null);
    setWorkspaceMode('app');
    setRestoreError(null);
    setIsAuthenticated(false);
    setIsDemoMode(false);
    setHasEntered(false);
    setActiveTab('dashboard');
    setAuthTransition(null);
    clearWindowHash();
    setSessionNotice('Đã đăng xuất khỏi tất cả thiết bị.');
  };

  const handleSelectNavTab = useCallback((tab: string) => {
    if (tab !== 'planner') {
      setFocusedPlanId(null);
    }
    if (tab !== 'piggy') {
      setFocusedPiggyGoalId(null);
    }
    setActiveTab(tab);
    setIsMobileMenuOpen(false);
  }, []);

  const handleEnterApp = () => {
    setActiveTab('dashboard');
    setHasEntered(true);
    sessionStorage.setItem('aura_ui_entered', 'true');
  };

  const handleReturnToPairing = () => {
    // Returning to pairing is strictly UI navigation — NEVER disconnects or drops active couple!
    if (isDemoMode) {
      sessionManager.setDemoModeActive(false);
      setIsDemoMode(false);
      setHasEntered(false);
      return;
    }
    setActiveTab('dashboard');
    setHasEntered(false);
    sessionStorage.setItem('aura_ui_entered', 'false');
  };

  const isReadOnlyHistory = isAuthenticated && Boolean(selectedHistoryCoupleId);

  const effectiveCouple: Couple = isDemoMode
    ? demoCouple
    : profile
      ? adaptServerCoupleToView(
          profile,
          isReadOnlyHistory ? selectedHistoryCoupleDto : activeCoupleDto,
          isReadOnlyHistory,
        )
      : EMPTY_UNAUTH_COUPLE;

  const calculateDemoDaysTogether = () => {
    if (demoCouple.startDate === '2023-02-15') return 452;
    const start = new Date(demoCouple.startDate);
    const today = new Date();
    const diffDays = Math.ceil(Math.abs(today.getTime() - start.getTime()) / (1000 * 60 * 60 * 24));
    return Math.max(1, diffDays);
  };

  const effectiveDaysTogether = isDemoMode
    ? calculateDemoDaysTogether()
    : isReadOnlyHistory
      ? selectedHistoryCoupleDto?.daysTogether ?? 0
      : dashboardData?.hasActiveCouple
        ? dashboardData.daysTogether
        : activeCoupleDto?.daysTogether ?? 0;

  const appContextKey = `app-${contextGeneration}-${selectedHistoryCoupleId ?? 'active'}`;

  if (isRestoringSession) {
    return (
      <div className="min-h-screen bg-background flex items-center justify-center text-primary font-body text-sm font-bold">
        Đang khôi phục phiên Aura of Intimacy...
      </div>
    );
  }

  if (restoreError && !isAuthenticated) {
    return (
      <div className="min-h-screen bg-background flex items-center justify-center p-6 font-body">
        <div className="w-full max-w-md rounded-3xl border border-outline-variant/40 bg-white p-8 shadow-xl space-y-4 text-center">
          <Heart className="mx-auto h-10 w-10 text-primary" />
          <h1 className="font-headline text-2xl font-bold text-primary">Tạm mất kết nối máy chủ</h1>
          <p className="rounded-xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
            {restoreError}
          </p>
          <p className="text-xs leading-relaxed text-on-surface-variant">
            Phiên đăng nhập của bạn vẫn được giữ an toàn trên thiết bị. Hãy kiểm tra mạng hoặc thử kết nối lại.
          </p>
          <div className="flex flex-col gap-2.5 pt-2">
            <button
              type="button"
              onClick={() => void runSessionRestore()}
              className="w-full rounded-full bg-primary py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/90 cursor-pointer"
            >
              Thử tải lại
            </button>
            <button
              type="button"
              onClick={() => void handleLogout()}
              className="w-full rounded-full border border-outline-variant bg-white py-2.5 text-xs font-bold text-on-surface-variant hover:text-primary cursor-pointer"
            >
              Đăng xuất
            </button>
          </div>
        </div>
      </div>
    );
  }

  if (isAuthenticated && currentAuthUser && workspaceMode === 'manager' && canAccessManagerConsole(currentAuthUser)) {
    const canReturnToApp = canUseUserApp(currentAuthUser);
    return (
      <>
        <ChunkErrorBoundary
          resetKey={`manager-${appContextKey}`}
          variant="fullscreen"
          sectionLabel="Bảng điều khiển Manager"
          onRetry={managerConsoleLazy.reset}
          onEscape={canReturnToApp ? () => handleSwitchWorkspace('app') : () => void handleLogout()}
          escapeLabel={canReturnToApp ? 'Quay lại User App' : 'Đăng xuất'}
        >
          <Suspense fallback={<RouteLoadingFallback variant="fullscreen" label="Bảng điều khiển Manager" />}>
            <ManagerConsole
              currentAuthUser={currentAuthUser}
              displayName={profile?.displayName ?? currentAuthUser.userName ?? currentAuthUser.email ?? 'Manager'}
              contextKey={appContextKey}
              unreadNotificationsCount={unreadNotificationsCount}
              initialSubTab={initialConsoleSubTab}
              initialSubTabNonce={consoleSubTabNonce}
              onActiveTabChange={(tab) => {
                activeConsoleSubTabRef.current = tab;
              }}
              onSwitchWorkspace={handleSwitchWorkspace}
              onOpenNotifications={() => setIsNotificationsOpen(true)}
              onPasswordChanged={handlePasswordChanged}
              onLogout={() => void handleLogout()}
            />
          </Suspense>
        </ChunkErrorBoundary>
        {isNotificationsOpen && (
          <ChunkErrorBoundary
            resetKey={`notif-manager-${appContextKey}`}
            variant="modal"
            sectionLabel="Thông báo"
            onRetry={notificationsPanelLazy.reset}
            onEscape={() => setIsNotificationsOpen(false)}
            escapeLabel="Đóng"
          >
            <Suspense fallback={<RouteLoadingFallback variant="modal" label="Thông báo" />}>
              <NotificationsPanel
                isOpen={isNotificationsOpen}
                onClose={() => setIsNotificationsOpen(false)}
                contextGeneration={contextGeneration}
                onUnreadCountChange={setUnreadNotificationsCount}
                onNavigateFromNotification={(target) => {
                  if (target === 'support') {
                    setInitialConsoleSubTab('tickets');
                    setConsoleSubTabNonce((n) => n + 1);
                  }
                }}
              />
            </Suspense>
          </ChunkErrorBoundary>
        )}
      </>
    );
  }

  if (isAuthenticated && currentAuthUser && workspaceMode === 'admin' && canAccessAdminConsole(currentAuthUser)) {
    const canReturnToApp = canUseUserApp(currentAuthUser);
    return (
      <>
        <ChunkErrorBoundary
          resetKey={`admin-${appContextKey}`}
          variant="fullscreen"
          sectionLabel="Bảng điều khiển Admin"
          onRetry={adminConsoleLazy.reset}
          onEscape={canReturnToApp ? () => handleSwitchWorkspace('app') : () => void handleLogout()}
          escapeLabel={canReturnToApp ? 'Quay lại User App' : 'Đăng xuất'}
        >
          <Suspense fallback={<RouteLoadingFallback variant="fullscreen" label="Bảng điều khiển Admin" />}>
            <AdminConsole
              currentAuthUser={currentAuthUser}
              displayName={profile?.displayName ?? currentAuthUser.userName ?? currentAuthUser.email ?? 'Admin'}
              unreadNotificationsCount={unreadNotificationsCount}
              initialSubTab={initialConsoleSubTab}
              initialSubTabNonce={consoleSubTabNonce}
              onActiveTabChange={(tab) => {
                activeConsoleSubTabRef.current = tab;
              }}
              onSwitchWorkspace={handleSwitchWorkspace}
              onOpenNotifications={() => setIsNotificationsOpen(true)}
              onPasswordChanged={handlePasswordChanged}
              onLogout={() => void handleLogout()}
            />
          </Suspense>
        </ChunkErrorBoundary>
        {isNotificationsOpen && (
          <ChunkErrorBoundary
            resetKey={`notif-admin-${appContextKey}`}
            variant="modal"
            sectionLabel="Thông báo"
            onRetry={notificationsPanelLazy.reset}
            onEscape={() => setIsNotificationsOpen(false)}
            escapeLabel="Đóng"
          >
            <Suspense fallback={<RouteLoadingFallback variant="modal" label="Thông báo" />}>
              <NotificationsPanel
                isOpen={isNotificationsOpen}
                onClose={() => setIsNotificationsOpen(false)}
                contextGeneration={contextGeneration}
                onUnreadCountChange={setUnreadNotificationsCount}
                onNavigateFromNotification={() => undefined}
              />
            </Suspense>
          </ChunkErrorBoundary>
        )}
      </>
    );
  }

  if (!hasEntered) {
    return (
      <div className="relative">
        {isAuthenticated && currentAuthUser && (canAccessManagerConsole(currentAuthUser) || canAccessAdminConsole(currentAuthUser)) && (
          <div className="fixed top-4 right-4 z-50 flex items-center gap-2 rounded-full bg-white/95 backdrop-blur-md border border-outline-variant/30 px-3 py-1.5 shadow-lg">
            <span className="text-[11px] font-bold text-stone-500 hidden sm:inline">Bàn làm việc:</span>
            {canAccessManagerConsole(currentAuthUser) && (
              <button
                type="button"
                onClick={() => handleSwitchWorkspace('manager')}
                className="inline-flex items-center gap-1 rounded-full bg-[#78555e] text-white px-3 py-1 text-[11px] font-bold hover:opacity-95 cursor-pointer"
              >
                <Shield className="w-3 h-3" /> Manager Console
              </button>
            )}
            {canAccessAdminConsole(currentAuthUser) && (
              <button
                type="button"
                onClick={() => handleSwitchWorkspace('admin')}
                className="inline-flex items-center gap-1 rounded-full bg-stone-900 text-white px-3 py-1 text-[11px] font-bold hover:opacity-95 cursor-pointer"
              >
                <ShieldCheck className="w-3 h-3" /> Admin Console
              </button>
            )}
          </div>
        )}
        <ChunkErrorBoundary
          resetKey={`landing-${contextGeneration}-${isAuthenticated ? 'auth' : 'guest'}`}
          variant="fullscreen"
          sectionLabel="trang Aura of Intimacy"
          onRetry={landingScreenLazy.reset}
        >
          <Suspense fallback={<RouteLoadingFallback variant="fullscreen" label="Aura of Intimacy" />}>
            <LandingScreen
              couple={effectiveCouple}
              currentUser={profile?.userName ?? null}
              currentUserId={profile?.id ?? null}
              isAuthenticated={isAuthenticated}
              coupleHistory={coupleHistory}
              contextGeneration={contextGeneration}
              externalNotice={sessionNotice}
              externalAuthTransition={authTransition}
              isDemoMode={isDemoMode}
              onEnterApp={handleEnterApp}
              onEnterHistoryCouple={(histId) => {
                setActiveTab('dashboard');
                setHasEntered(true);
                sessionStorage.setItem('aura_ui_entered', 'true');
                void handleSelectCoupleScope(histId);
              }}
              onAuthenticated={handleAuthenticated}
              onRefreshCoupleState={() => handleRefreshCoupleState('local')}
              onEnterDemoMode={handleEnterDemoMode}
              onLogout={handleLogout}
              onLogoutAll={handleLogoutAll}
            />
          </Suspense>
        </ChunkErrorBoundary>
      </div>
    );
  }

  const renderTabContent = () => {
    switch (activeTab) {
      case 'dashboard':
        return (
          <DashboardScreen
            couple={effectiveCouple}
            daysTogether={effectiveDaysTogether}
            isDemoMode={isDemoMode}
            isReadOnlyHistory={isReadOnlyHistory}
            currentUserId={profile?.id ?? null}
            contextKey={appContextKey}
            dashboardData={dashboardData}
            isLoading={isDashboardLoading}
            error={dashboardError}
            onRetry={() => void loadAuthenticatedOverview(selectedHistoryCoupleId)}
            onHeroBackgroundUpdated={handleHeroBackgroundUpdated}
            visitedMemories={isDemoMode ? demoMemories : serverPreviewMemories}
            serverPiggyGoals={serverPiggyGoals}
            coupleHistory={coupleHistory}
            onSelectHistoryCouple={(id) => void handleSelectCoupleScope(id)}
            savingsGoal={demoSavingsGoal}
            setSavingsGoal={setDemoSavingsGoal}
            savingsTransactions={demoSavingsTransactions}
            setSavingsTransactions={setDemoSavingsTransactions}
            setActiveTab={handleSelectNavTab}
            onAddMemoryClick={() => {
              setEditingMemory(null);
              setShowAddMemoryModal(true);
            }}
            onOpenPairing={handleReturnToPairing}
          />
        );
      case 'map':
        return (
          <MemoryMapScreen
            couple={effectiveCouple}
            isDemoMode={isDemoMode}
            isReadOnlyHistory={isReadOnlyHistory}
            selectedCoupleId={selectedHistoryCoupleId}
            currentUserId={profile?.id ?? null}
            contextGeneration={contextGeneration}
            refreshNonce={memoryRefreshNonce}
            visitedMemories={demoMemories}
            setVisitedMemories={setDemoMemories}
            onMemoriesChanged={() => {
              if (!selectedHistoryCoupleId) {
                void loadAuthenticatedOverview(null);
              }
            }}
            onAddMemoryClick={() => {
              setEditingMemory(null);
              setShowAddMemoryModal(true);
            }}
            onEditMemoryClick={(mem) => {
              setEditingMemory(mem);
              setShowAddMemoryModal(true);
            }}
            onReportMemory={(memoryId, title) =>
              setReportTarget({ targetType: 'Memory', targetId: memoryId, title })
            }
          />
        );
      case 'food':
        return (
          <FoodRouletteScreen
            couple={effectiveCouple}
            isDemoMode={isDemoMode}
            isReadOnlyHistory={isReadOnlyHistory}
            selectedCoupleId={selectedHistoryCoupleId}
            contextGeneration={contextGeneration}
            foodOptions={demoFoodOptions}
            setFoodOptions={setDemoFoodOptions}
            lastEaten={demoLastEaten}
            setLastEaten={setDemoLastEaten}
          />
        );
      case 'planner':
        return (
          <DatePlannerScreen
            couple={effectiveCouple}
            isDemoMode={isDemoMode}
            isReadOnlyHistory={isReadOnlyHistory}
            selectedCoupleId={selectedHistoryCoupleId}
            currentUserId={profile?.id ?? null}
            contextGeneration={contextGeneration}
            initialSelectedPlanId={focusedPlanId}
            onConsumeFocusedPlan={() => setFocusedPlanId(null)}
            onPlansChanged={() => {
              if (!selectedHistoryCoupleId) {
                void loadAuthenticatedOverview(null);
              }
            }}
            onOpenPiggyGoal={(goalId) => {
              setFocusedPiggyGoalId(goalId);
              setActiveTab('piggy');
            }}
            onReportDiaryNote={(noteId, planTitle) =>
              setReportTarget({ targetType: 'Diary', targetId: noteId, title: `Nhật ký — ${planTitle}` })
            }
            plannerData={demoPlannerData}
            setPlannerData={setDemoPlannerData}
          />
        );
      case 'piggy':
        return (
          <PiggyBankScreen
            couple={effectiveCouple}
            isDemoMode={isDemoMode}
            isReadOnlyHistory={isReadOnlyHistory}
            selectedCoupleId={selectedHistoryCoupleId}
            contextGeneration={contextGeneration}
            initialSelectedGoalId={focusedPiggyGoalId}
            onConsumeFocusedGoal={() => setFocusedPiggyGoalId(null)}
            onGoalsChanged={() => void loadAuthenticatedOverview(selectedHistoryCoupleId)}
            onOpenDatePlan={(datePlanId) => {
              setFocusedPlanId(datePlanId);
              setActiveTab('planner');
            }}
            savingsGoal={demoSavingsGoal}
            setSavingsGoal={setDemoSavingsGoal}
            savingsTransactions={demoSavingsTransactions}
            setSavingsTransactions={setDemoSavingsTransactions}
          />
        );
      case 'support':
        return <SupportCenterScreen isDemoMode={isDemoMode} contextKey={appContextKey} />;
      case 'profile':
        return (
          <PersonalProfileScreen
            couple={effectiveCouple}
            setCouple={setDemoCouple}
            setActiveTab={handleSelectNavTab}
            isDemoMode={isDemoMode}
            contextGeneration={contextGeneration}
            profile={profile}
            onProfileUpdated={(updated) => {
              setProfile(updated);
              void loadAuthenticatedOverview(selectedHistoryCoupleId);
            }}
            onPasswordChanged={handlePasswordChanged}
            onLogout={handleLogout}
            onLogoutAll={handleLogoutAll}
          />
        );
      default:
        return null;
    }
  };

  return (
    <div className="flex h-dvh overflow-hidden bg-background">
      {/* 1. DESKTOP NAVIGATION SIDEBAR */}
      <Sidebar
        activeTab={activeTab}
        setActiveTab={handleSelectNavTab}
        couple={effectiveCouple}
        daysTogether={effectiveDaysTogether}
        isDemoMode={isDemoMode}
        isReadOnlyHistory={isReadOnlyHistory}
        unreadNotificationsCount={unreadNotificationsCount}
        contextKey={appContextKey}
        canAccessManager={canAccessManagerConsole(currentAuthUser)}
        canAccessAdmin={canAccessAdminConsole(currentAuthUser)}
        onSwitchWorkspace={handleSwitchWorkspace}
        onAddMemoryClick={() => {
          setEditingMemory(null);
          setShowAddMemoryModal(true);
        }}
        onReturnToPairing={handleReturnToPairing}
        onProfileClick={() => setActiveTab('profile')}
        onOpenNotifications={() => setIsNotificationsOpen(true)}
      />

      {/* 2. MAIN HUB CANVAS CONTENT AREA */}
      <main className="flex-1 flex flex-col h-full relative overflow-hidden">
        {isDemoMode && (
          <div className="bg-amber-50 border-b border-amber-200 px-6 py-2 flex flex-col sm:flex-row sm:items-center justify-between gap-2 text-xs text-amber-800 font-medium z-40 shadow-[0_1px_3px_rgba(0,0,0,0.05)] shrink-0">
            <div className="flex items-center gap-2">
              <span className="flex h-2 w-2 rounded-full bg-amber-500 animate-pulse" />
              <span>
                Bạn đang trải nghiệm <strong>Chế độ xem thử (Demo)</strong>. Dữ liệu chỉ lưu cục bộ tách biệt, không chạm tài khoản thật.
              </span>
            </div>
            <button
              type="button"
              onClick={() => void handleLogout()}
              className="bg-amber-600 hover:bg-amber-700 text-white font-bold px-3 py-1.5 rounded-full transition-all text-[11px] whitespace-nowrap self-start sm:self-auto cursor-pointer"
            >
              Đăng ký / Đăng nhập ngay
            </button>
          </div>
        )}

        {/* Authenticated Couple / History Context Bar */}
        {isAuthenticated && (coupleHistory.length > 0 || activeCoupleDto) && (
          <div className="bg-white/90 border-b border-outline-variant/20 px-6 py-2.5 flex flex-wrap items-center justify-between gap-2 text-xs z-30 shrink-0">
            <div className="flex items-center gap-2 font-semibold text-on-surface-variant">
              {isReadOnlyHistory ? (
                <>
                  <Lock className="w-3.5 h-3.5 text-error shrink-0" />
                  <span className="text-error font-bold">
                    Chế độ Lịch sử (Chỉ đọc) — {effectiveCouple.name1} & {effectiveCouple.name2}
                  </span>
                </>
              ) : activeCoupleDto ? (
                <>
                  <Heart className="w-3.5 h-3.5 text-primary fill-primary/30 shrink-0" />
                  <span>
                    Không gian hiện tại: <strong>{effectiveCouple.name1} & {effectiveCouple.name2}</strong>
                  </span>
                </>
              ) : (
                <>
                  <History className="w-3.5 h-3.5 text-secondary shrink-0" />
                  <span>Không gian hiện tại: Chưa ghép đôi (Có {coupleHistory.length} lịch sử cặp đôi cũ)</span>
                </>
              )}
            </div>

            {coupleHistory.length > 0 && (
              <div className="flex items-center gap-2">
                <label htmlFor="couple-history-selector" className="text-[11px] font-bold text-secondary">
                  Xem phạm vi:
                </label>
                <select
                  id="couple-history-selector"
                  value={selectedHistoryCoupleId ?? ''}
                  onChange={(e) => void handleSelectCoupleScope(e.target.value || null)}
                  className="rounded-full border border-outline-variant bg-surface-container-low px-3 py-1 text-xs font-bold text-primary outline-none focus:border-primary"
                >
                  <option value="">
                    {activeCoupleDto ? 'Couple hiện tại (Đang hoạt động)' : 'Không gian cá nhân hiện tại'}
                  </option>
                  {coupleHistory.map((h) => (
                    <option key={h.id} value={h.id}>
                      Lịch sử: {h.members.map((m) => m.displayName).join(' & ')} (
                      {formatDateOnlyDisplay(h.relationshipStartDate)} • {h.daysTogether} ngày) [Chỉ đọc]
                    </option>
                  ))}
                </select>
              </div>
            )}
          </div>
        )}

        {/* MOBILE TOP BAR (Hidden on desktop) */}
        <header className="lg:hidden flex justify-between items-center w-full px-6 py-4 bg-white/80 backdrop-blur-md border-b border-outline-variant/20 sticky top-0 z-30 shadow-[0_2px_8px_rgba(183,110,121,0.06)]">
          <button
            type="button"
            onClick={() => setIsMobileMenuOpen(!isMobileMenuOpen)}
            className="text-primary hover:scale-105 transition-transform cursor-pointer"
          >
            <Menu className="w-6 h-6" />
          </button>

          <div className="flex items-center gap-1">
            <Heart className="w-5 h-5 text-primary fill-primary/20 heart-pulse" />
            <span className="font-headline text-lg font-bold text-primary">Aura of Intimacy</span>
          </div>

          <div className="flex items-center gap-2">
            {!isDemoMode && (
              <button
                type="button"
                onClick={() => setIsNotificationsOpen(true)}
                aria-label="Mở thông báo"
                className="relative p-1.5 text-primary cursor-pointer"
              >
                <Bell className="w-5 h-5" />
                {unreadNotificationsCount > 0 && (
                  <span className="absolute top-0 right-0 h-2.5 w-2.5 rounded-full bg-error" />
                )}
              </button>
            )}
            <AuthImage
              className="w-8 h-8 rounded-full object-cover border border-primary/25"
              src={effectiveCouple.avatar1}
              fallbackSrc={isDemoMode ? DEFAULT_USER_AVATAR_FALLBACK : undefined}
              alt={effectiveCouple.name1}
              contextKey={appContextKey}
            />
          </div>
        </header>

        {/* MOBILE SLIDE-IN NAV DRAWER */}
        {isMobileMenuOpen && (
          <div
            className="fixed inset-0 bg-primary/20 backdrop-blur-sm z-50 lg:hidden"
            onClick={() => setIsMobileMenuOpen(false)}
          >
            <div
              className="w-72 bg-surface-container h-full p-6 space-y-6 flex flex-col justify-between overflow-y-auto animate-in slide-in-from-left duration-300"
              onClick={(e) => e.stopPropagation()}
            >
              <div>
                <div className="flex justify-between items-center mb-6 border-b border-outline-variant/10 pb-4">
                  <div className="flex items-center gap-2">
                    <Heart className="w-6 h-6 text-primary fill-primary/10" />
                    <span className="font-headline text-lg font-bold text-primary">Menu</span>
                  </div>
                  <button
                    type="button"
                    onClick={() => setIsMobileMenuOpen(false)}
                    className="text-on-surface-variant"
                  >
                    <X className="w-5 h-5" />
                  </button>
                </div>

                <nav className="space-y-2">
                  {[
                    { id: 'dashboard', name: 'Dashboard', icon: LayoutDashboard },
                    { id: 'map', name: 'Memory Map', icon: Map },
                    { id: 'food', name: 'Food Roulette', icon: Utensils },
                    { id: 'planner', name: 'Date Planner', icon: CalendarDays },
                    { id: 'piggy', name: 'Piggy Bank', icon: PiggyIcon },
                    ...(!isDemoMode ? [{ id: 'support', name: 'Hỗ trợ & Báo cáo', icon: LifeBuoy }] : []),
                  ].map((item) => {
                    const Icon = item.icon;
                    const isActive = activeTab === item.id;
                    return (
                      <button
                        key={item.id}
                        type="button"
                        onClick={() => handleSelectNavTab(item.id)}
                        className={`w-full flex items-center gap-4 px-4 py-3 rounded-full transition-all ${
                          isActive
                            ? 'bg-primary-container text-on-primary-container font-bold shadow-sm'
                            : 'text-on-surface-variant hover:bg-surface-variant/50 font-medium'
                        }`}
                      >
                        <Icon className="w-5 h-5" />
                        <span className="font-body text-sm">{item.name}</span>
                      </button>
                    );
                  })}
                </nav>
              </div>

              <div className="space-y-3">
                <button
                  type="button"
                  disabled={!isDemoMode && (!effectiveCouple.isConnected || isReadOnlyHistory)}
                  onClick={() => {
                    setIsMobileMenuOpen(false);
                    setEditingMemory(null);
                    setShowAddMemoryModal(true);
                  }}
                  className="w-full bg-primary text-on-primary font-bold py-3 px-4 rounded-full shadow flex items-center justify-center gap-2 disabled:opacity-45"
                >
                  <Plus className="w-4 h-4" />
                  <span>Add New Memory</span>
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setIsMobileMenuOpen(false);
                    setActiveTab('profile');
                  }}
                  className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all flex items-center justify-center gap-2 cursor-pointer"
                >
                  <Heart className="w-4 h-4" />
                  <span>Chỉnh sửa hồ sơ cá nhân</span>
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setIsMobileMenuOpen(false);
                    handleReturnToPairing();
                  }}
                  className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all flex items-center justify-center gap-2 cursor-pointer"
                >
                  <LogOut className="w-4 h-4" />
                  <span>Quay lại Trang ghép</span>
                </button>
                {!isDemoMode &&
                  isAuthenticated &&
                  (canAccessManagerConsole(currentAuthUser) || canAccessAdminConsole(currentAuthUser)) && (
                    <div className="grid grid-cols-2 gap-2">
                      {canAccessManagerConsole(currentAuthUser) && (
                        <button
                          type="button"
                          onClick={() => {
                            setIsMobileMenuOpen(false);
                            handleSwitchWorkspace('manager');
                          }}
                          className="flex items-center justify-center gap-1.5 rounded-full bg-[#78555e]/12 hover:bg-[#78555e] text-[#78555e] hover:text-white font-bold py-2.5 px-3 text-xs transition cursor-pointer"
                        >
                          <Shield className="w-3.5 h-3.5" />
                          <span>Manager</span>
                        </button>
                      )}
                      {canAccessAdminConsole(currentAuthUser) && (
                        <button
                          type="button"
                          onClick={() => {
                            setIsMobileMenuOpen(false);
                            handleSwitchWorkspace('admin');
                          }}
                          className="flex items-center justify-center gap-1.5 rounded-full bg-stone-900/10 hover:bg-stone-900 text-stone-800 hover:text-white font-bold py-2.5 px-3 text-xs transition cursor-pointer"
                        >
                          <ShieldCheck className="w-3.5 h-3.5" />
                          <span>Admin</span>
                        </button>
                      )}
                    </div>
                  )}
              </div>
            </div>
          </div>
        )}

        {/* CONTAINER VIEWPORTS */}
        <div className="flex-1 overflow-y-auto custom-scrollbar px-6 md:px-10 pb-28 lg:pb-12 pt-2">
          <ChunkErrorBoundary
            resetKey={`${workspaceMode}-${activeTab}-${appContextKey}`}
            variant="embedded"
            sectionLabel={TAB_SECTION_LABELS[activeTab] ?? 'màn hình này'}
            onRetry={resetFailedAppTabChunks}
          >
            <Suspense
              fallback={
                <RouteLoadingFallback
                  variant="embedded"
                  label={TAB_SECTION_LABELS[activeTab] ?? 'màn hình'}
                />
              }
            >
              {renderTabContent()}
            </Suspense>
          </ChunkErrorBoundary>
        </div>

        {/* 3. MOBILE FLOATING BOTTOM NAVBAR */}
        <nav className="lg:hidden fixed bottom-0 left-0 w-full z-40 flex justify-around items-center px-3 pb-5 pt-2 bg-white/90 backdrop-blur-lg border-t border-outline-variant/15 shadow-[0_-4px_12px_rgba(183,110,121,0.08)] rounded-t-3xl select-none">
          {[
            { id: 'dashboard', label: 'Home', icon: LayoutDashboard },
            { id: 'map', label: 'Map', icon: Map },
            { id: 'food', label: 'Food', icon: Utensils },
            { id: 'planner', label: 'Plan', icon: CalendarDays },
            { id: 'piggy', label: 'Piggy', icon: PiggyIcon },
          ].map((item) => {
            const Icon = item.icon;
            const isActive = activeTab === item.id;
            return (
              <button
                key={item.id}
                type="button"
                onClick={() => handleSelectNavTab(item.id)}
                className={`flex flex-col items-center justify-center py-1 transition-all ${
                  isActive ? 'text-primary scale-110' : 'text-on-surface-variant/60 hover:text-primary'
                }`}
              >
                <div className={`p-1.5 rounded-full ${isActive ? 'bg-primary-container text-on-primary-container shadow-sm' : ''}`}>
                  <Icon className="w-5 h-5" />
                </div>
                <span className="font-body text-[10px] font-bold mt-1 uppercase tracking-widest">{item.label}</span>
              </button>
            );
          })}
        </nav>
      </main>

      {/* CENTRAL CREATE / EDIT MEMORY MODAL */}
      {showAddMemoryModal && (
        <ChunkErrorBoundary
          resetKey={`memory-modal-${editingMemory?.id ?? 'new'}-${appContextKey}`}
          variant="modal"
          sectionLabel="Biểu mẫu Kỷ niệm"
          onRetry={memoryFormModalLazy.reset}
          onEscape={() => {
            setShowAddMemoryModal(false);
            setEditingMemory(null);
          }}
          escapeLabel="Đóng"
        >
          <Suspense fallback={<RouteLoadingFallback variant="modal" label="Biểu mẫu Kỷ niệm" />}>
            <MemoryFormModal
              isOpen={showAddMemoryModal}
              isDemoMode={isDemoMode}
              editingMemory={editingMemory}
              contextGeneration={contextGeneration}
              onClose={() => {
                setShowAddMemoryModal(false);
                setEditingMemory(null);
              }}
              onSavedServerMemory={async () => {
                setMemoryRefreshNonce((n) => n + 1);
                await loadAuthenticatedOverview(selectedHistoryCoupleId);
                setActiveTab('map');
              }}
              onSaveDemoMemory={(mem) => {
                setDemoMemories((prev) =>
                  editingMemory ? prev.map((m) => (m.id === mem.id ? mem : m)) : [mem, ...prev],
                );
                setActiveTab('map');
              }}
            />
          </Suspense>
        </ChunkErrorBoundary>
      )}

      {/* REPORT CONTENT MODAL (Phase 3 UC-16) */}
      {isAuthenticated && reportTarget && (
        <ChunkErrorBoundary
          resetKey={`report-modal-${reportTarget.targetType}-${reportTarget.targetId}`}
          variant="modal"
          sectionLabel="Báo cáo nội dung"
          onRetry={reportContentModalLazy.reset}
          onEscape={() => setReportTarget(null)}
          escapeLabel="Đóng"
        >
          <Suspense fallback={<RouteLoadingFallback variant="modal" label="Báo cáo nội dung" />}>
            <ReportContentModal
              isOpen={Boolean(reportTarget)}
              targetType={reportTarget.targetType}
              targetId={reportTarget.targetId}
              targetTitle={reportTarget.title}
              onClose={() => setReportTarget(null)}
            />
          </Suspense>
        </ChunkErrorBoundary>
      )}

      {/* NOTIFICATIONS DRAWER */}
      {isAuthenticated && isNotificationsOpen && (
        <ChunkErrorBoundary
          resetKey={`notif-app-${appContextKey}`}
          variant="modal"
          sectionLabel="Thông báo"
          onRetry={notificationsPanelLazy.reset}
          onEscape={() => setIsNotificationsOpen(false)}
          escapeLabel="Đóng"
        >
          <Suspense fallback={<RouteLoadingFallback variant="modal" label="Thông báo" />}>
            <NotificationsPanel
              isOpen={isNotificationsOpen}
              onClose={() => setIsNotificationsOpen(false)}
              contextGeneration={contextGeneration}
              onUnreadCountChange={setUnreadNotificationsCount}
              onNavigateFromNotification={(target) => {
                if (target === 'pairing') {
                  handleReturnToPairing();
                } else {
                  setActiveTab(target);
                }
              }}
            />
          </Suspense>
        </ChunkErrorBoundary>
      )}
    </div>
  );
}
