import React, { useState, useEffect, useRef, useMemo } from 'react';
import {
  Heart,
  Utensils,
  Plus,
  RotateCw,
  Sparkles,
  Smile,
  Trash2,
  Pencil,
  Loader2,
  RefreshCw,
  AlertTriangle,
  History,
  Check,
  X,
} from 'lucide-react';
import { FoodOption, Couple, LastEaten } from '../types';
import { foodApi } from '../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import {
  ApiRequestError,
  FoodCategoryResponse,
  FoodItemResponse,
  FoodRouletteSpinHistoryResponse,
} from '../api/types';
import { formatFriendlyDayMonth, formatUtcDateTime } from '../utils/dateTime';
import { PendingIdempotentAttempt, resolveIdempotentAttempt } from '../utils/idempotency';

interface FoodRouletteScreenProps {
  couple: Couple;
  isDemoMode: boolean;
  isReadOnlyHistory: boolean;
  selectedCoupleId: string | null;
  contextGeneration: number;
  // Demo mode props
  foodOptions: FoodOption[];
  setFoodOptions: React.Dispatch<React.SetStateAction<FoodOption[]>>;
  lastEaten: LastEaten | null;
  setLastEaten: React.Dispatch<React.SetStateAction<LastEaten | null>>;
}

interface SpinPayload {
  categoryId: string | null;
  note: string | null;
}

const PRESET_COLORS = [
  '#FFD1DC',
  '#FFB2BC',
  '#FFD2D7',
  '#F2F0C4',
  '#E7BBC6',
  '#FED9B8',
  '#E3C0A0',
  '#FFDCBE',
  '#D0E1D4',
  '#C3ECF6',
];

const formatDemoLastEatenDate = (date: Date = new Date()): string => {
  const weekday = date.toLocaleDateString('vi-VN', { weekday: 'long' });
  const capitalizedWeekday = weekday.charAt(0).toUpperCase() + weekday.slice(1);
  return `${capitalizedWeekday}, ngày ${date.getDate()} tháng ${date.getMonth() + 1}`;
};

