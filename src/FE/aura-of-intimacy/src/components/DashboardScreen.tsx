import React, { ChangeEvent, useRef, useState } from 'react';
import { AnimatePresence, motion, useReducedMotion } from 'motion/react';
import {
  Heart,
  Calendar,
  PiggyBank as PiggyIcon,
  Lightbulb,
  Sparkles,
  ArrowRight,
  Camera,
  UserRound,
  DollarSign,
  TrendingUp,
  MapPin,
  Loader2,
  RefreshCw,
  History,
  Check,
  X,
  Clock,
  RotateCcw,
} from 'lucide-react';
import { Couple, MemoryLocation, SavingsGoal, SavingsTransaction } from '../types';
import { couplesApi, filesApi } from '../api/endpoints';
import { sessionManager } from '../api/sessionManager';
import {
  CoupleHeroBackgroundStateResponse,
  CoupleHistorySummaryResponse,
  DashboardResponse,
  PiggyBankGoalSummaryResponse,
} from '../api/types';
import { formatDateOnlyDisplay } from '../utils/dateTime';
import { formatApiErrorMessage, formatMoney, isAbortError } from '../api/adapters';
import AuthImage from './AuthImage';

interface DashboardScreenProps {
  couple: Couple;
  daysTogether: number;
  isDemoMode: boolean;
  isReadOnlyHistory: boolean;
  currentUserId: string | null;
  contextKey: string;
  dashboardData: DashboardResponse | null;
  isLoading: boolean;
  error: string | null;
  onRetry: () => void;
  onHeroBackgroundUpdated: (state?: CoupleHeroBackgroundStateResponse) => void;
  visitedMemories: MemoryLocation[];
  serverPiggyGoals: PiggyBankGoalSummaryResponse[];
  coupleHistory: CoupleHistorySummaryResponse[];
  onSelectHistoryCouple: (coupleId: string) => void;
  // Demo mode state props
  savingsGoal: SavingsGoal;
  setSavingsGoal: React.Dispatch<React.SetStateAction<SavingsGoal>>;
  savingsTransactions: SavingsTransaction[];
  setSavingsTransactions: React.Dispatch<React.SetStateAction<SavingsTransaction[]>>;
  setActiveTab: (tab: string) => void;
  onAddMemoryClick: () => void;
  onOpenPairing: () => void;
}

/**
 * Pure abstract non-scenery Aura velvet backdrop with gentle continuous light motion,
 * displayed when a user has not set (or declined syncing) a custom hero background.
 */
function AnimatedDefaultHeroBackdrop({ reduceMotion }: { reduceMotion: boolean }) {
  return (
    <div
      className="absolute inset-0 overflow-hidden bg-gradient-to-br from-[#3b2029] via-[#6e4651] to-[#8c4b55]"
      aria-hidden="true"
    >
      <motion.div
        className="absolute -top-24 -left-20 h-80 w-80 rounded-full bg-[#ffb8c6]/35 blur-3xl"
        animate={
          reduceMotion
            ? undefined
            : { x: [0, 56, -18, 0], y: [0, 32, 12, 0], scale: [1, 1.16, 0.94, 1] }
        }
        transition={{ duration: 15, repeat: Infinity, ease: 'easeInOut' }}
      />
      <motion.div
        className="absolute -bottom-28 -right-16 h-96 w-96 rounded-full bg-[#ffdca8]/30 blur-3xl"
        animate={
          reduceMotion
            ? undefined
            : { x: [0, -64, 20, 0], y: [0, -40, 14, 0], scale: [1, 1.18, 0.92, 1] }
        }
        transition={{ duration: 18, repeat: Infinity, ease: 'easeInOut' }}
      />
      <motion.div
        className="absolute top-1/3 left-1/2 -translate-x-1/2 h-64 w-96 rounded-full bg-[#d98796]/25 blur-3xl"
        animate={
          reduceMotion
            ? undefined
            : { opacity: [0.45, 0.8, 0.45], scale: [0.95, 1.12, 0.95] }
        }
        transition={{ duration: 11, repeat: Infinity, ease: 'easeInOut' }}
      />
      <motion.div
        className="absolute inset-0 bg-[radial-gradient(circle_at_30%_30%,rgba(255,255,255,0.14),transparent_52%),radial-gradient(circle_at_75%_70%,rgba(254,252,207,0.12),transparent_55%)]"
        animate={reduceMotion ? undefined : { opacity: [0.7, 1, 0.7] }}
        transition={{ duration: 9, repeat: Infinity, ease: 'easeInOut' }}
      />
    </div>
  );
}

