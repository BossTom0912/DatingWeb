import React, { useEffect, useRef, useState } from 'react';
import {
  AlertTriangle,
  Archive,
  ArrowDownCircle,
  ArrowUpCircle,
  CalendarDays,
  ExternalLink,
  Loader2,
  Pencil,
  PiggyBank as PiggyIcon,
  Plus,
  RefreshCw,
  SlidersHorizontal,
  TrendingUp,
  X,
} from 'lucide-react';
import { Couple, SavingsGoal, SavingsTransaction } from '../types';
import { piggyBankApi } from '../api/endpoints';
import { formatApiErrorMessage, formatMoney, isAbortError } from '../api/adapters';
import { realtimeClient } from '../api/realtimeClient';
import { sessionManager } from '../api/sessionManager';
import {
  ApiRequestError,
  CreatePiggyBankTransactionRequest,
  PiggyBankAdjustmentDirection,
  PiggyBankGoalDetailResponse,
  PiggyBankGoalStatus,
  PiggyBankGoalSummaryResponse,
  PiggyBankTransactionResponse,
  PiggyBankTransactionType,
} from '../api/types';
import { formatDateOnlyDisplay, formatUtcDateTime } from '../utils/dateTime';
import { PendingIdempotentAttempt, resolveIdempotentAttempt } from '../utils/idempotency';

interface PiggyBankScreenProps {
  couple: Couple;
  isDemoMode: boolean;
  isReadOnlyHistory: boolean;
  selectedCoupleId: string | null;
  contextGeneration: number;
  initialSelectedGoalId?: string | null;
  onConsumeFocusedGoal?: () => void;
  onGoalsChanged?: () => void;
  onOpenDatePlan?: (datePlanId: string) => void;
  // Demo mode props
  savingsGoal: SavingsGoal;
  setSavingsGoal: React.Dispatch<React.SetStateAction<SavingsGoal>>;
  savingsTransactions: SavingsTransaction[];
  setSavingsTransactions: React.Dispatch<React.SetStateAction<SavingsTransaction[]>>;
}

interface PendingTxFormSnapshot {
  goalId: string;
  amount: number;
  type: PiggyBankTransactionType;
  adjustmentDirection: PiggyBankAdjustmentDirection | null;
  note: string | null;
}