export default function FoodRouletteScreen({
  couple,
  isDemoMode,
  isReadOnlyHistory,
  selectedCoupleId,
  contextGeneration,
  foodOptions,
  setFoodOptions,
  lastEaten,
  setLastEaten,
}: FoodRouletteScreenProps) {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const spinTimeoutRef = useRef<number | null>(null);
  const confettiTimeoutsRef = useRef<Set<number>>(new Set());
  const confettiNodesRef = useRef<Set<HTMLElement>>(new Set());

  const [isSpinning, setIsSpinning] = useState(false);
  const [isRequestingSpin, setIsRequestingSpin] = useState(false);
  const [rotation, setRotation] = useState(0);
  const [winningFood, setWinningFood] = useState<FoodOption | null>(null);
  const [winnerReplayBadge, setWinnerReplayBadge] = useState(false);
  const [showResultModal, setShowResultModal] = useState(false);

  // Server data states (authenticated mode)
  const [categories, setCategories] = useState<FoodCategoryResponse[]>([]);
  const [serverItems, setServerItems] = useState<FoodItemResponse[]>([]);
  const [spinHistory, setSpinHistory] = useState<FoodRouletteSpinHistoryResponse[]>([]);
  const [spinPage, setSpinPage] = useState(1);
  const [spinHasNext, setSpinHasNext] = useState(false);
  const [spinTotal, setSpinTotal] = useState(0);
  const [isLoadingMoreSpins, setIsLoadingMoreSpins] = useState(false);
  const [selectedSpinCategoryId, setSelectedSpinCategoryId] = useState<string>('');
  const [spinNote, setSpinNote] = useState('');
  const [isLoading, setIsLoading] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Idempotency pending attempt preserved across ambiguous network/5xx errors
  const [pendingSpinAttempt, setPendingSpinAttempt] =
    useState<PendingIdempotentAttempt<SpinPayload> | null>(null);
  const [ambiguousSpinError, setAmbiguousSpinError] = useState<string | null>(null);

  // Add / Edit Food Form State
  const [showAddForm, setShowAddForm] = useState(false);
  const [newFoodName, setNewFoodName] = useState('');
  const [newFoodColor, setNewFoodColor] = useState('#ffd1dc');
  const [newFoodCategoryId, setNewFoodCategoryId] = useState('');

  const [editingItemId, setEditingItemId] = useState<string | null>(null);
  const [editName, setEditName] = useState('');
  const [editColor, setEditColor] = useState('#ffd1dc');
  const [editCategoryId, setEditCategoryId] = useState('');
  const [editIsActive, setEditIsActive] = useState(true);

  const canQueryServer = !isDemoMode && (couple.isConnected || isReadOnlyHistory);
  const canWrite = isDemoMode || (couple.isConnected && !isReadOnlyHistory);

  const clearConfetti = () => {
    confettiTimeoutsRef.current.forEach((timeoutId) => {
      window.clearTimeout(timeoutId);
    });
    confettiTimeoutsRef.current.clear();
    confettiNodesRef.current.forEach((node) => {
      node.remove();
    });
    confettiNodesRef.current.clear();
  };

  useEffect(() => {
    setServerItems([]);
    setCategories([]);
    setSpinHistory([]);
    setSpinPage(1);
    setSpinHasNext(false);
    setSpinTotal(0);
    setWinningFood(null);
    setShowResultModal(false);
    setPendingSpinAttempt(null);
    setAmbiguousSpinError(null);
    setError(null);
    setIsSpinning(false);
    if (spinTimeoutRef.current !== null) {
      window.clearTimeout(spinTimeoutRef.current);
      spinTimeoutRef.current = null;
    }
    clearConfetti();
  }, [contextGeneration, selectedCoupleId]);

  useEffect(() => {
    return () => {
      if (spinTimeoutRef.current !== null) {
        window.clearTimeout(spinTimeoutRef.current);
      }
      clearConfetti();
    };
  }, []);

  const mergeUniqueSpinsById = (
    existing: FoodRouletteSpinHistoryResponse[],
    incoming: FoodRouletteSpinHistoryResponse[],
  ) => {
    const seen = new Set(existing.map((s) => s.id));
    const merged = [...existing];
    for (const item of incoming) {
      if (!seen.has(item.id)) {
        seen.add(item.id);
        merged.push(item);
      }
    }
    return merged;
  };

  const loadFoodData = async () => {
    if (!canQueryServer) return;
    const gen = sessionManager.getGeneration();
    setIsLoading(true);
    setError(null);
    try {
      const [cats, items, spins] = await Promise.all([
        foodApi.getCategories(),
        foodApi.listItems({ coupleId: selectedCoupleId ?? undefined, sortBy: 'createdAt', sortDirection: 'desc' }),
        foodApi.listSpins({ coupleId: selectedCoupleId ?? undefined, pageNumber: 1, pageSize: 10 }),
      ]);
      if (gen !== sessionManager.getGeneration()) return;
      setCategories(cats);
      setServerItems(items);
      setSpinHistory(spins.items);
      setSpinPage(spins.pageNumber);
      setSpinHasNext(spins.hasNextPage);
      setSpinTotal(spins.totalItems);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải dữ liệu Vòng Quay Ẩm Thực.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoading(false);
      }
    }
  };

  const loadMoreSpins = async () => {
    if (!canQueryServer) return;
    const gen = sessionManager.getGeneration();
    setIsLoadingMoreSpins(true);
    setError(null);
    try {
      const spins = await foodApi.listSpins({
        coupleId: selectedCoupleId ?? undefined,
        pageNumber: spinPage + 1,
        pageSize: 10,
      });
      if (gen !== sessionManager.getGeneration()) return;
      setSpinHistory((prev) => mergeUniqueSpinsById(prev, spins.items));
      setSpinPage(spins.pageNumber);
      setSpinHasNext(spins.hasNextPage);
      setSpinTotal(spins.totalItems);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải thêm lịch sử quay.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoadingMoreSpins(false);
      }
    }
  };

  useEffect(() => {
    if (!canQueryServer) return;
    void loadFoodData();
  }, [canQueryServer, selectedCoupleId, contextGeneration]);

  // Active slices displayed on the wheel
  const wheelFoods: FoodOption[] = useMemo(() => {
    if (isDemoMode) return foodOptions;
    return serverItems
      .filter((item) => item.isActive)
      .filter((item) => !selectedSpinCategoryId || item.categoryId === selectedSpinCategoryId)
      .map((item, idx) => ({
        id: item.id,
        name: item.name,
        color: item.color || PRESET_COLORS[idx % PRESET_COLORS.length],
        categoryId: item.categoryId,
        categoryName: item.categoryName,
        isActive: item.isActive,
      }));
  }, [isDemoMode, foodOptions, serverItems, selectedSpinCategoryId]);

  useEffect(() => {
    drawWheel(wheelFoods);
  }, [wheelFoods]);

  const drawWheel = (optionsToDraw: FoodOption[]) => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    ctx.clearRect(0, 0, 400, 400);

    const numSlices = optionsToDraw.length;
    if (numSlices === 0) return;

    const arcSize = (2 * Math.PI) / numSlices;
    const centerX = 200;
    const centerY = 200;
    const radius = 190;

    optionsToDraw.forEach((food, i) => {
      const angle = i * arcSize;

      ctx.beginPath();
      ctx.fillStyle = food.color;
      ctx.moveTo(centerX, centerY);
      ctx.arc(centerX, centerY, radius, angle, angle + arcSize);
      ctx.lineTo(centerX, centerY);
      ctx.fill();

      ctx.strokeStyle = '#ffffff';
      ctx.lineWidth = 4;
      ctx.stroke();

      ctx.save();
      ctx.translate(centerX, centerY);
      ctx.rotate(angle + arcSize / 2);
      ctx.textAlign = 'right';
      ctx.fillStyle = '#78555e';
      ctx.font = 'bold 15px "Plus Jakarta Sans", sans-serif';
      ctx.fillText(food.name.slice(0, 18), radius - 25, 6);
      ctx.restore();
    });
  };

  const animateWheelToWinner = (slices: FoodOption[], winnerIndex: number, winner: FoodOption, isReplay = false) => {
    const totalSlices = slices.length;
    if (totalSlices === 0 || winnerIndex < 0) {
      setWinningFood(winner);
      setWinnerReplayBadge(isReplay);
      setShowResultModal(true);
      setIsSpinning(false);
      createConfetti(slices);
      return;
    }

    const arcSizeDeg = 360 / totalSlices;
    const targetDeg = 360 - winnerIndex * arcSizeDeg - arcSizeDeg / 2 + 270;
    const fullSpins = 5 * 360;
    const finalRotation = rotation + fullSpins + (targetDeg - (rotation % 360));

    setRotation(finalRotation);
    const capturedGen = sessionManager.getGeneration();

    spinTimeoutRef.current = window.setTimeout(() => {
      if (!isDemoMode && capturedGen !== sessionManager.getGeneration()) return;
      setWinningFood(winner);
      setWinnerReplayBadge(isReplay);
      setShowResultModal(true);
      setIsSpinning(false);
      createConfetti(slices);
    }, 4000);
  };

  const executeServerSpin = async (attempt: PendingIdempotentAttempt<SpinPayload>) => {
    const gen = sessionManager.getGeneration();
    setIsRequestingSpin(true);
    setError(null);
    setAmbiguousSpinError(null);
    setWinningFood(null);

    try {
      // Server decides the winner BEFORE any wheel animation! Zero client Math.random().
      const outcome = await foodApi.spin(attempt.payload, attempt.idempotencyKey);
      if (gen !== sessionManager.getGeneration()) return;

      setPendingSpinAttempt(null);

      // Ensure wheel slices include latest items in case partner added a food concurrently
      let activeSlices = wheelFoods;
      let winnerIdx = activeSlices.findIndex((f) => f.id === outcome.result.selectedFoodItemId);
      if (winnerIdx < 0) {
        const latestItems = await foodApi.listItems({
          coupleId: selectedCoupleId ?? undefined,
          sortBy: 'createdAt',
          sortDirection: 'desc',
        });
        if (gen !== sessionManager.getGeneration()) return;
        setServerItems(latestItems);
        activeSlices = latestItems
          .filter((item) => item.isActive)
          .filter((item) => !selectedSpinCategoryId || item.categoryId === selectedSpinCategoryId)
          .map((item, idx) => ({
            id: item.id,
            name: item.name,
            color: item.color || PRESET_COLORS[idx % PRESET_COLORS.length],
            categoryId: item.categoryId,
            categoryName: item.categoryName,
            isActive: item.isActive,
          }));
        winnerIdx = activeSlices.findIndex((f) => f.id === outcome.result.selectedFoodItemId);
      }

      const selectedWinner: FoodOption = {
        id: outcome.result.selectedFoodItemId,
        name: outcome.result.selectedFoodItemNameSnapshot,
        color: outcome.result.selectedFoodItem.color || PRESET_COLORS[0],
        categoryId: outcome.result.selectedFoodItem.categoryId,
      };

      setIsRequestingSpin(false);
      setIsSpinning(true);
      animateWheelToWinner(activeSlices, winnerIdx, selectedWinner, outcome.isIdempotentReplay);

      // Refresh spin history after server commit
      const latestSpins = await foodApi.listSpins({
        coupleId: selectedCoupleId ?? undefined,
        pageNumber: 1,
        pageSize: 10,
      });
      if (gen === sessionManager.getGeneration()) {
        setSpinHistory(latestSpins.items);
        setSpinPage(latestSpins.pageNumber);
        setSpinHasNext(latestSpins.hasNextPage);
        setSpinTotal(latestSpins.totalItems);
      }
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setIsRequestingSpin(false);

      if (err instanceof ApiRequestError && err.isAmbiguousNetworkOrServer) {
        // Keep the EXACT same pendingSpinAttempt & Idempotency-Key for safe replay!
        setPendingSpinAttempt(attempt);
        setAmbiguousSpinError(
          `${formatApiErrorMessage(err, 'Kết nối gián đoạn khi quay.')} Giữ nguyên Idempotency-Key (${attempt.idempotencyKey.slice(0, 8)}...) — hãy bấm "Thử lại cùng lượt quay" để tránh quay trùng.`,
        );
      } else {
        setPendingSpinAttempt(null);
        setError(formatApiErrorMessage(err, 'Không thể quay món ăn trên máy chủ.'));
      }
    }
  };

  const spinWheel = () => {
    if (isSpinning || isRequestingSpin || !canWrite) return;

    if (isDemoMode) {
      if (foodOptions.length === 0) return;
      setIsSpinning(true);
      setWinningFood(null);
      const totalSlices = foodOptions.length;
      const winnerIndex = Math.floor(Math.random() * totalSlices);
      const selectedWinner = foodOptions[winnerIndex];
      animateWheelToWinner(foodOptions, winnerIndex, selectedWinner, false);
      return;
    }

    const payload: SpinPayload = {
      categoryId: selectedSpinCategoryId || null,
      note: spinNote.trim() || null,
    };
    const attempt = resolveIdempotentAttempt(pendingSpinAttempt, payload);
    setPendingSpinAttempt(attempt);
    void executeServerSpin(attempt);
  };

  const createConfetti = (slices: FoodOption[]) => {
    if (slices.length === 0) return;
    if (
      typeof window !== 'undefined' &&
      typeof window.matchMedia === 'function' &&
      window.matchMedia('(prefers-reduced-motion: reduce)').matches
    ) {
      return;
    }

    for (let i = 0; i < 40; i += 1) {
      const confetti = document.createElement('div');
      confetti.style.position = 'fixed';
      confetti.style.pointerEvents = 'none';
      confetti.style.width = `${Math.random() * 8 + 6}px`;
      confetti.style.height = `${Math.random() * 8 + 6}px`;
      confetti.style.backgroundColor = slices[i % slices.length].color;
      confetti.style.borderRadius = '50%';
      confetti.style.left = `${Math.random() * 100}vw`;
      confetti.style.top = '-10px';
      confetti.style.zIndex = '9999';
      confetti.style.opacity = '0.9';
      confetti.style.transform = `rotate(${Math.random() * 360}deg)`;

      const duration = Math.random() * 2.5 + 1.5;
      confetti.style.transition = `transform ${duration}s linear, top ${duration}s linear, opacity ${duration}s ease-out`;
      document.body.appendChild(confetti);
      confettiNodesRef.current.add(confetti);

      const animateTimeoutId = window.setTimeout(() => {
        confettiTimeoutsRef.current.delete(animateTimeoutId);
        confetti.style.top = '110vh';
        confetti.style.transform = `translate(${Math.random() * 100 - 50}px, 100vh) rotate(${Math.random() * 720}deg)`;
        confetti.style.opacity = '0';
      }, 50);
      confettiTimeoutsRef.current.add(animateTimeoutId);

      const removeTimeoutId = window.setTimeout(() => {
        confettiTimeoutsRef.current.delete(removeTimeoutId);
        confettiNodesRef.current.delete(confetti);
        confetti.remove();
      }, duration * 1000);
      confettiTimeoutsRef.current.add(removeTimeoutId);
    }
  };

  const handleAddNewFood = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newFoodName.trim() || !canWrite) return;

    if (isDemoMode) {
      const option: FoodOption = {
        id: Math.random().toString(),
        name: newFoodName.trim(),
        color: newFoodColor,
      };
      setFoodOptions((prev) => [...prev, option]);
      setNewFoodName('');
      setShowAddForm(false);
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await foodApi.createItem({
        name: newFoodName.trim(),
        color: newFoodColor,
        categoryId: newFoodCategoryId || null,
      });
      if (gen !== sessionManager.getGeneration()) return;
      setNewFoodName('');
      setNewFoodCategoryId('');
      setShowAddForm(false);
      await loadFoodData();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể thêm món ăn mới.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const startEditItem = (item: FoodItemResponse) => {
    setEditingItemId(item.id);
    setEditName(item.name);
    setEditColor(item.color || PRESET_COLORS[0]);
    setEditCategoryId(item.categoryId ?? '');
    setEditIsActive(item.isActive);
  };

  const handleSaveEditFood = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingItemId || !editName.trim() || isDemoMode) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await foodApi.updateItem(editingItemId, {
        name: editName.trim(),
        color: editColor,
        categoryId: editCategoryId || null,
        isActive: editIsActive,
      });
      if (gen !== sessionManager.getGeneration()) return;
      setEditingItemId(null);
      await loadFoodData();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể cập nhật món ăn.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleRemoveFood = async (id: string) => {
    if (!canWrite) return;

    if (isDemoMode) {
      setFoodOptions((prev) => prev.filter((f) => f.id !== id));
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await foodApi.deleteItem(id);
      if (gen !== sessionManager.getGeneration()) return;
      if (editingItemId === id) setEditingItemId(null);
      await loadFoodData();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể xóa món ăn.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  if (!isDemoMode && !couple.isConnected && !isReadOnlyHistory) {
    return (
      <div className="max-w-3xl mx-auto my-12 rounded-3xl bg-white p-10 text-center shadow-md border border-primary-container/30 space-y-3">
        <Utensils className="w-10 h-10 text-primary/40 mx-auto" />
        <h2 className="font-headline text-2xl font-bold text-primary">Vòng Quay Ẩm Thực</h2>
        <p className="font-body text-sm text-on-surface-variant">
          Bạn chưa ghép đôi. Hãy ghép đôi để tạo danh sách món ăn chung hoặc xem lịch sử cặp đôi cũ.
        </p>
      </div>
    );
  }

  const latestServerSpin = spinHistory[0] ?? null;

  return (
    <div className="flex-grow">
      {/* Header */}
      <header className="flex flex-wrap justify-between items-center gap-4 w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Vòng Quay Ẩm Thực</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">
            Bí kíp giải cứu câu hỏi muôn thuở "Hôm nay ăn gì?"
          </p>
        </div>

        {!isDemoMode && (
          <button
            type="button"
            onClick={() => void loadFoodData()}
            disabled={isLoading}
            className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 cursor-pointer"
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

      {ambiguousSpinError && pendingSpinAttempt && (
        <div className="max-w-5xl mx-auto mb-6 rounded-2xl border border-amber-300 bg-amber-50 p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div className="flex items-start gap-2.5 text-xs font-semibold text-amber-900">
            <AlertTriangle className="w-4 h-4 text-amber-600 shrink-0 mt-0.5" />
            <span>{ambiguousSpinError}</span>
          </div>
          <button
            type="button"
            disabled={isRequestingSpin}
            onClick={() => void executeServerSpin(pendingSpinAttempt)}
            className="rounded-full bg-amber-600 hover:bg-amber-700 px-4 py-2 text-xs font-bold text-white shrink-0 cursor-pointer"
          >
            Thử lại cùng lượt quay
          </button>
        </div>
      )}

      <div className="max-w-5xl mx-auto py-4 space-y-12">
        {/* Intro & Spin Filter */}
        <section className="text-center space-y-4">
          <h2 className="font-headline text-3xl text-primary font-bold">Hôm nay ăn gì nhỉ?</h2>
          <p className="font-body text-base text-on-surface-variant font-medium">
            {isDemoMode
              ? 'Để Aura quyết định giúp hai bạn một bữa ăn thật ngon nhé!'
              : 'Máy chủ chọn công bằng món ăn trước khi vòng quay bắt đầu.'}
          </p>

          {!isDemoMode && (
            <div className="mx-auto flex flex-wrap justify-center gap-3 max-w-xl">
              <select
                value={selectedSpinCategoryId}
                disabled={isSpinning || isRequestingSpin}
                onChange={(e) => {
                  setSelectedSpinCategoryId(e.target.value);
                  setPendingSpinAttempt(null);
                }}
                className="rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-on-surface outline-none focus:border-primary"
              >
                <option value="">Tất cả danh mục</option>
                {categories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </select>

              {canWrite && (
                <input
                  type="text"
                  maxLength={500}
                  value={spinNote}
                  onChange={(e) => {
                    setSpinNote(e.target.value);
                    setPendingSpinAttempt(null);
                  }}
                  placeholder="Ghi chú lượt quay (tùy chọn)..."
                  className="rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-semibold outline-none focus:border-primary min-w-[220px]"
                />
              )}
            </div>
          )}
        </section>

        {/* SPINNING CANVAS WHEEL SECTION */}
        <section className="flex flex-col items-center select-none relative">
          {wheelFoods.length > 0 ? (
            <div className="relative w-80 h-80 md:w-[400px] md:h-[400px] mb-8">
              <div className="absolute -top-6 left-1/2 -translate-x-1/2 z-30 filter drop-shadow-[0_4px_8px_rgba(183,110,121,0.3)] animate-pulse">
                <span className="text-tertiary text-5xl font-bold">▼</span>
              </div>

              <div
                id="wheel-wrapper"
                style={{
                  transform: `rotate(${rotation}deg)`,
                  transition: 'transform 4s cubic-bezier(0.15, 0, 0.15, 1)',
                }}
                className="w-full h-full rounded-full border-[10px] border-white shadow-2xl overflow-hidden bg-white relative"
              >
                <canvas ref={canvasRef} id="wheelCanvas" width="400" height="400" className="w-full h-full" />
              </div>

              <div className="absolute inset-0 m-auto w-14 h-14 bg-white rounded-full shadow-md flex items-center justify-center z-20 border border-outline-variant/20 hover:scale-105 transition-transform">
                <Heart className="w-6 h-6 text-primary fill-primary animate-pulse" />
              </div>
            </div>
          ) : (
            <div className="relative w-80 h-80 md:w-[400px] md:h-[400px] mb-8 flex flex-col items-center justify-center text-center p-8 bg-white/70 rounded-full border-4 border-dashed border-primary/20 shadow-inner">
              <canvas ref={canvasRef} id="wheelCanvas" width="400" height="400" className="hidden" />

              <div className="p-4 bg-primary-container rounded-full text-primary mb-4 shadow-sm">
                {isLoading ? <Loader2 className="w-8 h-8 animate-spin" /> : <Utensils className="w-8 h-8" />}
              </div>
              <p className="font-body text-sm text-on-surface-variant font-medium max-w-xs mb-4">
                {isLoading
                  ? 'Đang tải danh sách món ăn...'
                  : 'Bạn hãy thêm đồ ăn yêu thích cùng người yêu của mình vào để quay vòng quay may mắn nhé.'}
              </p>
              {canWrite && (
                <button
                  type="button"
                  onClick={() => setShowAddForm(true)}
                  className="text-tertiary flex items-center gap-1.5 font-body text-xs font-bold hover:underline cursor-pointer bg-tertiary-container/30 px-4 py-2 rounded-full shadow-sm hover:bg-tertiary-container/50 transition-all"
                >
                  <Plus className="w-4 h-4" /> Thêm món
                </button>
              )}
            </div>
          )}

          {/* SPIN ACTION BUTTON */}
          <button
            type="button"
            onClick={spinWheel}
            disabled={!canWrite || isSpinning || isRequestingSpin || wheelFoods.length === 0}
            className={`px-12 py-4.5 rounded-full font-body text-base font-bold transition-all flex items-center gap-3 ${
              !canWrite || wheelFoods.length === 0
                ? 'bg-outline-variant/30 text-on-surface-variant/40 cursor-not-allowed shadow-none'
                : isSpinning || isRequestingSpin
                  ? 'bg-primary opacity-40 text-on-primary cursor-not-allowed scale-95 shadow-lg'
                  : 'bg-primary hover:bg-primary/95 text-on-primary shadow-lg active:scale-95 cursor-pointer'
            }`}
          >
            <RotateCw className={`w-5 h-5 ${isSpinning || isRequestingSpin ? 'animate-spin' : ''}`} />
            <span>
              {isRequestingSpin
                ? 'Đang lấy kết quả từ máy chủ...'
                : isSpinning
                  ? 'Đang quay...'
                  : !canWrite
                    ? 'Chỉ đọc (Lịch sử)'
                    : 'Quay ngay'}
            </span>
          </button>
        </section>

        {/* BENTO GRID: FAV LISTS & SUGGESTIONS */}
        <div className="grid grid-cols-1 md:grid-cols-12 gap-8 pt-6">
          {/* Favorite Food List Block */}
          <div className="md:col-span-7 bg-white p-8 rounded-3xl shadow-md border border-primary-container/20 space-y-6">
            <div className="flex justify-between items-center">
              <div>
                <h3 className="font-headline text-xl font-bold text-primary">Danh mục món ăn của tụi mình</h3>
                <p className="font-body text-xs text-on-surface-variant font-medium">
                  Bao gồm {wheelFoods.length} lựa chọn đang bật trên vòng quay
                </p>
              </div>
              {canWrite && (
                <button
                  type="button"
                  onClick={() => setShowAddForm(!showAddForm)}
                  className="text-tertiary flex items-center gap-1 font-body text-xs font-bold hover:underline cursor-pointer bg-tertiary-container/30 px-3 py-1.5 rounded-full"
                >
                  <Plus className="w-3.5 h-3.5" /> Thêm món
                </button>
              )}
            </div>

            {/* Add Custom Food Form Inline drawer — KEEP <input type="text" required ... /> intact */}
            {showAddForm && canWrite && (
              <form
                onSubmit={handleAddNewFood}
                className="p-4 bg-surface-container-low rounded-2xl border border-outline-variant/30 space-y-3"
              >
                <h4 className="font-headline text-sm font-bold text-primary">Thêm món ăn mới</h4>
                <div className="flex flex-col sm:flex-row gap-3">
                  <input
                    type="text"
                    required
                    maxLength={150}
                    placeholder="Tên món ăn (Ví dụ: Gà Rán)"
                    value={newFoodName}
                    onChange={(e) => setNewFoodName(e.target.value)}
                    className="flex-grow bg-white border border-outline-variant rounded-full py-2 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold"
                  />

                  <div className="flex items-center gap-1.5 self-center">
                    <span className="text-xs font-body text-on-surface-variant font-bold">Màu:</span>
                    <div className="flex gap-1">
                      {PRESET_COLORS.slice(0, 5).map((color) => (
                        <button
                          key={color}
                          type="button"
                          onClick={() => setNewFoodColor(color)}
                          className={`w-6 h-6 rounded-full border transition-transform cursor-pointer ${
                            newFoodColor === color
                              ? 'scale-110 ring-2 ring-primary border-transparent'
                              : 'border-outline-variant hover:scale-105'
                          }`}
                          style={{ backgroundColor: color }}
                        />
                      ))}
                    </div>
                  </div>

                  <button
                    type="submit"
                    disabled={isMutating}
                    className="bg-primary text-on-primary py-2 px-5 rounded-full font-body text-xs font-bold shadow-sm hover:bg-primary/95 disabled:opacity-60 cursor-pointer"
                  >
                    Thêm
                  </button>
                </div>

                {!isDemoMode && categories.length > 0 && (
                  <select
                    value={newFoodCategoryId}
                    onChange={(e) => setNewFoodCategoryId(e.target.value)}
                    className="w-full rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-semibold outline-none focus:border-primary"
                  >
                    <option value="">Không gắn danh mục</option>
                    {categories.map((cat) => (
                      <option key={cat.id} value={cat.id}>
                        {cat.name}
                      </option>
                    ))}
                  </select>
                )}
              </form>
            )}

            {/* Food Chips Grid list */}
            {isDemoMode ? (
              foodOptions.length === 0 ? (
                <div className="p-6 text-center text-on-surface-variant/60 font-body text-xs font-semibold border border-dashed border-outline-variant/30 rounded-2xl">
                  Chưa có món ăn nào trong danh sách.
                </div>
              ) : (
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                  {foodOptions.map((food) => (
                    <div
                      key={food.id}
                      className="flex items-center justify-between p-3.5 bg-surface-container-low rounded-xl border border-transparent hover:border-primary/25 transition-all group"
                    >
                      <div className="flex items-center gap-3 min-w-0">
                        <div className="w-3.5 h-3.5 rounded-full shrink-0" style={{ backgroundColor: food.color }} />
                        <span className="font-body text-sm font-semibold text-on-surface truncate">{food.name}</span>
                      </div>
                      <button
                        type="button"
                        onClick={() => void handleRemoveFood(food.id)}
                        className="text-on-surface-variant/40 hover:text-error p-1 hover:scale-110 transition-colors cursor-pointer rounded-full hover:bg-error-container"
                        title="Xóa khỏi vòng quay"
                      >
                        <Trash2 className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  ))}
                </div>
              )
            ) : serverItems.length === 0 ? (
              <div className="p-6 text-center text-on-surface-variant/60 font-body text-xs font-semibold border border-dashed border-outline-variant/30 rounded-2xl">
                Chưa có món ăn nào trong danh sách.
              </div>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                {serverItems.map((food) => {
                  const isEditing = editingItemId === food.id;
                  if (isEditing) {
                    return (
                      <form
                        key={food.id}
                        onSubmit={handleSaveEditFood}
                        className="sm:col-span-2 p-4 bg-surface-container-low rounded-2xl border border-primary/30 space-y-3"
                      >
                        <div className="flex flex-col sm:flex-row gap-2">
                          <input
                            type="text"
                            required
                            maxLength={150}
                            value={editName}
                            onChange={(e) => setEditName(e.target.value)}
                            className="flex-1 bg-white border border-outline-variant rounded-full py-1.5 px-3 text-xs font-semibold outline-none"
                          />
                          <select
                            value={editCategoryId}
                            onChange={(e) => setEditCategoryId(e.target.value)}
                            className="bg-white border border-outline-variant rounded-full py-1.5 px-3 text-xs font-semibold outline-none"
                          >
                            <option value="">Không danh mục</option>
                            {categories.map((c) => (
                              <option key={c.id} value={c.id}>
                                {c.name}
                              </option>
                            ))}
                          </select>
                        </div>

                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <div className="flex items-center gap-1">
                            {PRESET_COLORS.slice(0, 6).map((c) => (
                              <button
                                key={c}
                                type="button"
                                onClick={() => setEditColor(c)}
                                className={`w-5 h-5 rounded-full border cursor-pointer ${
                                  editColor === c ? 'ring-2 ring-primary' : 'border-outline-variant'
                                }`}
                                style={{ backgroundColor: c }}
                              />
                            ))}
                          </div>

                          <label className="inline-flex items-center gap-1.5 text-xs font-bold text-on-surface cursor-pointer">
                            <input
                              type="checkbox"
                              checked={editIsActive}
                              onChange={(e) => setEditIsActive(e.target.checked)}
                              className="accent-primary"
                            />
                            Đang bật trên vòng quay
                          </label>

                          <div className="flex gap-1.5">
                            <button
                              type="submit"
                              disabled={isMutating}
                              className="inline-flex items-center gap-1 rounded-full bg-primary px-3 py-1 text-xs font-bold text-on-primary cursor-pointer"
                            >
                              <Check className="w-3 h-3" /> Lưu
                            </button>
                            <button
                              type="button"
                              onClick={() => setEditingItemId(null)}
                              className="inline-flex items-center gap-1 rounded-full border border-outline-variant bg-white px-3 py-1 text-xs font-bold text-on-surface-variant cursor-pointer"
                            >
                              <X className="w-3 h-3" /> Hủy
                            </button>
                          </div>
                        </div>
                      </form>
                    );
                  }

                  return (
                    <div
                      key={food.id}
                      className={`flex items-center justify-between p-3.5 rounded-xl border transition-all group ${
                        food.isActive
                          ? 'bg-surface-container-low border-transparent hover:border-primary/25'
                          : 'bg-surface-container/40 border-dashed border-outline-variant/40 opacity-65'
                      }`}
                    >
                      <div className="flex items-center gap-3 min-w-0">
                        <div
                          className="w-3.5 h-3.5 rounded-full shrink-0"
                          style={{ backgroundColor: food.color || PRESET_COLORS[0] }}
                        />
                        <div className="min-w-0">
                          <span className="block font-body text-sm font-semibold text-on-surface truncate">
                            {food.name}
                          </span>
                          <span className="block text-[10px] text-on-surface-variant">
                            {food.categoryName ?? 'Chưa phân loại'}
                            {!food.isActive ? ' • Tạm ẩn' : ''}
                          </span>
                        </div>
                      </div>
                      {canWrite && (
                        <div className="flex items-center gap-1 shrink-0">
                          <button
                            type="button"
                            onClick={() => startEditItem(food)}
                            className="text-on-surface-variant/60 hover:text-primary p-1 cursor-pointer rounded-full hover:bg-primary-container/30"
                            title="Sửa món"
                          >
                            <Pencil className="w-3.5 h-3.5" />
                          </button>
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => void handleRemoveFood(food.id)}
                            className="text-on-surface-variant/40 hover:text-error p-1 cursor-pointer rounded-full hover:bg-error-container"
                            title="Xóa khỏi vòng quay"
                          >
                            <Trash2 className="w-3.5 h-3.5" />
                          </button>
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </div>

          {/* Last Eaten & Spin History */}
          <div className="md:col-span-5 flex flex-col gap-6">
            {/* Last Eaten */}
            <div className="bg-primary-container p-6 rounded-3xl shadow-sm border border-primary-container/30 flex-1 flex flex-col justify-between">
              <h4 className="font-headline text-lg font-bold text-on-primary-container mb-3">Lần cuối ăn gì?</h4>
              {isDemoMode ? (
                lastEaten ? (
                  <div className="flex items-center gap-4 bg-white/60 p-4 rounded-2xl border border-white/40">
                    <div className="p-3 bg-primary rounded-full text-on-primary shadow-sm shrink-0">
                      <Utensils className="w-6 h-6" />
                    </div>
                    <div>
                      <p className="font-headline text-base font-bold text-primary">{lastEaten.foodName}</p>
                      <p className="font-body text-xs text-on-surface-variant font-medium">{lastEaten.date}</p>
                    </div>
                  </div>
                ) : (
                  <div className="flex items-center gap-4 bg-white/60 p-4 rounded-2xl border border-white/40">
                    <div className="p-3 bg-primary/20 rounded-full text-primary shadow-sm shrink-0">
                      <Utensils className="w-6 h-6 text-primary" />
                    </div>
                    <div>
                      <p className="font-body text-xs text-on-surface-variant font-medium">
                        2 bạn chưa từng ăn gì cùng nhau cả.
                      </p>
                    </div>
                  </div>
                )
              ) : latestServerSpin ? (
                <div className="flex items-center gap-4 bg-white/70 p-4 rounded-2xl border border-white/40">
                  <div className="p-3 bg-primary rounded-full text-on-primary shadow-sm shrink-0">
                    <Utensils className="w-6 h-6" />
                  </div>
                  <div className="min-w-0">
                    <p className="font-headline text-base font-bold text-primary truncate">
                      {latestServerSpin.selectedFoodItemNameSnapshot}
                    </p>
                    <p className="font-body text-xs text-on-surface-variant font-medium">
                      {formatFriendlyDayMonth(latestServerSpin.resultAt)} ({formatUtcDateTime(latestServerSpin.resultAt)})
                    </p>
                    {latestServerSpin.spunByDisplayName && (
                      <p className="font-body text-[11px] text-on-surface-variant/80">
                        Người quay: {latestServerSpin.spunByDisplayName}
                      </p>
                    )}
                  </div>
                </div>
              ) : (
                <div className="flex items-center gap-4 bg-white/60 p-4 rounded-2xl border border-white/40">
                  <div className="p-3 bg-primary/20 rounded-full text-primary shadow-sm shrink-0">
                    <Utensils className="w-6 h-6 text-primary" />
                  </div>
                  <div>
                    <p className="font-body text-xs text-on-surface-variant font-medium">
                      2 bạn chưa từng quay món ăn cùng nhau cả.
                    </p>
                  </div>
                </div>
              )}
            </div>

            {/* Server Spin History / Quick Tip */}
            {!isDemoMode ? (
              <div className="bg-surface-container-high p-6 rounded-3xl shadow-sm border border-outline-variant/20 flex-1 space-y-3">
                <h4 className="font-headline text-lg font-bold text-primary flex items-center gap-1.5">
                  <History className="w-5 h-5 text-primary" /> Lịch sử quay gần đây
                  {spinTotal > 0 ? ` (${spinHistory.length}/${spinTotal})` : ''}
                </h4>
                {spinHistory.length === 0 ? (
                  <p className="font-body text-xs text-on-surface-variant">Chưa có lượt quay nào được lưu.</p>
                ) : (
                  <div className="space-y-2 max-h-48 overflow-y-auto custom-scrollbar pr-1">
                    {spinHistory.map((spin) => (
                      <div
                        key={spin.id}
                        className="rounded-xl bg-white/80 px-3 py-2 text-xs border border-outline-variant/20"
                      >
                        <div className="flex justify-between items-center gap-2">
                          <span className="font-bold text-primary truncate">{spin.selectedFoodItemNameSnapshot}</span>
                          <span className="text-[10px] text-on-surface-variant shrink-0">
                            {formatUtcDateTime(spin.resultAt)}
                          </span>
                        </div>
                        {spin.note && (
                          <p className="text-[11px] text-on-surface-variant italic mt-0.5 truncate">"{spin.note}"</p>
                        )}
                      </div>
                    ))}
                    {spinHasNext && (
                      <button
                        type="button"
                        disabled={isLoading || isLoadingMoreSpins}
                        onClick={() => void loadMoreSpins()}
                        className="w-full rounded-full border border-outline-variant bg-white py-2 text-xs font-bold text-primary hover:bg-primary-container/20 disabled:opacity-50 cursor-pointer"
                      >
                        {isLoadingMoreSpins
                          ? 'Đang tải thêm...'
                          : `Xem thêm (${Math.max(1, spinTotal - spinHistory.length)} lượt)`}
                      </button>
                    )}
                  </div>
                )}
              </div>
            ) : (
              <div className="bg-surface-container-high p-6 rounded-3xl shadow-sm border border-outline-variant/20 flex-1">
                <h4 className="font-headline text-lg font-bold text-primary mb-2 flex items-center gap-1.5">
                  <Smile className="w-5 h-5 text-primary" /> Mẹo nhỏ cho hai bạn
                </h4>
                <p className="font-body text-xs text-on-surface-variant leading-relaxed font-semibold">
                  Đừng quên thử <strong className="text-primary">Food Roulette</strong> vào mỗi tối Thứ Sáu để tạo thêm
                  bất ngờ và thắp lửa lãng mạn cho buổi hẹn hò của hai đứa nhé!
                </p>
              </div>
            )}
          </div>
        </div>
      </div>

      {/* ROULETTE WINNER MODAL */}
      {showResultModal && winningFood && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-6 animate-in fade-in">
          <div className="bg-white rounded-3xl p-8 md:p-10 max-w-md w-full text-center shadow-2xl border border-primary-container transform animate-in zoom-in-95">
            <div className="mb-4 text-center">
              <div className="w-20 h-20 bg-primary-container rounded-full flex items-center justify-center mx-auto shadow-md animate-bounce">
                <Sparkles className="w-10 h-10 text-primary" />
              </div>
            </div>

            <h3 className="font-headline text-3xl font-bold text-primary mb-2">Chốt rồi nhé!</h3>
            <p className="font-body text-sm text-on-surface-variant font-medium mb-4">
              Hôm nay đôi mình sẽ đi ăn món này nha:
            </p>
            {winnerReplayBadge && (
              <p className="mb-4 inline-block rounded-full bg-secondary-container px-3 py-1 text-[11px] font-bold text-on-secondary-container">
                Kết quả khôi phục theo Idempotency-Key (không quay trùng)
              </p>
            )}

            <div
              className="py-5 px-6 rounded-2xl mb-8 border border-white shadow-inner flex items-center justify-center gap-3"
              style={{ backgroundColor: winningFood.color }}
            >
              <Heart className="w-6 h-6 text-primary fill-primary heart-pulse" />
              <span className="text-2xl font-headline font-bold text-primary">{winningFood.name}</span>
              <Heart className="w-6 h-6 text-primary fill-primary heart-pulse" />
            </div>

            <div className="flex flex-col gap-2.5">
              <button
                type="button"
                onClick={() => {
                  if (isDemoMode) {
                    setLastEaten({
                      foodName: winningFood.name,
                      date: formatDemoLastEatenDate(new Date()),
                    });
                  }
                  setShowResultModal(false);
                }}
                className="w-full bg-primary hover:bg-primary/95 text-on-primary py-3.5 rounded-full font-body text-sm font-bold shadow-md cursor-pointer"
              >
                Tuyệt vời, đi thôi! 🚀
              </button>
              {canWrite && (
                <button
                  type="button"
                  onClick={() => {
                    setShowResultModal(false);
                    spinWheel();
                  }}
                  className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant py-3.5 rounded-full font-body text-sm font-bold cursor-pointer"
                >
                  Quay lại lần nữa 🔄
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