export default function DashboardScreen({
  couple,
  daysTogether,
  isDemoMode,
  isReadOnlyHistory,
  currentUserId,
  contextKey,
  dashboardData,
  isLoading,
  error,
  onRetry,
  onHeroBackgroundUpdated,
  visitedMemories,
  serverPiggyGoals,
  coupleHistory,
  onSelectHistoryCouple,
  savingsGoal,
  setSavingsGoal,
  savingsTransactions,
  setSavingsTransactions,
  setActiveTab,
  onAddMemoryClick,
  onOpenPairing,
}: DashboardScreenProps) {
  const shouldReduceMotion = Boolean(useReducedMotion());
  const heroFileInputRef = useRef<HTMLInputElement | null>(null);
  const [isHeroMutating, setIsHeroMutating] = useState(false);
  const [heroActionNotice, setHeroActionNotice] = useState<string | null>(null);
  const [heroActionError, setHeroActionError] = useState<string | null>(null);

  const soloSince = new Date(couple.soloSince ?? couple.startDate);
  const soloSinceLabel = Number.isNaN(soloSince.getTime())
    ? 'hôm nay'
    : soloSince.toLocaleDateString('vi-VN');

  // Demo Savings Deposit Modal State (only used in Demo mode)
  const [showSavingsModal, setShowSavingsModal] = useState(false);
  const [depositAmount, setDepositAmount] = useState('');
  const [depositNote, setDepositNote] = useState('');
  const [depositor, setDepositor] = useState(couple.name1);

  const canManageHeroBackground =
    !isDemoMode && !isReadOnlyHistory && Boolean(dashboardData?.hasActiveCouple);
  const effectiveHeroBackgroundUrl =
    !isDemoMode && !isReadOnlyHistory ? (dashboardData?.heroBackgroundUrl ?? null) : null;
  const pendingHeroSync =
    !isDemoMode && !isReadOnlyHistory && dashboardData?.pendingHeroSync?.status === 'Pending'
      ? dashboardData.pendingHeroSync
      : null;

  const handleHeroFileSelect = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file || !canManageHeroBackground) return;

    const gen = sessionManager.getGeneration();
    setIsHeroMutating(true);
    setHeroActionError(null);
    setHeroActionNotice(null);
    try {
      const uploaded = await filesApi.upload(file, 'CoupleHeroBackground');
      if (gen !== sessionManager.getGeneration()) return;
      const updatedState = await couplesApi.setHeroBackground(uploaded.id);
      if (gen !== sessionManager.getGeneration()) return;
      onHeroBackgroundUpdated(updatedState);
      setHeroActionNotice('Đã cập nhật ảnh nền phía bạn và gửi thông báo đồng bộ cho người ấy.');
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setHeroActionError(formatApiErrorMessage(err, 'Không thể tải hoặc cập nhật ảnh nền trang chủ.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsHeroMutating(false);
      }
    }
  };

  React.useEffect(() => {
    setHeroActionNotice(null);
    setHeroActionError(null);
  }, [contextKey]);

  const handleRespondHeroSync = async (approve: boolean) => {
    if (!pendingHeroSync || !canManageHeroBackground) return;
    const hadOwnHeroBeforeRespond = Boolean(effectiveHeroBackgroundUrl);
    const gen = sessionManager.getGeneration();
    setIsHeroMutating(true);
    setHeroActionError(null);
    setHeroActionNotice(null);
    try {
      const updatedState = await couplesApi.respondToHeroBackgroundSync(pendingHeroSync.id, approve);
      if (gen !== sessionManager.getGeneration()) return;
      onHeroBackgroundUpdated(updatedState);
      setHeroActionNotice(
        approve
          ? 'Đã đồng bộ ảnh nền mới với người ấy!'
          : hadOwnHeroBeforeRespond
            ? 'Bạn đã giữ nguyên ảnh nền hiện tại của phía mình.'
            : 'Bạn đã giữ nền mặc định cho phía mình. Ảnh của người ấy vẫn được giữ nguyên.',
      );
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setHeroActionError(formatApiErrorMessage(err, 'Không thể phản hồi lời mời đồng bộ ảnh nền.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsHeroMutating(false);
      }
    }
  };

  const handleClearHeroBackground = async () => {
    if (!canManageHeroBackground || !effectiveHeroBackgroundUrl) return;
    const gen = sessionManager.getGeneration();
    setIsHeroMutating(true);
    setHeroActionError(null);
    setHeroActionNotice(null);
    try {
      const updatedState = await couplesApi.clearHeroBackground();
      if (gen !== sessionManager.getGeneration()) return;
      onHeroBackgroundUpdated(updatedState);
      setHeroActionNotice('Đã đưa ảnh nền trang chủ phía bạn về nền mặc định.');
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setHeroActionError(formatApiErrorMessage(err, 'Không thể khôi phục nền mặc định.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsHeroMutating(false);
      }
    }
  };

  const handleDemoDeposit = (e: React.FormEvent) => {
    e.preventDefault();
    const amount = parseFloat(depositAmount);
    if (Number.isNaN(amount) || amount <= 0) return;

    const updatedAmount = Math.min(savingsGoal.targetAmount, savingsGoal.currentAmount + amount);
    setSavingsGoal({
      ...savingsGoal,
      currentAmount: updatedAmount,
    });

    const newTx: SavingsTransaction = {
      id: Math.random().toString(),
      amount,
      date: new Date().toLocaleDateString('vi-VN'),
      note: depositNote.trim() || 'Gửi tiết kiệm chung 💖',
      sender: depositor,
    };
    setSavingsTransactions([newTx, ...savingsTransactions]);
    setDepositAmount('');
    setDepositNote('');
    setShowSavingsModal(false);
  };

  if (!isDemoMode && isLoading && !dashboardData && !isReadOnlyHistory) {
    return (
      <div className="flex flex-col items-center justify-center py-24 text-on-surface-variant gap-3">
        <Loader2 className="w-8 h-8 animate-spin text-primary" />
        <p className="font-body text-sm font-semibold">Đang tải không gian Aura của bạn...</p>
      </div>
    );
  }

  if (!isDemoMode && error && !dashboardData && !isReadOnlyHistory) {
    return (
      <div className="max-w-xl mx-auto my-12 rounded-3xl border border-error/25 bg-white p-8 text-center shadow-md space-y-4">
        <p className="font-body text-sm font-semibold text-on-error-container bg-error-container px-4 py-3 rounded-xl">
          {error}
        </p>
        <button
          type="button"
          onClick={onRetry}
          className="inline-flex items-center gap-2 rounded-full bg-primary px-6 py-2.5 text-xs font-bold text-on-primary cursor-pointer"
        >
          <RefreshCw className="w-4 h-4" />
          Thử lại
        </button>
      </div>
    );
  }

  // Solo / Unpaired State (both Demo un-connected and Authenticated hasActiveCouple=false when not browsing history)
  if (!couple.isConnected && !isReadOnlyHistory) {
    return (
      <div className="flex-grow">
        <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
          <div>
            <h2 className="font-headline text-3xl font-bold text-primary">Xin chào, {couple.name1}</h2>
            <p className="font-body text-sm text-on-surface-variant font-medium">
              Không gian này đang chờ một câu chuyện mới bắt đầu.
            </p>
          </div>
        </header>

        <section className="max-w-5xl mx-auto">
          <div className="relative overflow-hidden rounded-3xl border-[10px] border-white bg-gradient-to-br from-primary-container/65 via-surface-container-low to-secondary-container/50 px-6 py-16 text-center shadow-2xl md:px-12 md:py-24">
            <div className="absolute -top-14 -left-10 h-40 w-40 rounded-full bg-white/45 blur-2xl" />
            <div className="absolute -bottom-16 -right-10 h-48 w-48 rounded-full bg-primary/15 blur-2xl" />
            <div className="relative mx-auto max-w-lg">
              <div className="mx-auto mb-6 flex h-20 w-20 items-center justify-center rounded-full border-4 border-white bg-white/70 text-primary shadow-lg">
                <UserRound className="h-9 w-9" />
              </div>
              <span className="font-body text-xs font-bold uppercase tracking-[0.2em] text-secondary">
                Góc riêng của bạn
              </span>
              <h3 className="mt-3 font-headline text-4xl font-bold text-primary md:text-5xl">
                Bạn vẫn đang một mình
              </h3>
              <p className="mx-auto mt-4 max-w-md font-body text-base leading-relaxed text-on-surface-variant">
                {isDemoMode
                  ? `Từ ngày ${soloSinceLabel}, Aura là nơi để bạn hoàn thiện bản thân trước khi cùng ai đó lưu giữ những điều đẹp đẽ.`
                  : `Aura ID của bạn: ${couple.id1}. Hãy hoàn thiện hồ sơ cá nhân hoặc quay lại trang ghép đôi để kết nối cùng người ấy.`}
              </p>
              <div className="mt-8 flex flex-wrap justify-center gap-3">
                {!couple.profileCompleted && (
                  <button
                    type="button"
                    onClick={() => setActiveTab('profile')}
                    className="inline-flex items-center justify-center gap-2 rounded-full bg-primary px-6 py-3 font-body text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 cursor-pointer"
                  >
                    Hoàn thiện hồ sơ cá nhân <ArrowRight className="h-4 w-4" />
                  </button>
                )}
                {!isDemoMode && (
                  <button
                    type="button"
                    onClick={onOpenPairing}
                    className="inline-flex items-center justify-center gap-2 rounded-full border border-primary bg-white px-6 py-3 font-body text-sm font-bold text-primary shadow-sm transition hover:bg-primary-container/40 cursor-pointer"
                  >
                    Đi tới Trang ghép đôi
                  </button>
                )}
              </div>
            </div>
          </div>
        </section>

        {!isDemoMode && coupleHistory.length > 0 && (
          <section className="mx-auto mt-8 max-w-5xl rounded-3xl border border-primary-container/50 bg-white p-7 shadow-sm md:p-8 space-y-4">
            <h4 className="font-headline text-xl font-bold text-primary flex items-center gap-2">
              <History className="w-5 h-5" />
              Lịch sử cặp đôi trước đây (Chỉ đọc)
            </h4>
            <div className="grid gap-3 sm:grid-cols-2">
              {coupleHistory.map((item) => (
                <div
                  key={item.id}
                  className="flex items-center justify-between gap-3 rounded-2xl border border-outline-variant/30 bg-surface-container-low p-4"
                >
                  <div className="min-w-0">
                    <p className="font-headline text-base font-bold text-primary truncate">
                      {item.members.map((m) => m.displayName).join(' & ')}
                    </p>
                    <p className="font-body text-xs text-on-surface-variant">
                      Từ {formatDateOnlyDisplay(item.relationshipStartDate)} • {item.daysTogether} ngày • {item.status}
                    </p>
                  </div>
                  <button
                    type="button"
                    onClick={() => onSelectHistoryCouple(item.id)}
                    className="rounded-full bg-primary px-4 py-2 text-xs font-bold text-on-primary hover:bg-primary/90 cursor-pointer shrink-0"
                  >
                    Xem lịch sử
                  </button>
                </div>
              ))}
            </div>
          </section>
        )}

        <section className="mx-auto mt-8 max-w-5xl rounded-3xl border border-primary-container/50 bg-white p-7 shadow-sm md:p-8">
          <h4 className="font-headline text-xl font-bold text-tertiary">Khi nào bạn sẵn sàng</h4>
          <p className="mt-2 font-body text-sm leading-relaxed text-on-surface-variant">
            Chỉnh sửa tên và ảnh đại diện để Aura phản ánh đúng bạn. Khi muốn kết nối, bạn có thể quay lại trang ghép đôi từ thanh bên hoặc hồ sơ.
          </p>
        </section>
      </div>
    );
  }

  const topServerGoal = serverPiggyGoals[0] ?? null;
  const upcomingMilestones = dashboardData?.upcomingMilestones ?? [];
  const nearestMilestone = upcomingMilestones[0] ?? null;
  const summaries = dashboardData?.summaries;
  const effectiveDaysTogether = dashboardData?.hasActiveCouple ? dashboardData.daysTogether : daysTogether;
  const startDateDisplay = formatDateOnlyDisplay(
    dashboardData?.couple?.relationshipStartDate?.trim() || couple.startDate?.trim() || null,
  );

  return (
    <div className="flex-grow">
      {/* Top Welcome App Bar */}
      <header className="flex flex-wrap justify-between items-center gap-4 w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">
            Xin chào, {couple.name1} & {couple.name2}
          </h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">
            {isReadOnlyHistory
              ? 'Đang xem lại kỷ niệm cặp đôi đã kết thúc (Chế độ chỉ đọc)'
              : 'Hôm nay của hai bạn thế nào? ✨'}
          </p>
        </div>

        {!isDemoMode && (
          <button
            type="button"
            onClick={onRetry}
            disabled={isLoading}
            className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant/40 bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
            Làm mới
          </button>
        )}
      </header>

      {error && (
        <div className="max-w-5xl mx-auto mb-6 rounded-2xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
          {error}
        </div>
      )}

      {/* Hero: Days Counter Card (Polaroid Style) */}
      <section className="mb-12 max-w-5xl mx-auto">
        <div className="relative group select-none">
          <div className="relative overflow-hidden rounded-3xl h-[380px] md:h-[480px] shadow-2xl border-[10px] border-white soft-float transition-all duration-700 hover:rotate-1">
            <AnimatePresence mode="wait">
              {effectiveHeroBackgroundUrl ? (
                <motion.div
                  key={`hero-photo-${effectiveHeroBackgroundUrl}`}
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  exit={{ opacity: 0 }}
                  transition={{ duration: 0.6 }}
                  className="absolute inset-0"
                >
                  <motion.div
                    className="w-full h-full"
                    animate={
                      shouldReduceMotion
                        ? undefined
                        : { scale: [1, 1.06, 1], x: [0, -8, 6, 0], y: [0, -5, 4, 0] }
                    }
                    transition={
                      shouldReduceMotion
                        ? undefined
                        : { duration: 22, repeat: Infinity, ease: 'easeInOut' }
                    }
                  >
                    <AuthImage
                      className="w-full h-full object-cover"
                      src={effectiveHeroBackgroundUrl}
                      alt="Ảnh nền kỷ niệm cặp đôi"
                      contextKey={contextKey}
                    />
                  </motion.div>
                </motion.div>
              ) : (
                <motion.div
                  key="hero-default-canvas"
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  exit={{ opacity: 0 }}
                  transition={{ duration: 0.6 }}
                  className="absolute inset-0"
                >
                  <AnimatedDefaultHeroBackdrop reduceMotion={shouldReduceMotion} />
                </motion.div>
              )}
            </AnimatePresence>

            <div className="absolute inset-0 bg-gradient-to-t from-primary/65 via-primary/15 to-primary/20 pointer-events-none" />

            {canManageHeroBackground && (
              <div className="absolute top-4 right-4 z-20 flex flex-wrap items-center justify-end gap-2">
                <input
                  ref={heroFileInputRef}
                  type="file"
                  accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
                  className="hidden"
                  disabled={isHeroMutating}
                  onChange={handleHeroFileSelect}
                />
                <button
                  type="button"
                  disabled={isHeroMutating}
                  onClick={() => heroFileInputRef.current?.click()}
                  className="inline-flex items-center gap-1.5 rounded-full bg-white/85 backdrop-blur-md px-3.5 py-2 text-xs font-bold text-primary shadow-md hover:bg-white disabled:opacity-60 cursor-pointer"
                >
                  {isHeroMutating ? (
                    <Loader2 className="w-3.5 h-3.5 animate-spin" />
                  ) : (
                    <Camera className="w-3.5 h-3.5" />
                  )}
                  <span>{effectiveHeroBackgroundUrl ? 'Đổi ảnh nền' : 'Tải ảnh nền'}</span>
                </button>
                {effectiveHeroBackgroundUrl && (
                  <button
                    type="button"
                    disabled={isHeroMutating}
                    onClick={() => void handleClearHeroBackground()}
                    className="inline-flex items-center gap-1 rounded-full bg-primary/80 backdrop-blur-md px-3 py-2 text-xs font-bold text-white shadow-md hover:bg-primary disabled:opacity-60 cursor-pointer"
                    title="Quay lại nền mặc định phía bạn"
                  >
                    <RotateCcw className="w-3.5 h-3.5" />
                    <span className="hidden sm:inline">Nền mặc định</span>
                  </button>
                )}
              </div>
            )}

            <div className="relative z-10 h-full flex flex-col items-center justify-center text-center p-8 pointer-events-none">
              <div className="bg-white/20 backdrop-blur-md rounded-2xl p-6 md:p-8 border border-white/30 text-white transform group-hover:scale-105 transition-all duration-500 shadow-xl max-w-sm">
                <span className="block font-body text-xs md:text-sm font-bold uppercase tracking-widest mb-2 text-primary-container">
                  {isReadOnlyHistory ? 'Đã đồng hành' : 'Bên nhau được'}
                </span>
                <div className="flex items-baseline justify-center gap-2">
                  <h3 className="font-headline text-6xl md:text-7xl font-bold drop-shadow-md text-white">
                    {effectiveDaysTogether}
                  </h3>
                  <span className="font-headline text-2xl md:text-3xl italic text-primary-container">ngày</span>
                </div>
                <div className="mt-4 flex items-center justify-center gap-2 text-xs font-semibold">
                  <Heart className="w-4 h-4 text-primary-container fill-primary-container" />
                  <p className="font-body">Kể từ ngày {startDateDisplay}</p>
                  <Heart className="w-4 h-4 text-primary-container fill-primary-container" />
                </div>
                {isReadOnlyHistory && couple.endedAt && (
                  <p className="mt-1 font-body text-[11px] text-white/90">
                    Kết thúc ngày {formatDateOnlyDisplay(couple.endedAt)}
                  </p>
                )}
              </div>
            </div>
          </div>

          <div
            className="absolute -bottom-6 -right-6 w-24 h-24 bg-primary-container rounded-full flex items-center justify-center shadow-lg border-4 border-white animate-bounce hidden md:flex pointer-events-none"
            style={{ animationDuration: '4s' }}
          >
            <Sparkles className="w-8 h-8 text-primary" />
          </div>
        </div>

        {/* Hero Background Notices & Partner Sync Prompt */}
        {heroActionError && (
          <div className="mt-4 flex items-center justify-between gap-2 rounded-2xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
            <span>{heroActionError}</span>
            <button
              type="button"
              onClick={() => setHeroActionError(null)}
              className="p-1 hover:opacity-75 cursor-pointer"
              aria-label="Đóng thông báo lỗi"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        )}

        {heroActionNotice && (
          <div className="mt-4 flex items-center justify-between gap-2 rounded-2xl border border-primary/20 bg-primary-container/35 px-4 py-3 text-xs font-semibold text-primary">
            <span>{heroActionNotice}</span>
            <button
              type="button"
              onClick={() => setHeroActionNotice(null)}
              className="p-1 hover:opacity-75 cursor-pointer"
              aria-label="Đóng thông báo"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        )}

        {canManageHeroBackground &&
          pendingHeroSync &&
          currentUserId &&
          pendingHeroSync.targetUserId.toLowerCase() === currentUserId.toLowerCase() && (
            <div className="mt-5 flex flex-col sm:flex-row items-start sm:items-center justify-between gap-4 rounded-3xl border border-primary/25 bg-white p-4 sm:p-5 shadow-md">
              <div className="flex items-center gap-3.5">
                <AuthImage
                  src={pendingHeroSync.imageUrl}
                  alt="Ảnh nền mới từ nửa kia"
                  className="w-16 h-16 rounded-2xl object-cover border border-outline-variant/40 shrink-0"
                  contextKey={contextKey}
                />
                <div>
                  <p className="font-headline text-sm font-bold text-primary">
                    {pendingHeroSync.proposedByDisplayName} muốn đồng bộ ảnh nền trang chủ
                  </p>
                  <p className="mt-0.5 font-body text-xs text-on-surface-variant">
                    {effectiveHeroBackgroundUrl
                      ? 'Bạn có muốn dùng chung ảnh này thay ảnh hiện tại không? Nếu từ chối, máy bạn giữ ảnh hiện tại và người ấy vẫn giữ ảnh mới.'
                      : 'Bạn có muốn dùng chung ảnh này không? Nếu không đồng ý, máy bạn vẫn giữ nền mặc định và chỉ cập nhật phía người ấy.'}
                  </p>
                </div>
              </div>
              <div className="flex flex-wrap items-center gap-2 shrink-0 w-full sm:w-auto justify-end">
                <button
                  type="button"
                  disabled={isHeroMutating}
                  onClick={() => void handleRespondHeroSync(true)}
                  className="inline-flex items-center gap-1.5 rounded-full bg-primary px-4 py-2 text-xs font-bold text-on-primary shadow-sm hover:bg-primary/95 disabled:opacity-60 cursor-pointer"
                >
                  <Check className="w-3.5 h-3.5" />
                  Đồng ý dùng chung
                </button>
                <button
                  type="button"
                  disabled={isHeroMutating}
                  onClick={() => void handleRespondHeroSync(false)}
                  className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-bold text-on-surface-variant hover:border-primary/40 hover:text-primary disabled:opacity-60 cursor-pointer"
                >
                  <X className="w-3.5 h-3.5" />
                  {effectiveHeroBackgroundUrl ? 'Từ chối (Giữ ảnh hiện tại)' : 'Từ chối (Giữ mặc định)'}
                </button>
              </div>
            </div>
          )}

        {canManageHeroBackground &&
          pendingHeroSync &&
          currentUserId &&
          pendingHeroSync.proposedByUserId.toLowerCase() === currentUserId.toLowerCase() && (
            <div className="mt-4 inline-flex items-center gap-2 rounded-full border border-primary/20 bg-white px-4 py-2 text-xs font-semibold text-on-surface-variant shadow-sm">
              <Clock className="w-3.5 h-3.5 text-primary shrink-0" />
              <span>
                Đã cập nhật ảnh nền phía bạn • Đang chờ {couple.name2 || 'nửa kia'} đồng ý đồng bộ
              </span>
            </div>
          )}
      </section>

      {/* Bento Summary Grid */}
      <section className="grid grid-cols-1 md:grid-cols-3 gap-6 max-w-7xl mx-auto mb-12">
        {/* Card 1: Upcoming Milestones (real server data or empty state in auth mode) */}
        <div className="bg-white rounded-3xl p-8 shadow-md border border-primary-container/20 flex flex-col justify-between group hover:bg-primary-container/5 transition-all duration-300">
          <div>
            <div className="flex items-center justify-between mb-6">
              <h4 className="font-headline text-xl font-bold text-tertiary">
                {isReadOnlyHistory ? 'Tổng quan cặp đôi' : 'Kỷ niệm tiếp theo'}
              </h4>
              <div className="p-3 bg-tertiary-container rounded-full text-tertiary">
                <Calendar className="w-5 h-5" />
              </div>
            </div>

            {isDemoMode ? (
              <>
                <p className="font-body text-xs text-on-surface-variant font-bold uppercase tracking-wider mb-2">
                  Cột mốc ý nghĩa (Demo):
                </p>
                <p className="font-headline text-2xl font-bold text-primary">500 Ngày Yêu</p>
              </>
            ) : isReadOnlyHistory ? (
              <div className="space-y-1 text-xs text-on-surface-variant font-semibold">
                <p>Trạng thái: <strong className="text-primary">{couple.coupleStatus ?? 'Disconnected'}</strong></p>
                <p>Bắt đầu: <strong className="text-primary">{startDateDisplay}</strong></p>
                <p>Số ngày: <strong className="text-primary">{effectiveDaysTogether} ngày</strong></p>
              </div>
            ) : nearestMilestone ? (
              <div className="space-y-2">
                <p className="font-body text-xs text-on-surface-variant font-bold uppercase tracking-wider">
                  Cột mốc sắp tới ({formatDateOnlyDisplay(nearestMilestone.targetDate)}):
                </p>
                <p className="font-headline text-2xl font-bold text-primary">{nearestMilestone.title}</p>
                {upcomingMilestones.length > 1 && (
                  <ul className="mt-2 space-y-1 text-[11px] text-on-surface-variant">
                    {upcomingMilestones.slice(1).map((m) => (
                      <li key={m.id} className="flex justify-between gap-2">
                        <span className="truncate">{m.title}</span>
                        <span className="font-bold text-primary shrink-0">Còn {m.daysUntil} ngày</span>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            ) : (
              <p className="font-body text-sm text-on-surface-variant font-medium leading-relaxed">
                Chưa có cột mốc nào trong 90 ngày tới.
              </p>
            )}
          </div>

          <div className="mt-8">
            {isDemoMode ? (
              <>
                <div className="flex justify-between items-end mb-2">
                  <span className="font-body text-xs font-bold text-primary">Còn 48 ngày nữa</span>
                  <span className="font-body text-xs text-on-surface-variant font-semibold">90%</span>
                </div>
                <div className="h-3.5 w-full bg-surface-container rounded-full relative">
                  <div className="h-full bg-primary rounded-full" style={{ width: '90%' }} />
                  <div className="absolute top-1/2 -translate-y-1/2" style={{ left: 'calc(90% - 12px)' }}>
                    <Heart className="w-5 h-5 text-primary fill-primary heart-pulse" />
                  </div>
                </div>
              </>
            ) : nearestMilestone ? (
              <div>
                <div className="flex justify-between items-end mb-2">
                  <span className="font-body text-xs font-bold text-primary">
                    {nearestMilestone.daysUntil === 0 ? 'Chính là hôm nay!' : `Còn ${nearestMilestone.daysUntil} ngày nữa`}
                  </span>
                  <span className="font-body text-xs text-on-surface-variant font-semibold">
                    {formatDateOnlyDisplay(nearestMilestone.targetDate)}
                  </span>
                </div>
                <div className="h-3 w-full bg-surface-container rounded-full overflow-hidden">
                  <div
                    className="h-full bg-primary rounded-full"
                    style={{ width: `${Math.max(8, Math.min(100, Math.round(((90 - nearestMilestone.daysUntil) / 90) * 100)))}%` }}
                  />
                </div>
              </div>
            ) : (
              <p className="font-body text-xs text-on-surface-variant/75 italic">
                {summaries ? `${summaries.memoriesCount} kỷ niệm • ${summaries.datePlansCount} kế hoạch` : ''}
              </p>
            )}
          </div>
        </div>

        {/* Card 2: Savings Goal (Piggy Bank) */}
        <div className="bg-white rounded-3xl p-8 shadow-md border border-primary-container/20 flex flex-col justify-between group hover:bg-secondary-container/5 transition-all duration-300">
          <div>
            <div className="flex items-center justify-between mb-6">
              <h4 className="font-headline text-xl font-bold text-secondary">Quỹ tiết kiệm chung</h4>
              <div className="p-3 bg-secondary-container rounded-full text-secondary">
                <PiggyIcon className="w-5 h-5" />
              </div>
            </div>

            {isDemoMode ? (
              <>
                <p className="font-body text-xs text-on-surface-variant font-bold uppercase tracking-wider mb-2">
                  Mục tiêu: {savingsGoal.name}
                </p>
                <h3 className="font-headline text-2xl font-bold text-on-background">
                  {savingsGoal.currentAmount.toLocaleString('vi-VN')}đ
                </h3>
                <p className="font-body text-xs font-semibold text-on-secondary-container/80 mt-1">
                  Trên {savingsGoal.targetAmount.toLocaleString('vi-VN')}đ
                </p>
              </>
            ) : topServerGoal ? (
              <>
                <p className="font-body text-xs text-on-surface-variant font-bold uppercase tracking-wider mb-2">
                  Mục tiêu: {topServerGoal.name} ({topServerGoal.status})
                </p>
                <h3 className="font-headline text-2xl font-bold text-on-background">
                  {formatMoney(topServerGoal.currentAmount, topServerGoal.currencyCode)}
                </h3>
                <p className="font-body text-xs font-semibold text-on-secondary-container/80 mt-1">
                  Trên {formatMoney(topServerGoal.targetAmount, topServerGoal.currencyCode)}
                </p>
              </>
            ) : (
              <p className="font-body text-sm text-on-surface-variant font-medium">
                Chưa có mục tiêu tiết kiệm nào. Hãy tạo hũ Heo Đất đầu tiên cho hai bạn!
              </p>
            )}
          </div>

          <div className="mt-8">
            {isDemoMode ? (
              <>
                <div className="h-3 w-full bg-secondary-container rounded-full overflow-hidden">
                  <div
                    className="h-full bg-secondary rounded-full transition-all duration-500"
                    style={{ width: `${Math.min(100, (savingsGoal.currentAmount / savingsGoal.targetAmount) * 100)}%` }}
                  />
                </div>
                <button
                  type="button"
                  onClick={() => setShowSavingsModal(true)}
                  className="mt-4 w-full py-2.5 bg-white border-2 border-secondary/20 hover:border-secondary hover:bg-secondary hover:text-white text-secondary rounded-full font-body text-xs font-bold transition-all active:scale-[0.98] cursor-pointer"
                >
                  Gửi thêm tiền 💸
                </button>
              </>
            ) : (
              <>
                {topServerGoal && (
                  <div className="h-3 w-full bg-secondary-container rounded-full overflow-hidden mb-4">
                    <div
                      className="h-full bg-secondary rounded-full transition-all duration-500"
                      style={{
                        width: `${Math.min(100, (topServerGoal.currentAmount / Math.max(1, topServerGoal.targetAmount)) * 100)}%`,
                      }}
                    />
                  </div>
                )}
                <button
                  type="button"
                  onClick={() => setActiveTab('piggy')}
                  className="w-full py-2.5 bg-white border-2 border-secondary/20 hover:border-secondary hover:bg-secondary hover:text-white text-secondary rounded-full font-body text-xs font-bold transition-all active:scale-[0.98] cursor-pointer"
                >
                  {isReadOnlyHistory ? 'Xem Sổ Heo Đất (Chỉ đọc)' : 'Mở Sổ Heo Đất 🐷'}
                </button>
              </>
            )}
          </div>
        </div>

        {/* Card 3: Summaries & Date Planner CTA */}
        <div className="bg-primary-container/40 rounded-3xl p-8 shadow-md border border-primary-container/60 relative overflow-hidden group flex flex-col justify-between">
          <div>
            <div className="flex items-center justify-between mb-6">
              <h4 className="font-headline text-xl font-bold text-primary">Gợi ý & Tổng quan</h4>
              <div className="p-3 bg-white rounded-full text-primary shadow-sm">
                <Lightbulb className="w-5 h-5" />
              </div>
            </div>
            {summaries ? (
              <div className="grid grid-cols-2 gap-2.5 text-xs font-semibold text-on-primary-container">
                <div className="rounded-xl bg-white/70 p-2.5">
                  <p className="text-[10px] uppercase tracking-wider opacity-75">Kỷ niệm</p>
                  <p className="font-headline text-lg font-bold text-primary">{summaries.memoriesCount}</p>
                </div>
                <div className="rounded-xl bg-white/70 p-2.5">
                  <p className="text-[10px] uppercase tracking-wider opacity-75">Kế hoạch hẹn</p>
                  <p className="font-headline text-lg font-bold text-primary">{summaries.datePlansCount}</p>
                </div>
                <div className="rounded-xl bg-white/70 p-2.5">
                  <p className="text-[10px] uppercase tracking-wider opacity-75">Món ăn quay</p>
                  <p className="font-headline text-lg font-bold text-primary">{summaries.foodItemsCount}</p>
                </div>
                <div className="rounded-xl bg-white/70 p-2.5">
                  <p className="text-[10px] uppercase tracking-wider opacity-75">Quỹ Active</p>
                  <p className="font-headline text-lg font-bold text-primary">{summaries.activePiggyGoalsCount}</p>
                </div>
              </div>
            ) : (
              <>
                <div className="italic font-headline text-xl text-primary leading-relaxed mb-4">
                  "Hôm nay mình cùng đi dạo hồ Tây và ngắm hoàng hôn nhé?"
                </div>
                <p className="font-body text-xs text-on-primary-container/85 font-semibold">
                  — Gợi ý cho một buổi chiều nhẹ nhàng
                </p>
              </>
            )}
          </div>

          <div className="mt-8 relative z-10">
            <button
              type="button"
              onClick={() => setActiveTab('planner')}
              className="w-full bg-primary text-on-primary py-2.5 rounded-full font-body text-xs font-bold shadow-md hover:scale-[1.01] hover:shadow-lg transition-all active:scale-95 cursor-pointer flex items-center justify-center gap-2"
            >
              {isReadOnlyHistory ? 'Xem Kế hoạch hẹn hò' : 'Lên lịch hẹn hò ngay'}
              <ArrowRight className="w-4 h-4" />
            </button>
          </div>
        </div>
      </section>

      {/* Memory Feed Showcase */}
      <section className="mt-12 max-w-7xl mx-auto">
        <div className="flex justify-between items-end mb-8">
          <div>
            <h3 className="font-headline text-2xl font-bold text-primary">Khoảnh khắc vừa qua</h3>
            <p className="font-body text-xs text-on-surface-variant font-medium">
              Những bức ảnh kỷ niệm lưu lại hạnh phúc của đôi mình
            </p>
          </div>
          <button
            type="button"
            onClick={() => setActiveTab('map')}
            className="text-primary font-body text-sm font-bold flex items-center gap-1 hover:underline cursor-pointer"
          >
            Bản đồ kỷ niệm <ArrowRight className="w-4 h-4" />
          </button>
        </div>

        {/* Polaroid Memory Grid */}
        <div className="grid grid-cols-2 md:grid-cols-4 gap-6">
          {visitedMemories.slice(0, 3).map((memory) => (
            <div
              key={memory.id}
              onClick={() => setActiveTab('map')}
              className="aspect-square bg-white p-3 rounded-2xl shadow-md border border-outline-variant/30 hover:scale-105 transition-all duration-300 cursor-pointer flex flex-col justify-between"
            >
              <div className="w-full aspect-square overflow-hidden rounded-lg mb-2 bg-surface-container">
                <AuthImage
                  className="w-full h-full object-cover filter saturate-90"
                  src={memory.image}
                  fallbackSrc={isDemoMode ? 'https://images.unsplash.com/photo-1518199266791-5375a83190b7?q=80&w=600&auto=format&fit=cover' : undefined}
                  fallbackLabel="Chưa có ảnh"
                  alt={memory.name}
                  contextKey={contextKey}
                />
              </div>
              <div className="px-1 truncate">
                <p className="font-headline text-sm font-bold text-primary truncate">{memory.name}</p>
                <p className="font-body text-[10px] text-on-surface-variant font-medium flex items-center gap-0.5 truncate">
                  <MapPin className="w-3 h-3 shrink-0" /> {memory.location}
                </p>
              </div>
            </div>
          ))}

          {/* "Add Photo" Card trigger */}
          {!isReadOnlyHistory && (
            <div
              onClick={onAddMemoryClick}
              className="aspect-square rounded-2xl bg-primary-container/30 border-4 border-dashed border-primary/20 hover:border-primary/40 flex flex-col items-center justify-center text-primary p-6 hover:scale-105 transition-all duration-300 cursor-pointer group"
            >
              <div className="p-4 bg-white rounded-full text-primary mb-3 shadow-sm group-hover:scale-110 transition-transform">
                <Camera className="w-6 h-6" />
              </div>
              <span className="font-body text-xs font-bold text-on-primary-container">Thêm ảnh kỷ niệm</span>
            </div>
          )}
        </div>
      </section>

      {/* Demo-only Savings Modal */}
      {isDemoMode && showSavingsModal && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-4">
          <div className="bg-white rounded-3xl p-8 max-w-md w-full shadow-2xl border border-primary-container">
            <div className="flex items-center gap-3 mb-6">
              <div className="p-3 bg-secondary-container rounded-full text-secondary">
                <PiggyIcon className="w-6 h-6" />
              </div>
              <div>
                <h3 className="font-headline text-xl font-bold text-primary">Nuôi Heo Đất Chung 🐷</h3>
                <p className="font-body text-xs text-on-surface-variant font-medium">
                  Chế độ xem thử (Demo cục bộ)
                </p>
              </div>
            </div>

            <form onSubmit={handleDemoDeposit} className="space-y-4">
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Số tiền đóng góp (đ)</label>
                <div className="relative">
                  <DollarSign className="absolute left-3 top-1/2 -translate-y-1/2 text-outline w-5 h-5" />
                  <input
                    type="number"
                    required
                    placeholder="Ví dụ: 500000"
                    value={depositAmount}
                    onChange={(e) => setDepositAmount(e.target.value)}
                    className="w-full bg-surface-container-low border border-outline-variant rounded-full py-3 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Lời nhắn ngọt ngào</label>
                <input
                  type="text"
                  placeholder="Để hai đứa cùng đi Đà Lạt nhé..."
                  value={depositNote}
                  onChange={(e) => setDepositNote(e.target.value)}
                  className="w-full bg-surface-container-low border border-outline-variant rounded-full py-3 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm"
                />
              </div>

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Ai là người gửi?</label>
                <div className="grid grid-cols-2 gap-2">
                  <button
                    type="button"
                    onClick={() => setDepositor(couple.name1)}
                    className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                      depositor === couple.name1
                        ? 'bg-primary text-on-primary border-primary shadow-sm'
                        : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                    }`}
                  >
                    {couple.name1}
                  </button>
                  <button
                    type="button"
                    onClick={() => setDepositor(couple.name2)}
                    className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                      depositor === couple.name2
                        ? 'bg-primary text-on-primary border-primary shadow-sm'
                        : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                    }`}
                  >
                    {couple.name2}
                  </button>
                </div>
              </div>

              {savingsTransactions.length > 0 && (
                <div className="bg-surface-container-low p-4 rounded-2xl border border-outline-variant/30 mt-4">
                  <p className="text-xs font-bold text-secondary mb-2 flex items-center gap-1">
                    <TrendingUp className="w-3.5 h-3.5" /> Lịch sử đóng góp gần đây
                  </p>
                  <div className="space-y-2 max-h-24 overflow-y-auto custom-scrollbar">
                    {savingsTransactions.slice(0, 2).map((tx) => {
                      const delta = tx.signedDelta ?? (tx.type === 'Withdrawal' ? -tx.amount : tx.amount);
                      const isNegative = delta < 0;
                      return (
                        <div key={tx.id} className="flex justify-between items-center text-[10px] text-on-surface-variant font-semibold">
                          <span className="truncate max-w-[180px]">{tx.sender}: {tx.note}</span>
                          <span className={`font-bold ${isNegative ? 'text-error' : 'text-primary'}`}>
                            {isNegative ? '-' : '+'}
                            {Math.abs(delta).toLocaleString('vi-VN')}đ
                          </span>
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}

              <div className="flex gap-2 pt-4">
                <button
                  type="submit"
                  className="flex-grow bg-primary hover:bg-primary/95 text-on-primary py-3 rounded-full font-body text-sm font-bold shadow-md hover:scale-[1.01] transition-all cursor-pointer"
                >
                  Gửi Heo Đất 💖
                </button>
                <button
                  type="button"
                  onClick={() => setShowSavingsModal(false)}
                  className="bg-surface-container hover:bg-surface-container-high text-on-surface-variant py-3 px-6 rounded-full font-body text-sm font-bold transition-all cursor-pointer"
                >
                  Đóng
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