export default function PiggyBankScreen({
  couple,
  isDemoMode,
  isReadOnlyHistory,
  selectedCoupleId,
  contextGeneration,
  initialSelectedGoalId,
  onConsumeFocusedGoal,
  onGoalsChanged,
  onOpenDatePlan,
  savingsGoal,
  setSavingsGoal,
  savingsTransactions,
  setSavingsTransactions,
}: PiggyBankScreenProps) {
  const [goals, setGoals] = useState<PiggyBankGoalSummaryResponse[]>([]);
  const [selectedGoalId, setSelectedGoalId] = useState<string | null>(null);
  const [selectedGoal, setSelectedGoal] = useState<PiggyBankGoalDetailResponse | null>(null);
  const [transactions, setTransactions] = useState<PiggyBankTransactionResponse[]>([]);
  const [txPage, setTxPage] = useState(1);
  const [txHasNext, setTxHasNext] = useState(false);
  const [txTotal, setTxTotal] = useState(0);

  const [statusFilter, setStatusFilter] = useState<'ALL' | PiggyBankGoalStatus>('ALL');
  const [includeArchived, setIncludeArchived] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  const [sortBy, setSortBy] = useState<'createdAt' | 'name' | 'targetAmount' | 'currentAmount' | 'targetDate'>('createdAt');

  const [txTypeFilter, setTxTypeFilter] = useState<'ALL' | PiggyBankTransactionType>('ALL');

  const [isLoadingGoals, setIsLoadingGoals] = useState(false);
  const [isLoadingDetail, setIsLoadingDetail] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [modalError, setModalError] = useState<string | null>(null);
  const [successNotice, setSuccessNotice] = useState<string | null>(null);

  // Create / Edit Goal Modal
  const [isGoalModalOpen, setIsGoalModalOpen] = useState(false);
  const [editingGoalId, setEditingGoalId] = useState<string | null>(null);
  const [goalName, setGoalName] = useState('');
  const [goalTargetAmount, setGoalTargetAmount] = useState('');
  const [goalCurrency, setGoalCurrency] = useState('VND');
  const [goalTargetDate, setGoalTargetDate] = useState('');

  // Ledger Transaction Form
  const [txAmount, setTxAmount] = useState('');
  const [txType, setTxType] = useState<PiggyBankTransactionType>('Contribution');
  const [txAdjustmentDir, setTxAdjustmentDir] = useState<PiggyBankAdjustmentDirection>('Increase');
  const [txNote, setTxNote] = useState('');

  // Idempotency key preservation across ambiguous failures
  const [pendingTxAttempt, setPendingTxAttempt] =
    useState<PendingIdempotentAttempt<CreatePiggyBankTransactionRequest> | null>(null);
  const [ambiguousTxError, setAmbiguousTxError] = useState<string | null>(null);

  // Explicit 409 PIGGY_GOAL_CONCURRENCY_CONFLICT handling:
  // Reload latest goal and require user manual confirmation — NEVER auto-resubmit with new rowVersion!
  const [concurrencyConflict, setConcurrencyConflict] = useState<{
    message: string;
    pendingAction:
      | { kind: 'transaction'; targetGoalId: string; snapshot: PendingTxFormSnapshot }
      | { kind: 'archive'; targetGoalId: string }
      | {
          kind: 'edit-goal';
          targetGoalId: string;
          name: string;
          targetAmount: number;
          currencyCode: string;
          targetDate: string | null;
        };
  } | null>(null);

  const canQueryServer = !isDemoMode && (couple.isConnected || isReadOnlyHistory);
  const canWriteCouple = isDemoMode || (couple.isConnected && !isReadOnlyHistory);

  const prevSearchRef = useRef(searchQuery);
  const lastLoadedFilterSigRef = useRef<string | null>(null);
  const onConsumeFocusedGoalRef = useRef(onConsumeFocusedGoal);
  onConsumeFocusedGoalRef.current = onConsumeFocusedGoal;
  const selectedGoalIdRef = useRef(selectedGoalId);
  selectedGoalIdRef.current = selectedGoalId;
  const detailLoadSeqRef = useRef(0);
  const detailAbortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    return () => {
      detailAbortRef.current?.abort();
      detailLoadSeqRef.current += 1;
    };
  }, []);

  useEffect(() => {
    detailAbortRef.current?.abort();
    detailLoadSeqRef.current += 1;
    setGoals([]);
    setSelectedGoalId(null);
    setSelectedGoal(null);
    setTransactions([]);
    setTxPage(1);
    setTxHasNext(false);
    setTxTotal(0);
    setIsLoadingDetail(false);
    setError(null);
    setModalError(null);
    setSuccessNotice(null);
    setPendingTxAttempt(null);
    setAmbiguousTxError(null);
    setConcurrencyConflict(null);
    setIsGoalModalOpen(false);
    setEditingGoalId(null);
    setGoalName('');
    setGoalTargetAmount('');
    setGoalCurrency('VND');
    setGoalTargetDate('');
    setTxType('Contribution');
    setTxAdjustmentDir('Increase');
    setTxAmount('');
    setTxNote('');
    setTxTypeFilter('ALL');
    setStatusFilter('ALL');
    setIncludeArchived(false);
    setSearchQuery('');
    prevSearchRef.current = '';
    lastLoadedFilterSigRef.current = null;
  }, [contextGeneration, selectedCoupleId, isDemoMode]);

  const loadGoalDetailAndTransactions = async (goalId: string, page = 1, append = false) => {
    detailAbortRef.current?.abort();
    const controller = new AbortController();
    detailAbortRef.current = controller;
    const seq = ++detailLoadSeqRef.current;
    const gen = sessionManager.getGeneration();
    setIsLoadingDetail(true);
    try {
      const [detail, txPageResult] = await Promise.all([
        piggyBankApi.getGoalById(goalId, controller.signal),
        piggyBankApi.listTransactions(
          goalId,
          {
            pageNumber: page,
            pageSize: 15,
            type: txTypeFilter === 'ALL' ? undefined : txTypeFilter,
            sortBy: 'createdAt',
            sortDirection: 'desc',
          },
          controller.signal,
        ),
      ]);
      if (
        controller.signal.aborted ||
        seq !== detailLoadSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return null;
      }
      setSelectedGoal(detail);
      setSelectedGoalId(detail.id);
      setTransactions((prev) => (append ? [...prev, ...txPageResult.items] : txPageResult.items));
      setTxPage(txPageResult.pageNumber);
      setTxHasNext(txPageResult.hasNextPage);
      setTxTotal(txPageResult.totalItems);
      return detail;
    } catch (err) {
      if (
        controller.signal.aborted ||
        isAbortError(err) ||
        seq !== detailLoadSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return null;
      }
      if (err instanceof ApiRequestError && err.status === 404) {
        setSelectedGoal(null);
        setSelectedGoalId(null);
        setTransactions([]);
      }
      setError(formatApiErrorMessage(err, 'Không thể tải chi tiết mục tiêu Heo Đất.'));
      return null;
    } finally {
      if (seq === detailLoadSeqRef.current && gen === sessionManager.getGeneration()) {
        setIsLoadingDetail(false);
      }
    }
  };

  const fetchFilteredGoalsList = () =>
    piggyBankApi.listGoals({
      status: statusFilter === 'ALL' ? undefined : statusFilter,
      includeArchived: statusFilter === 'Archived' ? true : includeArchived,
      coupleId: selectedCoupleId ?? undefined,
      search: searchQuery.trim() || undefined,
      sortBy,
      sortDirection: sortBy === 'name' ? 'asc' : 'desc',
    });

  const reloadAfterConflict = async (targetGoalId: string): Promise<PiggyBankGoalDetailResponse | null> => {
    const gen = sessionManager.getGeneration();
    setIsLoadingGoals(true);
    try {
      const [list, detail] = await Promise.all([
        fetchFilteredGoalsList(),
        loadGoalDetailAndTransactions(targetGoalId, 1, false),
      ]);
      if (gen !== sessionManager.getGeneration()) return null;
      setGoals(list);
      return detail;
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return null;
      setError(formatApiErrorMessage(err, 'Không thể tải lại mục tiêu sau xung đột.'));
      return null;
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoadingGoals(false);
      }
    }
  };

  const loadGoals = async (
    preferGoalId?: string,
    consumeFocusId?: string | null,
    isCancelled: () => boolean = () => false,
  ) => {
    if (!canQueryServer) return;
    const gen = sessionManager.getGeneration();
    detailAbortRef.current?.abort();
    detailLoadSeqRef.current += 1;
    setIsLoadingDetail(false);
    setIsLoadingGoals(true);
    setError(null);
    try {
      const list = await fetchFilteredGoalsList();
      if (isCancelled() || gen !== sessionManager.getGeneration()) return;
      setGoals(list);

      const explicitTargetId = preferGoalId ?? consumeFocusId ?? undefined;
      if (explicitTargetId) {
        await loadGoalDetailAndTransactions(explicitTargetId, 1, false);
        if (!isCancelled() && gen === sessionManager.getGeneration() && consumeFocusId) {
          onConsumeFocusedGoalRef.current?.();
        }
        return;
      }

      if (list.length === 0) {
        detailAbortRef.current?.abort();
        detailLoadSeqRef.current += 1;
        setIsLoadingDetail(false);
        setSelectedGoalId(null);
        setSelectedGoal(null);
        setTransactions([]);
        return;
      }

      const targetId =
        selectedGoalIdRef.current && list.some((g) => g.id === selectedGoalIdRef.current)
          ? selectedGoalIdRef.current
          : list[0].id;

      await loadGoalDetailAndTransactions(targetId, 1, false);
    } catch (err) {
      if (isCancelled() || isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải danh sách Heo Đất.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoadingGoals(false);
      }
    }
  };

  const latestLoadGoalsRef = useRef(loadGoals);
  latestLoadGoalsRef.current = loadGoals;

  useEffect(() => {
    if (!canQueryServer) return;

    const filterSig = `${canQueryServer}|${statusFilter}|${includeArchived}|${searchQuery}|${sortBy}|${selectedCoupleId ?? ''}|${contextGeneration}`;
    if (!initialSelectedGoalId && lastLoadedFilterSigRef.current === filterSig) {
      return;
    }

    const isSearchTyping = prevSearchRef.current !== searchQuery;
    prevSearchRef.current = searchQuery;
    lastLoadedFilterSigRef.current = filterSig;

    let cancelled = false;
    let completed = false;
    const focusTarget = initialSelectedGoalId ?? null;

    const execute = async () => {
      await latestLoadGoalsRef.current(focusTarget ?? undefined, focusTarget, () => cancelled);
      if (!cancelled) {
        completed = true;
      }
    };

    if (isSearchTyping) {
      const timeoutId = window.setTimeout(() => {
        if (!cancelled) {
          void execute();
        }
      }, 150);
      return () => {
        cancelled = true;
        window.clearTimeout(timeoutId);
        if (!completed && lastLoadedFilterSigRef.current === filterSig) {
          lastLoadedFilterSigRef.current = null;
        }
      };
    }

    void execute();
    return () => {
      cancelled = true;
      if (!completed && lastLoadedFilterSigRef.current === filterSig) {
        lastLoadedFilterSigRef.current = null;
      }
    };
  }, [
    canQueryServer,
    statusFilter,
    includeArchived,
    searchQuery,
    sortBy,
    selectedCoupleId,
    contextGeneration,
    initialSelectedGoalId,
  ]);

  useEffect(() => {
    if (!canQueryServer) return;
    return realtimeClient.subscribe((event) => {
      if (event.eventType === 'PiggyBankChanged' || event.eventType === 'DatePlanChanged') {
        void latestLoadGoalsRef.current(selectedGoalIdRef.current ?? undefined);
      }
    });
  }, [canQueryServer]);

  useEffect(() => {
    if (!canQueryServer || !selectedGoalId) return;
    void loadGoalDetailAndTransactions(selectedGoalId, 1, false);
    return () => {
      detailAbortRef.current?.abort();
      detailLoadSeqRef.current += 1;
      setIsLoadingDetail(false);
    };
  }, [txTypeFilter]);

  const canWithdrawFromCompletedGoal = (
    goal: PiggyBankGoalDetailResponse | null | undefined,
  ): boolean =>
    Boolean(
      goal?.status === 'Completed' &&
        (goal.datePlanStatus === 'Cancelled' ||
          (goal.datePlanStatus === 'Archived' && Boolean(goal.datePlanCancelledAt))),
    );

  useEffect(() => {
    if (canWithdrawFromCompletedGoal(selectedGoal)) {
      setTxType((prev) => (prev === 'Contribution' ? 'Withdrawal' : prev));
      setTxAdjustmentDir('Decrease');
    }
  }, [
    selectedGoal?.id,
    selectedGoal?.status,
    selectedGoal?.datePlanStatus,
    selectedGoal?.datePlanCancelledAt,
  ]);

  const openCreateGoalModal = () => {
    setEditingGoalId(null);
    setGoalName('');
    setGoalTargetAmount('');
    setGoalCurrency('VND');
    setGoalTargetDate('');
    setModalError(null);
    setIsGoalModalOpen(true);
  };

  const openEditGoalModal = (goal: PiggyBankGoalDetailResponse) => {
    setEditingGoalId(goal.id);
    setGoalName(goal.name);
    setGoalTargetAmount(String(goal.targetAmount));
    setGoalCurrency(goal.currencyCode);
    setGoalTargetDate(goal.targetDate ?? '');
    setModalError(null);
    setIsGoalModalOpen(true);
  };

  const handleSaveGoal = async (e: React.FormEvent) => {
    e.preventDefault();
    const cleanName = goalName.trim();
    const parsedTarget = Number(goalTargetAmount.trim());
    const cleanCurrency = goalCurrency.trim().toUpperCase();

    if (!cleanName || Number.isNaN(parsedTarget) || parsedTarget <= 0) {
      setModalError('Tên mục tiêu không rỗng và số tiền mục tiêu phải lớn hơn 0.');
      return;
    }
    if (!/^[A-Z]{3}$/.test(cleanCurrency)) {
      setModalError('Mã tiền tệ phải gồm đúng 3 chữ cái viết hoa (ví dụ: VND, USD).');
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setModalError(null);
    setError(null);
    setSuccessNotice(null);
    setConcurrencyConflict(null);

    try {
      const saved =
        editingGoalId && selectedGoal
          ? await piggyBankApi.updateGoal(editingGoalId, {
              name: cleanName,
              targetAmount: parsedTarget,
              currencyCode: selectedGoal.isCurrencyLocked ? selectedGoal.currencyCode : cleanCurrency,
              targetDate: goalTargetDate.trim() || null,
              expectedRowVersion: selectedGoal.rowVersion,
            })
          : await piggyBankApi.createGoal({
              name: cleanName,
              targetAmount: parsedTarget,
              currencyCode: cleanCurrency,
              targetDate: goalTargetDate.trim() || null,
            });

      if (gen !== sessionManager.getGeneration()) return;
      setIsGoalModalOpen(false);
      setSuccessNotice(editingGoalId ? 'Đã cập nhật mục tiêu Heo Đất.' : 'Đã tạo mục tiêu Heo Đất mới.');
      await loadGoals(saved.id);
      onGoalsChanged?.();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      if (err instanceof ApiRequestError && err.code === 'PIGGY_GOAL_CONCURRENCY_CONFLICT' && editingGoalId) {
        const targetGoalId = editingGoalId;
        const latestGoal = await reloadAfterConflict(targetGoalId);
        if (gen !== sessionManager.getGeneration()) return;
        setIsGoalModalOpen(false);
        if (!latestGoal || latestGoal.id !== targetGoalId) {
          setError('Mục tiêu không còn tồn tại hoặc đã bị xóa.');
        } else if (latestGoal.status === 'Archived') {
          setError(
            '[PIGGY_GOAL_ARCHIVED] Mục tiêu này vừa được lưu trữ (Archived) ở nơi khác nên không thể tiếp tục chỉnh sửa.',
          );
        } else {
          setConcurrencyConflict({
            message:
              '[PIGGY_GOAL_CONCURRENCY_CONFLICT] Mục tiêu vừa được cập nhật ở nơi khác. Số liệu mới nhất đã được tải lại — vui lòng kiểm tra và xác nhận lại nếu bạn muốn áp dụng thay đổi.',
            pendingAction: {
              kind: 'edit-goal',
              targetGoalId,
              name: cleanName,
              targetAmount: parsedTarget,
              currencyCode: latestGoal.isCurrencyLocked ? latestGoal.currencyCode : cleanCurrency,
              targetDate: goalTargetDate.trim() || null,
            },
          });
        }
      } else {
        setModalError(formatApiErrorMessage(err, 'Không thể lưu mục tiêu Heo Đất.'));
      }
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleArchiveGoal = async () => {
    if (!selectedGoal || !canWriteCouple) return;
    if (!window.confirm(`Lưu trữ mục tiêu "${selectedGoal.name}"? Sau khi lưu trữ sẽ không thể thêm giao dịch.`)) {
      return;
    }

    const gen = sessionManager.getGeneration();
    const targetGoalId = selectedGoal.id;
    setIsMutating(true);
    setError(null);
    setSuccessNotice(null);
    setConcurrencyConflict(null);

    try {
      const archived = await piggyBankApi.archiveGoal(targetGoalId, selectedGoal.rowVersion);
      if (gen !== sessionManager.getGeneration()) return;
      setSuccessNotice(`Đã lưu trữ mục tiêu "${archived.name}".`);
      await loadGoals(archived.id);
      onGoalsChanged?.();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      if (err instanceof ApiRequestError && err.code === 'PIGGY_GOAL_CONCURRENCY_CONFLICT') {
        const latestGoal = await reloadAfterConflict(targetGoalId);
        if (gen !== sessionManager.getGeneration()) return;
        if (!latestGoal || latestGoal.id !== targetGoalId) {
          setError('Mục tiêu không còn tồn tại hoặc đã bị xóa.');
        } else if (latestGoal.status === 'Archived') {
          setError('[PIGGY_GOAL_ARCHIVED] Mục tiêu này đã được lưu trữ (Archived) ở nơi khác trước đó.');
        } else {
          setConcurrencyConflict({
            message:
              '[PIGGY_GOAL_CONCURRENCY_CONFLICT] Mục tiêu vừa có thay đổi trước khi lưu trữ. Dữ liệu mới nhất đã được tải lại — bạn có chắc muốn xác nhận lưu trữ lại không?',
            pendingAction: { kind: 'archive', targetGoalId },
          });
        }
      } else {
        setError(formatApiErrorMessage(err, 'Không thể lưu trữ mục tiêu.'));
      }
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const executeTransactionRequest = async (
    goalId: string,
    attempt: PendingIdempotentAttempt<CreatePiggyBankTransactionRequest>,
  ) => {
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    setSuccessNotice(null);
    setAmbiguousTxError(null);
    setConcurrencyConflict(null);

    try {
      const outcome = await piggyBankApi.createTransaction(goalId, attempt.payload, attempt.idempotencyKey);
      if (gen !== sessionManager.getGeneration()) return;

      setPendingTxAttempt(null);
      setTxAmount('');
      setTxNote('');
      setSuccessNotice(
        outcome.isIdempotentReplay
          ? 'Giao dịch đã được ghi nhận trước đó (khôi phục theo Idempotency-Key).'
          : `Đã ghi nhận giao dịch ${outcome.result.transaction.type} (${outcome.result.transaction.signedDelta >= 0 ? '+' : ''}${formatMoney(outcome.result.transaction.signedDelta, outcome.result.currencyCode)}).`,
      );
      await loadGoals(goalId);
      onGoalsChanged?.();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;

      if (err instanceof ApiRequestError && err.isAmbiguousNetworkOrServer) {
        // Keep exact same Idempotency-Key & payload for safe user-initiated retry!
        setPendingTxAttempt(attempt);
        setAmbiguousTxError(
          `${formatApiErrorMessage(err, 'Mất kết nối khi ghi sổ quỹ.')} Giữ nguyên Idempotency-Key (${attempt.idempotencyKey.slice(0, 8)}...) — nhấn "Thử lại cùng giao dịch" để kiểm tra kết quả mà không cộng/trừ trùng.`,
        );
      } else if (err instanceof ApiRequestError && err.code === 'PIGGY_GOAL_CONCURRENCY_CONFLICT') {
        setPendingTxAttempt(null);
        const latestGoal = await reloadAfterConflict(goalId);
        if (gen !== sessionManager.getGeneration()) return;
        if (!latestGoal || latestGoal.id !== goalId) {
          setError('Mục tiêu không còn tồn tại hoặc đã bị xóa.');
        } else if (latestGoal.status === 'Archived') {
          setError(
            '[PIGGY_GOAL_ARCHIVED] Mục tiêu này vừa được lưu trữ (Archived) ở nơi khác nên không thể ghi nhận thêm giao dịch.',
          );
        } else {
          // DO NOT auto-retry with new rowVersion! Require explicit user confirmation.
          setConcurrencyConflict({
            message:
              '[PIGGY_GOAL_CONCURRENCY_CONFLICT] Số dư hoặc phiên bản mục tiêu vừa thay đổi bởi thao tác khác. Dữ liệu mới nhất đã được tải lại — hãy kiểm tra số dư hiện tại và bấm xác nhận lại nếu bạn vẫn muốn thực hiện giao dịch.',
            pendingAction: {
              kind: 'transaction',
              targetGoalId: goalId,
              snapshot: {
                goalId,
                amount: attempt.payload.amount,
                type: attempt.payload.type,
                adjustmentDirection: attempt.payload.adjustmentDirection ?? null,
                note: attempt.payload.note ?? null,
              },
            },
          });
        }
      } else {
        setPendingTxAttempt(null);
        setError(formatApiErrorMessage(err, 'Không thể tạo giao dịch sổ quỹ.'));
      }
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleSubmitTransaction = (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedGoal || !canWriteCouple) return;

    const amount = Number(txAmount.trim());
    if (Number.isNaN(amount) || amount <= 0) {
      setError('Số tiền giao dịch phải lớn hơn 0.');
      return;
    }

    const cleanNote = txNote.trim() || null;
    if (txType === 'Adjustment' && !cleanNote) {
      setError('Giao dịch điều chỉnh (Adjustment) bắt buộc phải có lý do / ghi chú.');
      return;
    }

    const payload: CreatePiggyBankTransactionRequest = {
      amount,
      type: txType,
      adjustmentDirection: txType === 'Adjustment' ? txAdjustmentDir : null,
      note: cleanNote,
      expectedRowVersion: selectedGoal.rowVersion,
    };

    const attempt = resolveIdempotentAttempt(pendingTxAttempt, payload, selectedGoal.id);
    setPendingTxAttempt(attempt);
    void executeTransactionRequest(selectedGoal.id, attempt);
  };

  const handleConfirmAfterConflict = async () => {
    if (!concurrencyConflict || !selectedGoal) return;
    const action = concurrencyConflict.pendingAction;
    setConcurrencyConflict(null);

    if (selectedGoal.id !== action.targetGoalId) {
      setError(
        'Mục tiêu đang chọn không khớp với mục tiêu gặp xung đột. Đã hủy thao tác xác nhận để tránh ghi đè nhầm.',
      );
      return;
    }

    if (selectedGoal.status === 'Archived') {
      setError('[PIGGY_GOAL_ARCHIVED] Mục tiêu đã được lưu trữ (Archived) nên không thể tiếp tục thao tác.');
      return;
    }

    if (action.kind === 'transaction') {
      const isCancelledCompletedWithdraw = canWithdrawFromCompletedGoal(selectedGoal);
      if (
        selectedGoal.status === 'Completed' &&
        (!isCancelledCompletedWithdraw || action.snapshot.type === 'Contribution')
      ) {
        setError('[PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED] Mục tiêu đã hoàn thành nên không thể ghi nhận giao dịch này.');
        return;
      }

      const freshPayload: CreatePiggyBankTransactionRequest = {
        amount: action.snapshot.amount,
        type: action.snapshot.type,
        adjustmentDirection: action.snapshot.adjustmentDirection,
        note: action.snapshot.note,
        expectedRowVersion: selectedGoal.rowVersion,
      };
      const freshAttempt = resolveIdempotentAttempt(null, freshPayload, selectedGoal.id);
      setPendingTxAttempt(freshAttempt);
      await executeTransactionRequest(selectedGoal.id, freshAttempt);
      return;
    }

    if (action.kind === 'archive') {
      const gen = sessionManager.getGeneration();
      setIsMutating(true);
      try {
        const archived = await piggyBankApi.archiveGoal(selectedGoal.id, selectedGoal.rowVersion);
        if (gen !== sessionManager.getGeneration()) return;
        setSuccessNotice(`Đã lưu trữ mục tiêu "${archived.name}".`);
        await loadGoals(archived.id);
        onGoalsChanged?.();
      } catch (err) {
        if (!isAbortError(err) && gen === sessionManager.getGeneration()) {
          if (err instanceof ApiRequestError && err.code === 'PIGGY_GOAL_CONCURRENCY_CONFLICT') {
            await reloadAfterConflict(action.targetGoalId);
          }
          setError(formatApiErrorMessage(err, 'Không thể lưu trữ mục tiêu sau xung đột.'));
        }
      } finally {
        if (gen === sessionManager.getGeneration()) setIsMutating(false);
      }
      return;
    }

    if (action.kind === 'edit-goal') {
      const gen = sessionManager.getGeneration();
      setIsMutating(true);
      try {
        const saved = await piggyBankApi.updateGoal(selectedGoal.id, {
          name: action.name,
          targetAmount: action.targetAmount,
          currencyCode: selectedGoal.isCurrencyLocked ? selectedGoal.currencyCode : action.currencyCode,
          targetDate: action.targetDate,
          expectedRowVersion: selectedGoal.rowVersion,
        });
        if (gen !== sessionManager.getGeneration()) return;
        setSuccessNotice('Đã cập nhật mục tiêu theo phiên bản mới nhất.');
        await loadGoals(saved.id);
        onGoalsChanged?.();
      } catch (err) {
        if (!isAbortError(err) && gen === sessionManager.getGeneration()) {
          if (err instanceof ApiRequestError && err.code === 'PIGGY_GOAL_CONCURRENCY_CONFLICT') {
            await reloadAfterConflict(action.targetGoalId);
          }
          setError(formatApiErrorMessage(err, 'Không thể cập nhật mục tiêu sau xung đột.'));
        }
      } finally {
        if (gen === sessionManager.getGeneration()) setIsMutating(false);
      }
    }
  };

  // DEMO MODE RENDERING
  if (isDemoMode) {
    const handleDemoDeposit = (e: React.FormEvent) => {
      e.preventDefault();
      const amt = Number(txAmount.trim());
      if (Number.isNaN(amt) || amt <= 0) return;
      const delta = txType === 'Withdrawal' ? -amt : amt;
      const nextBalance = Math.max(0, Math.min(savingsGoal.targetAmount, savingsGoal.currentAmount + delta));
      setSavingsGoal({ ...savingsGoal, currentAmount: nextBalance });
      setSavingsTransactions((prev) => [
        {
          id: `demo-tx-${Date.now()}`,
          amount: amt,
          date: new Date().toLocaleDateString('vi-VN'),
          note: txNote.trim() || 'Giao dịch Demo',
          sender: couple.name1,
          type: txType,
          signedDelta: delta,
        },
        ...prev,
      ]);
      setTxAmount('');
      setTxNote('');
    };

    return (
      <div className="flex-grow max-w-5xl mx-auto py-4 space-y-8">
        <header className="py-6 border-b border-outline-variant/10">
          <h2 className="font-headline text-3xl font-bold text-primary">Heo Đất Chung (Demo)</h2>
          <p className="font-body text-sm text-on-surface-variant">
            Chế độ xem thử cục bộ — dữ liệu không chạm tài khoản thật.
          </p>
        </header>

        <div className="grid md:grid-cols-2 gap-6">
          <div className="bg-white rounded-3xl p-8 shadow-md border border-primary-container/25 space-y-4">
            <h3 className="font-headline text-2xl font-bold text-primary">{savingsGoal.name}</h3>
            <p className="font-headline text-3xl font-bold text-secondary">
              {savingsGoal.currentAmount.toLocaleString('vi-VN')}đ / {savingsGoal.targetAmount.toLocaleString('vi-VN')}đ
            </p>
            <form onSubmit={handleDemoDeposit} className="space-y-3 pt-2">
              <input
                type="number"
                required
                min="1"
                value={txAmount}
                onChange={(e) => setTxAmount(e.target.value)}
                placeholder="Số tiền..."
                className="w-full rounded-full border border-outline-variant px-4 py-2.5 text-sm outline-none"
              />
              <input
                type="text"
                value={txNote}
                onChange={(e) => setTxNote(e.target.value)}
                placeholder="Ghi chú..."
                className="w-full rounded-full border border-outline-variant px-4 py-2.5 text-sm outline-none"
              />
              <button
                type="submit"
                className="w-full rounded-full bg-primary py-3 text-xs font-bold text-on-primary cursor-pointer"
              >
                Ghi nhận Demo
              </button>
            </form>
          </div>

          <div className="bg-white rounded-3xl p-8 shadow-md border border-outline-variant/25 space-y-3">
            <h4 className="font-headline text-lg font-bold text-primary">Lịch sử Demo</h4>
            {savingsTransactions.map((tx) => {
              const delta = tx.signedDelta ?? (tx.type === 'Withdrawal' ? -tx.amount : tx.amount);
              const isNegative = delta < 0;
              return (
                <div key={tx.id} className="flex justify-between items-center text-xs border-b border-outline-variant/20 pb-2">
                  <span>{tx.sender}: {tx.note}</span>
                  <span className={`font-bold ${isNegative ? 'text-error' : 'text-primary'}`}>
                    {isNegative ? '-' : '+'}
                    {Math.abs(delta).toLocaleString('vi-VN')}đ
                  </span>
                </div>
              );
            })}
          </div>
        </div>
      </div>
    );
  }

  if (!couple.isConnected && !isReadOnlyHistory) {
    return (
      <div className="max-w-3xl mx-auto my-12 rounded-3xl bg-white p-10 text-center shadow-md border border-primary-container/30 space-y-3">
        <PiggyIcon className="w-10 h-10 text-primary/40 mx-auto" />
        <h2 className="font-headline text-2xl font-bold text-primary">Sổ Tiết Kiệm Heo Đất</h2>
        <p className="font-body text-sm text-on-surface-variant">
          Bạn chưa ghép đôi. Hãy ghép đôi để tạo mục tiêu tiết kiệm chung hoặc xem lịch sử cặp đôi cũ.
        </p>
      </div>
    );
  }

  const isLinkedToActiveDatePlan = Boolean(
    selectedGoal?.datePlanId &&
      (selectedGoal.datePlanStatus === 'Draft' || selectedGoal.datePlanStatus === 'Planned'),
  );
  const isCancelledPlanCompletedWithdrawOnly = canWithdrawFromCompletedGoal(selectedGoal);
  const isGoalLockedForTx =
    !canWriteCouple ||
    !selectedGoal ||
    selectedGoal.status === 'Archived' ||
    (selectedGoal.status === 'Completed' && !isCancelledPlanCompletedWithdrawOnly);

  return (
    <div className="flex-grow max-w-7xl mx-auto pb-20 space-y-8">
      {/* Header */}
      <header className="flex flex-wrap justify-between items-center gap-4 py-6 border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Sổ Tiết Kiệm Heo Đất</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">
            Sổ tay theo dõi quỹ chung thủ công (không chuyển tiền thật) cùng kiểm soát xung đột phiên bản
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => void loadGoals(selectedGoalId ?? undefined)}
            disabled={isLoadingGoals}
            className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoadingGoals ? 'animate-spin' : ''}`} />
            Làm mới
          </button>
          {canWriteCouple && (
            <button
              type="button"
              id="btn-create-piggy-goal"
              onClick={openCreateGoalModal}
              className="inline-flex items-center gap-1.5 rounded-full bg-primary px-5 py-2.5 text-xs font-bold text-on-primary shadow-md hover:bg-primary/90 cursor-pointer"
            >
              <Plus className="w-4 h-4" />
              Tạo mục tiêu mới
            </button>
          )}
        </div>
      </header>

      {error && (
        <div className="rounded-2xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
          {error}
        </div>
      )}

      {successNotice && (
        <div className="rounded-2xl bg-primary-container px-4 py-3 text-xs font-semibold text-on-primary-container">
          {successNotice}
        </div>
      )}

      {ambiguousTxError && pendingTxAttempt && selectedGoal && (
        <div className="rounded-2xl border border-amber-300 bg-amber-50 p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div className="flex items-start gap-2.5 text-xs font-semibold text-amber-900">
            <AlertTriangle className="w-4 h-4 text-amber-600 shrink-0 mt-0.5" />
            <span>{ambiguousTxError}</span>
          </div>
          <button
            type="button"
            disabled={isMutating}
            onClick={() => void executeTransactionRequest(selectedGoal.id, pendingTxAttempt)}
            className="rounded-full bg-amber-600 hover:bg-amber-700 px-4 py-2 text-xs font-bold text-white shrink-0 cursor-pointer"
          >
            Thử lại cùng giao dịch
          </button>
        </div>
      )}

      {/* Filter / Search Bar */}
      <div className="flex flex-wrap items-center gap-3 bg-white p-4 rounded-2xl border border-outline-variant/25 shadow-sm">
        <input
          type="text"
          value={searchQuery}
          onChange={(e) => setSearchQuery(e.target.value)}
          placeholder="Tìm mục tiêu tiết kiệm..."
          className="flex-1 min-w-[200px] rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none focus:border-primary"
        />
        <select
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.target.value as 'ALL' | PiggyBankGoalStatus)}
          className="rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold outline-none"
        >
          <option value="ALL">Active & Completed</option>
          <option value="Active">Đang tích lũy (Active)</option>
          <option value="Completed">Đã đạt đích (Completed)</option>
          <option value="Archived">Đã lưu trữ (Archived)</option>
        </select>
        <select
          value={sortBy}
          onChange={(e) => setSortBy(e.target.value as typeof sortBy)}
          className="rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold outline-none"
        >
          <option value="createdAt">Mới nhất</option>
          <option value="name">Theo tên</option>
          <option value="currentAmount">Số dư hiện tại</option>
          <option value="targetAmount">Mục tiêu</option>
          <option value="targetDate">Ngày đích</option>
        </select>
        <label className="inline-flex items-center gap-1.5 text-xs font-bold text-on-surface-variant cursor-pointer">
          <input
            type="checkbox"
            checked={includeArchived}
            onChange={(e) => setIncludeArchived(e.target.checked)}
            className="accent-primary"
          />
          Hiện Archived
        </label>
      </div>

      {/* Main Content Grid */}
      {isLoadingGoals && goals.length === 0 && !selectedGoal ? (
        <div className="flex items-center justify-center py-20 gap-2 text-sm font-semibold text-on-surface-variant">
          <Loader2 className="w-6 h-6 animate-spin text-primary" />
          Đang tải danh sách Heo Đất...
        </div>
      ) : goals.length === 0 && !selectedGoal ? (
        <div className="rounded-3xl bg-white p-12 text-center shadow-md border border-primary-container/25 space-y-4">
          <div className="mx-auto w-16 h-16 rounded-full bg-secondary-container flex items-center justify-center text-secondary">
            <PiggyIcon className="w-8 h-8" />
          </div>
          <h3 className="font-headline text-2xl font-bold text-primary">Chưa có mục tiêu tiết kiệm</h3>
          <p className="font-body text-sm text-on-surface-variant max-w-md mx-auto">
            Hãy lập một mục tiêu chung (du lịch, kỷ niệm, quỹ ước mơ) để cả hai cùng theo dõi đóng góp nhé!
          </p>
          {canWriteCouple && (
            <button
              type="button"
              onClick={openCreateGoalModal}
              className="inline-flex items-center gap-2 rounded-full bg-primary px-6 py-3 text-xs font-bold text-on-primary shadow-md cursor-pointer"
            >
              <Plus className="w-4 h-4" /> Tạo mục tiêu đầu tiên
            </button>
          )}
        </div>
      ) : (
        <div className="grid grid-cols-1 lg:grid-cols-12 gap-8">
          {/* Left: Goals List (4 cols) */}
          <aside className="lg:col-span-4 space-y-3">
            <h3 className="font-headline text-lg font-bold text-primary">Danh sách mục tiêu ({goals.length})</h3>
            {goals.length === 0 ? (
              <p className="rounded-2xl border border-dashed border-outline-variant/40 bg-white p-4 text-xs font-semibold text-on-surface-variant">
                Không có mục tiêu nào khớp bộ lọc hiện tại.
              </p>
            ) : (
              <div className="space-y-3 max-h-[600px] overflow-y-auto custom-scrollbar pr-1">
              {goals.map((g) => {
                const isSelected = g.id === selectedGoalId;
                const pct = Math.min(100, Math.round((g.currentAmount / Math.max(1, g.targetAmount)) * 100));
                return (
                  <button
                    key={g.id}
                    type="button"
                    onClick={() => {
                      setPendingTxAttempt(null);
                      setAmbiguousTxError(null);
                      setConcurrencyConflict(null);
                      void loadGoalDetailAndTransactions(g.id, 1, false);
                    }}
                    className={`w-full text-left rounded-2xl border p-4 transition cursor-pointer space-y-2 ${
                      isSelected
                        ? 'bg-secondary-container/35 border-secondary shadow-sm'
                        : 'bg-white border-outline-variant/30 hover:border-secondary/45'
                    }`}
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="font-headline text-base font-bold text-primary truncate">{g.name}</span>
                      <span className="rounded-full bg-white px-2.5 py-0.5 text-[10px] font-bold text-secondary border border-secondary/20 shrink-0">
                        {g.status}
                      </span>
                    </div>
                    {g.datePlanId && (
                      <div className="flex items-center gap-1.5 text-[10px] font-bold text-primary/80">
                        <CalendarDays className="w-3 h-3 text-secondary shrink-0" />
                        <span className="truncate">
                          Gắn Kế hoạch{g.datePlanTitle ? `: ${g.datePlanTitle}` : ''}
                        </span>
                      </div>
                    )}
                    <p className="text-xs font-bold text-on-surface">
                      {formatMoney(g.currentAmount, g.currencyCode)} / {formatMoney(g.targetAmount, g.currencyCode)}
                    </p>
                    <div className="h-2 w-full rounded-full bg-surface-container overflow-hidden">
                      <div className="h-full bg-secondary rounded-full" style={{ width: `${pct}%` }} />
                    </div>
                    {g.targetDate && (
                      <p className="text-[11px] text-on-surface-variant">
                        Ngày đích: {formatDateOnlyDisplay(g.targetDate)}
                      </p>
                    )}
                  </button>
                );
              })}
              </div>
            )}
          </aside>

          {/* Right: Selected Goal Detail, Ledger Form & Ledger History (8 cols) */}
          <section className="lg:col-span-8 space-y-6">
            {selectedGoal && (
              <>
                {!goals.some((g) => g.id === selectedGoal.id) && (
                  <div className="rounded-2xl border border-secondary/30 bg-secondary-container/25 px-4 py-3 flex flex-wrap items-center justify-between gap-2 text-xs font-semibold text-primary">
                    <span>
                      Đang hiển thị mục tiêu ngoài bộ lọc hiện tại (Trạng thái: <strong>{selectedGoal.status}</strong>).
                    </span>
                    {selectedGoal.status === 'Archived' && !includeArchived && (
                      <button
                        type="button"
                        onClick={() => setIncludeArchived(true)}
                        className="rounded-full bg-white px-3 py-1 text-[11px] font-bold text-secondary border border-secondary/30 hover:bg-secondary hover:text-on-secondary cursor-pointer"
                      >
                        Hiện các mục Archived
                      </button>
                    )}
                  </div>
                )}
                {/* Selected Goal Summary Card */}
                <div className="bg-white rounded-3xl p-7 shadow-md border border-primary-container/25 space-y-5">
                  <div className="flex flex-wrap items-start justify-between gap-4">
                    <div>
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="rounded-full bg-secondary-container px-3 py-1 text-[10px] font-bold uppercase tracking-wider text-on-secondary-container">
                          {selectedGoal.status}
                        </span>
                        {selectedGoal.datePlanId && (
                          <span className="inline-flex items-center gap-1 rounded-full bg-primary-container/35 px-3 py-1 text-[10px] font-bold text-primary">
                            <CalendarDays className="w-3 h-3" />
                            Kế hoạch: {selectedGoal.datePlanTitle ?? 'Đã liên kết'}
                            {selectedGoal.datePlanStatus ? ` (${selectedGoal.datePlanStatus})` : ''}
                          </span>
                        )}
                        {selectedGoal.isCurrencyLocked && (
                          <span className="rounded-full bg-surface-container px-3 py-1 text-[10px] font-bold text-on-surface-variant">
                            Khóa tiền tệ ({selectedGoal.currencyCode})
                          </span>
                        )}
                        {isLoadingDetail && <Loader2 className="w-4 h-4 animate-spin text-primary" />}
                      </div>
                      <h3 className="mt-2 font-headline text-2xl font-bold text-primary">{selectedGoal.name}</h3>
                      {selectedGoal.targetDate && (
                        <p className="text-xs font-semibold text-on-surface-variant mt-0.5">
                          Mục tiêu ngày: {formatDateOnlyDisplay(selectedGoal.targetDate)}
                        </p>
                      )}
                      {isLinkedToActiveDatePlan && (
                        <p className="mt-1.5 text-xs font-medium text-secondary">
                          Mục tiêu đang đồng bộ tự động với Kế hoạch hẹn hò — chỉnh sửa ngân sách hoặc lưu trữ tại tab Kế hoạch.
                        </p>
                      )}
                    </div>

                    <div className="flex flex-wrap items-center gap-2">
                      {selectedGoal.datePlanId && onOpenDatePlan && (
                        <button
                          type="button"
                          onClick={() => onOpenDatePlan(selectedGoal.datePlanId!)}
                          className="inline-flex items-center gap-1.5 rounded-full border border-secondary/35 bg-secondary-container/25 px-3.5 py-2 text-xs font-bold text-secondary hover:bg-secondary hover:text-on-secondary transition cursor-pointer"
                        >
                          <ExternalLink className="w-3.5 h-3.5" /> Mở Kế hoạch
                        </button>
                      )}
                      {canWriteCouple && selectedGoal.status !== 'Archived' && !isLinkedToActiveDatePlan && (
                        <>
                          <button
                            type="button"
                            onClick={() => openEditGoalModal(selectedGoal)}
                            className="inline-flex items-center gap-1 rounded-full border border-outline-variant bg-white px-3.5 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 cursor-pointer"
                          >
                            <Pencil className="w-3.5 h-3.5" /> Sửa mục tiêu
                          </button>
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => void handleArchiveGoal()}
                            className="inline-flex items-center gap-1 rounded-full border border-outline-variant bg-surface-container-low px-3.5 py-2 text-xs font-bold text-on-surface-variant hover:text-error cursor-pointer"
                          >
                            <Archive className="w-3.5 h-3.5" /> Lưu trữ
                          </button>
                        </>
                      )}
                    </div>
                  </div>

                  <div>
                    <div className="flex items-baseline justify-between gap-2 mb-2">
                      <span className="font-headline text-3xl font-bold text-on-background">
                        {formatMoney(selectedGoal.currentAmount, selectedGoal.currencyCode)}
                      </span>
                      <span className="font-body text-xs font-bold text-on-surface-variant">
                        Mục tiêu: {formatMoney(selectedGoal.targetAmount, selectedGoal.currencyCode)} (
                        {Math.min(
                          100,
                          Math.round((selectedGoal.currentAmount / Math.max(1, selectedGoal.targetAmount)) * 100),
                        )}
                        %)
                      </span>
                    </div>
                    <div className="h-3.5 w-full rounded-full bg-secondary-container overflow-hidden">
                      <div
                        className="h-full bg-secondary rounded-full transition-all duration-500"
                        style={{
                          width: `${Math.min(
                            100,
                            (selectedGoal.currentAmount / Math.max(1, selectedGoal.targetAmount)) * 100,
                          )}%`,
                        }}
                      />
                    </div>
                  </div>
                </div>

                {concurrencyConflict && (
                  <div
                    role="alert"
                    className="rounded-2xl border-2 border-error/40 bg-error-container/30 p-5 space-y-3"
                  >
                    <div className="flex items-start gap-2.5 text-xs font-bold text-on-error-container">
                      <AlertTriangle className="w-5 h-5 text-error shrink-0" />
                      <div>
                        <p>{concurrencyConflict.message}</p>
                        <p className="mt-1 font-semibold">
                          Trạng thái mới nhất trên server: Số dư{' '}
                          <strong>{formatMoney(selectedGoal.currentAmount, selectedGoal.currencyCode)}</strong> /{' '}
                          {formatMoney(selectedGoal.targetAmount, selectedGoal.currencyCode)} • Trạng thái:{' '}
                          <strong>{selectedGoal.status}</strong>
                        </p>
                      </div>
                    </div>
                    <div className="flex flex-wrap gap-2">
                      <button
                        type="button"
                        id="btn-confirm-piggy-conflict"
                        disabled={isMutating}
                        onClick={() => void handleConfirmAfterConflict()}
                        className="rounded-full bg-primary px-5 py-2 text-xs font-bold text-on-primary shadow-sm hover:bg-primary/90 cursor-pointer"
                      >
                        Xác nhận áp dụng lại theo phiên bản mới
                      </button>
                      <button
                        type="button"
                        onClick={() => setConcurrencyConflict(null)}
                        className="rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-on-surface-variant cursor-pointer"
                      >
                        Hủy bỏ
                      </button>
                    </div>
                  </div>
                )}

                {/* New Ledger Transaction Form */}
                <div className="bg-white rounded-3xl p-7 shadow-sm border border-outline-variant/30 space-y-4">
                  <h4 className="font-headline text-lg font-bold text-primary flex items-center gap-2">
                    <TrendingUp className="w-5 h-5 text-primary" /> Ghi nhận giao dịch sổ quỹ
                  </h4>

                  {isGoalLockedForTx ? (
                    <p className="rounded-xl bg-surface-container-low px-4 py-3 text-xs font-semibold text-on-surface-variant">
                      {!canWriteCouple
                        ? 'Đang xem chế độ chỉ đọc — không thể ghi giao dịch.'
                        : `Mục tiêu đang ở trạng thái ${selectedGoal.status} nên không nhận thêm giao dịch.`}
                    </p>
                  ) : (
                    <form onSubmit={handleSubmitTransaction} className="space-y-4">
                      {isCancelledPlanCompletedWithdrawOnly && (
                        <p className="rounded-xl bg-secondary-container/30 border border-secondary/25 px-4 py-2.5 text-xs font-semibold text-primary">
                          {selectedGoal.datePlanStatus === 'Archived'
                            ? 'Kế hoạch gắn với mục tiêu này đã bị hủy trước khi lưu trữ (Archived). Bạn vẫn có thể Rút quỹ (-) hoặc Điều chỉnh giảm (- Decrease) để hoàn số dư đã tích.'
                            : 'Kế hoạch gắn với mục tiêu này đã bị hủy sau khi hoàn thành quỹ. Bạn vẫn có thể Rút quỹ (-) hoặc Điều chỉnh giảm (- Decrease) để hoàn số dư đã tích.'}
                        </p>
                      )}

                      {/* Transaction Type Selector */}
                      <div className="grid grid-cols-3 gap-2">
                        {(
                          [
                            { id: 'Contribution', label: 'Đóng góp (+)', icon: ArrowUpCircle },
                            { id: 'Withdrawal', label: 'Rút quỹ (-)', icon: ArrowDownCircle },
                            { id: 'Adjustment', label: 'Điều chỉnh (±)', icon: SlidersHorizontal },
                          ] as const
                        ).map((opt) => {
                          const Icon = opt.icon;
                          const active = txType === opt.id;
                          const isDisabledOption =
                            isCancelledPlanCompletedWithdrawOnly && opt.id === 'Contribution';
                          return (
                            <button
                              key={opt.id}
                              type="button"
                              disabled={isDisabledOption}
                              onClick={() => {
                                setTxType(opt.id);
                                if (isCancelledPlanCompletedWithdrawOnly && opt.id === 'Adjustment') {
                                  setTxAdjustmentDir('Decrease');
                                }
                                setPendingTxAttempt(null);
                              }}
                              className={`flex items-center justify-center gap-1.5 rounded-full border py-2.5 px-3 text-xs font-bold transition ${
                                isDisabledOption
                                  ? 'opacity-45 cursor-not-allowed bg-surface-container-low text-on-surface-variant border-outline-variant'
                                  : active
                                    ? 'bg-primary text-on-primary border-primary shadow-sm cursor-pointer'
                                    : 'bg-surface-container-low text-on-surface-variant border-outline-variant cursor-pointer'
                              }`}
                            >
                              <Icon className="w-3.5 h-3.5" />
                              {opt.label}
                            </button>
                          );
                        })}
                      </div>

                      {/* Adjustment Direction (required when Adjustment) */}
                      {txType === 'Adjustment' && (
                        <div className="rounded-2xl bg-surface-container-low p-4 border border-outline-variant/30 space-y-2">
                          <label className="block text-xs font-bold text-secondary">
                            Chiều điều chỉnh (bắt buộc cho Adjustment)
                          </label>
                          <div className="grid grid-cols-2 gap-2">
                            <button
                              type="button"
                              disabled={isCancelledPlanCompletedWithdrawOnly}
                              onClick={() => {
                                setTxAdjustmentDir('Increase');
                                setPendingTxAttempt(null);
                              }}
                              className={`rounded-full border py-2 text-xs font-bold ${
                                isCancelledPlanCompletedWithdrawOnly
                                  ? 'opacity-45 cursor-not-allowed bg-surface-container text-on-surface-variant border-outline-variant'
                                  : txAdjustmentDir === 'Increase'
                                    ? 'bg-secondary text-on-secondary border-secondary cursor-pointer'
                                    : 'bg-white text-on-surface-variant border-outline-variant cursor-pointer'
                              }`}
                            >
                              Tăng số dư (+ Increase)
                            </button>
                            <button
                              type="button"
                              onClick={() => {
                                setTxAdjustmentDir('Decrease');
                                setPendingTxAttempt(null);
                              }}
                              className={`rounded-full border py-2 text-xs font-bold cursor-pointer ${
                                txAdjustmentDir === 'Decrease'
                                  ? 'bg-error text-on-error border-error'
                                  : 'bg-white text-on-surface-variant border-outline-variant'
                              }`}
                            >
                              Giảm số dư (- Decrease)
                            </button>
                          </div>
                        </div>
                      )}

                      <div className="grid sm:grid-cols-2 gap-3">
                        <div>
                          <label className="block text-xs font-bold text-on-surface-variant mb-1">
                            Số tiền dương ({selectedGoal.currencyCode}) *
                          </label>
                          <input
                            type="number"
                            required
                            step="0.01"
                            min="0.01"
                            value={txAmount}
                            onChange={(e) => {
                              setTxAmount(e.target.value);
                              setPendingTxAttempt(null);
                            }}
                            placeholder="Ví dụ: 500000"
                            className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2.5 text-sm font-semibold outline-none focus:border-primary"
                          />
                        </div>
                        <div>
                          <label className="block text-xs font-bold text-on-surface-variant mb-1">
                            {txType === 'Adjustment' ? 'Lý do điều chỉnh (bắt buộc) *' : 'Ghi chú (tùy chọn)'}
                          </label>
                          <input
                            type="text"
                            required={txType === 'Adjustment'}
                            maxLength={500}
                            value={txNote}
                            onChange={(e) => {
                              setTxNote(e.target.value);
                              setPendingTxAttempt(null);
                            }}
                            placeholder={
                              txType === 'Adjustment'
                                ? 'Nhập lý do điều chỉnh số dư...'
                                : 'Lời nhắn gửi vào heo đất...'
                            }
                            className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2.5 text-sm outline-none focus:border-primary"
                          />
                        </div>
                      </div>

                      <button
                        type="submit"
                        disabled={isMutating}
                        className="w-full rounded-full bg-primary py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/95 disabled:opacity-60 cursor-pointer"
                      >
                        {isMutating ? 'Đang xử lý giao dịch...' : 'Ghi nhận vào sổ quỹ'}
                      </button>
                    </form>
                  )}
                </div>

                {/* Ledger Transactions List */}
                <div className="bg-white rounded-3xl p-7 shadow-sm border border-outline-variant/30 space-y-4">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <h4 className="font-headline text-lg font-bold text-primary">
                      Sổ giao dịch ({txTotal})
                    </h4>
                    <select
                      value={txTypeFilter}
                      onChange={(e) => setTxTypeFilter(e.target.value as 'ALL' | PiggyBankTransactionType)}
                      className="rounded-full border border-outline-variant bg-white px-3.5 py-1.5 text-xs font-bold outline-none"
                    >
                      <option value="ALL">Mọi loại giao dịch</option>
                      <option value="Contribution">Đóng góp (Contribution)</option>
                      <option value="Withdrawal">Rút quỹ (Withdrawal)</option>
                      <option value="Adjustment">Điều chỉnh (Adjustment)</option>
                    </select>
                  </div>

                  {transactions.length === 0 ? (
                    <p className="text-xs text-on-surface-variant py-6 text-center border border-dashed border-outline-variant/30 rounded-2xl">
                      Chưa có giao dịch nào trong mục tiêu này.
                    </p>
                  ) : (
                    <div className="space-y-2.5">
                      {transactions.map((tx) => {
                        const isPositive = tx.signedDelta >= 0;
                        return (
                          <div
                            key={tx.id}
                            className="flex flex-wrap items-center justify-between gap-2 rounded-2xl bg-surface-container-low p-3.5 border border-outline-variant/20"
                          >
                            <div className="min-w-0">
                              <div className="flex items-center gap-2">
                                <span className="rounded-full bg-white px-2.5 py-0.5 text-[10px] font-bold text-primary border border-outline-variant/30">
                                  {tx.type}
                                  {tx.adjustmentDirection ? ` • ${tx.adjustmentDirection}` : ''}
                                </span>
                                <span className="text-xs font-bold text-on-surface">
                                  {tx.userDisplayName || 'Thành viên'}
                                </span>
                              </div>
                              {tx.note && (
                                <p className="text-xs text-on-surface-variant mt-1 truncate">"{tx.note}"</p>
                              )}
                              <p className="text-[10px] text-on-surface-variant/75 mt-0.5">
                                {formatUtcDateTime(tx.createdAt)}
                              </p>
                            </div>
                            <span
                              className={`font-headline text-base font-bold shrink-0 ${
                                isPositive ? 'text-secondary' : 'text-error'
                              }`}
                            >
                              {isPositive ? '+' : ''}
                              {formatMoney(tx.signedDelta, selectedGoal.currencyCode)}
                            </span>
                          </div>
                        );
                      })}

                      {txHasNext && (
                        <button
                          type="button"
                          disabled={isLoadingDetail}
                          onClick={() => void loadGoalDetailAndTransactions(selectedGoal.id, txPage + 1, true)}
                          className="w-full rounded-full border border-outline-variant py-2.5 text-xs font-bold text-primary hover:bg-primary-container/20 cursor-pointer"
                        >
                          Xem thêm giao dịch
                        </button>
                      )}
                    </div>
                  )}
                </div>
              </>
            )}
          </section>
        </div>
      )}

      {/* Create / Edit Goal Modal */}
      {isGoalModalOpen && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-4">
          <div className="bg-white rounded-3xl p-6 md:p-8 max-w-md w-full shadow-2xl border border-primary-container">
            <div className="flex justify-between items-center mb-5">
              <h3 className="font-headline text-xl font-bold text-primary">
                {editingGoalId ? 'Chỉnh sửa Mục tiêu Heo Đất' : 'Tạo Mục tiêu Heo Đất Mới'}
              </h3>
              <button
                type="button"
                onClick={() => {
                  setIsGoalModalOpen(false);
                  setModalError(null);
                }}
                className="text-on-surface-variant hover:text-primary p-1 cursor-pointer"
              >
                <X className="w-5 h-5" />
              </button>
            </div>

            <form onSubmit={handleSaveGoal} className="space-y-4">
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Tên mục tiêu *</label>
                <input
                  type="text"
                  required
                  maxLength={200}
                  value={goalName}
                  onChange={(e) => setGoalName(e.target.value)}
                  placeholder="Ví dụ: Quỹ du lịch Đà Lạt"
                  className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2.5 text-sm font-semibold outline-none focus:border-primary"
                />
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Số tiền đích *</label>
                  <input
                    type="number"
                    required
                    step="0.01"
                    min="0.01"
                    value={goalTargetAmount}
                    onChange={(e) => setGoalTargetAmount(e.target.value)}
                    placeholder="20000000"
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none"
                  />
                </div>
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Tiền tệ (3 chữ hoa) *</label>
                  <input
                    type="text"
                    required
                    maxLength={3}
                    disabled={Boolean(editingGoalId && selectedGoal?.isCurrencyLocked)}
                    value={goalCurrency}
                    onChange={(e) => setGoalCurrency(e.target.value.toUpperCase())}
                    placeholder="VND"
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold uppercase outline-none disabled:opacity-50"
                  />
                </div>
              </div>

              {editingGoalId && selectedGoal?.isCurrencyLocked && (
                <p className="text-[11px] font-semibold text-on-surface-variant">
                  Đơn vị tiền tệ đã bị khóa vì mục tiêu đã phát sinh giao dịch trong sổ quỹ.
                </p>
              )}

              {editingGoalId &&
                selectedGoal &&
                goalTargetAmount.trim() !== '' &&
                !Number.isNaN(Number(goalTargetAmount.trim())) &&
                Number(goalTargetAmount.trim()) < selectedGoal.currentAmount &&
                Number(goalTargetAmount.trim()) !== selectedGoal.targetAmount && (
                  <p className="rounded-xl border border-amber-300 bg-amber-50 px-3.5 py-2 text-[11px] font-semibold text-amber-900">
                    Lưu ý: Số tiền đích mới ({formatMoney(Number(goalTargetAmount.trim()), selectedGoal.currencyCode)}) nhỏ hơn số tiền đã tiết kiệm ({formatMoney(selectedGoal.currentAmount, selectedGoal.currencyCode)}).
                  </p>
                )}

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">
                  Ngày đích (YYYY-MM-DD, tùy chọn)
                </label>
                <input
                  type="date"
                  value={goalTargetDate}
                  onChange={(e) => setGoalTargetDate(e.target.value)}
                  className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none"
                />
              </div>

              {modalError && (
                <p className="rounded-xl bg-error-container px-4 py-2 text-xs font-semibold text-on-error-container">
                  {modalError}
                </p>
              )}

              <div className="flex gap-2 pt-2">
                <button
                  type="submit"
                  disabled={isMutating}
                  className="flex-1 rounded-full bg-primary py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/95 disabled:opacity-60 cursor-pointer"
                >
                  {isMutating ? 'Đang lưu...' : editingGoalId ? 'Cập nhật mục tiêu' : 'Tạo mục tiêu'}
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setIsGoalModalOpen(false);
                    setModalError(null);
                  }}
                  className="rounded-full bg-surface-container px-5 py-3 text-xs font-bold text-on-surface-variant cursor-pointer"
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
