import React, { ChangeEvent, useEffect, useState } from 'react';
import {
  Heart,
  MapPin,
  Calendar,
  CheckSquare,
  BookOpen,
  Sparkles,
  Flower,
  Utensils,
  Activity,
  PenTool,
  Save,
  Plus,
  Pencil,
  Trash2,
  Lock,
  Eye,
  Upload,
  Loader2,
  RefreshCw,
  X,
  Wallet,
  PiggyBank as PiggyIcon,
  ExternalLink,
  Flag,
} from 'lucide-react';
import { DatePlanner, Couple } from '../types';
import { datePlansApi, filesApi, piggyBankApi } from '../api/endpoints';
import { realtimeClient } from '../api/realtimeClient';
import {
  DATE_PLAN_STATUS_LABELS,
  formatApiErrorMessage,
  formatMoney,
  getAllowedDatePlanTransitions,
  isAbortError,
} from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import {
  ApiRequestError,
  DatePlanActivityResponse,
  DatePlanDetailResponse,
  DatePlanDiaryNoteResponse,
  DatePlanStatus,
  DatePlanSummaryResponse,
  DiaryVisibility,
} from '../api/types';
import {
  DEFAULT_TIMEZONE,
  extractTimeInputFromUtc,
  formatDateOnlyDisplay,
  formatTimeShort,
  formatUtcDateTime,
  getLocalDateOnlyToday,
  localDateAndTimeToUtcIso,
  normalizeTimeToHHmmss,
} from '../utils/dateTime';
import AuthImage from './AuthImage';

const DATE_PLAN_PAGE_SIZE = 20;
const FALLBACK_ACTIVITY_ACTIVE_WINDOW_MS = 2 * 60 * 60 * 1000;

export interface TimelineActivityTiming {
  id: string;
  startTime: string;
  endTime?: string | null;
}

function toIsoDateOnly(rawDate?: string | null): string | null {
  const trimmed = rawDate?.trim();
  if (!trimmed) return null;
  if (/^\d{4}-\d{2}-\d{2}$/.test(trimmed)) return trimmed;
  const ddmmyyyy = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(trimmed);
  if (ddmmyyyy) return `${ddmmyyyy[3]}-${ddmmyyyy[2]}-${ddmmyyyy[1]}`;
  return null;
}

export function getActiveActivityId(
  activities: TimelineActivityTiming[],
  rawDate: string | null | undefined,
  timeZoneId: string | null | undefined,
  planStatus?: string | null,
  nowMs: number = Date.now(),
): string | null {
  if (planStatus && planStatus !== 'Planned') return null;
  const isoDate = toIsoDateOnly(rawDate);
  if (!isoDate || activities.length === 0) return null;

  const zone = timeZoneId?.trim() || DEFAULT_TIMEZONE;

  const windows = activities.map((act) => {
    const startIso = localDateAndTimeToUtcIso(isoDate, act.startTime, zone);
    const endIso = act.endTime ? localDateAndTimeToUtcIso(isoDate, act.endTime, zone) : null;
    return {
      id: act.id,
      startMs: startIso ? Date.parse(startIso) : Number.NaN,
      endMs: endIso ? Date.parse(endIso) : Number.NaN,
    };
  });

  for (let i = 0; i < windows.length; i += 1) {
    const current = windows[i];
    if (!Number.isFinite(current.startMs)) continue;

    if (Number.isFinite(current.endMs)) {
      if (nowMs >= current.startMs && nowMs <= current.endMs) {
        return current.id;
      }
      continue;
    }

    const nextStartMs = i + 1 < windows.length ? windows[i + 1].startMs : Number.NaN;
    const upperBound =
      Number.isFinite(nextStartMs) && nextStartMs > current.startMs
        ? Math.min(nextStartMs, current.startMs + FALLBACK_ACTIVITY_ACTIVE_WINDOW_MS)
        : current.startMs + FALLBACK_ACTIVITY_ACTIVE_WINDOW_MS;
    if (nowMs >= current.startMs && nowMs < upperBound) {
      return current.id;
    }
  }

  return null;
}

function renderActivityIcon(
  title: string,
  description?: string | null,
  locationName?: string | null,
  iconHint?: string | null,
) {
  const hint = iconHint?.trim().toLowerCase();
  if (hint === 'utensils' || hint === 'dining' || hint === 'food') {
    return <Utensils className="w-5 h-5 text-primary fill-primary/15" />;
  }
  if (hint === 'flower' || hint === 'nature' || hint === 'walk') {
    return <Flower className="w-5 h-5 text-primary" />;
  }
  if (hint === 'sparkles' || hint === 'special') {
    return <Sparkles className="w-5 h-5 text-primary" />;
  }

  const text = `${title} ${description ?? ''} ${locationName ?? ''}`.toLowerCase();
  if (
    /(ăn|bữa|trưa|tối|sáng|nhà hàng|quán|cafe|cà phê|trà|lẩu|nướng|dinner|lunch|breakfast|brunch|eat|food|restaurant|coffee)/.test(
      text,
    )
  ) {
    return <Utensils className="w-5 h-5 text-primary fill-primary/15" />;
  }
  if (
    /(hoa|dạo|công viên|hồ|biển|ngắm|hoàng hôn|vườn|flower|walk|park|garden|sunset)/.test(text)
  ) {
    return <Flower className="w-5 h-5 text-primary" />;
  }
  return <Sparkles className="w-5 h-5 text-primary" />;
}

function mergeUniquePlansById(
  existing: DatePlanSummaryResponse[],
  incoming: DatePlanSummaryResponse[],
): DatePlanSummaryResponse[] {
  const seen = new Set(existing.map((p) => p.id));
  const merged = [...existing];
  for (const item of incoming) {
    if (!seen.has(item.id)) {
      seen.add(item.id);
      merged.push(item);
    }
  }
  return merged;
}

interface DatePlannerScreenProps {
  couple: Couple;
  isDemoMode: boolean;
  isReadOnlyHistory: boolean;
  selectedCoupleId: string | null;
  currentUserId: string | null;
  contextGeneration: number;
  initialSelectedPlanId?: string | null;
  onConsumeFocusedPlan?: () => void;
  onPlansChanged?: () => void;
  onOpenPiggyGoal?: (goalId: string) => void;
  onReportDiaryNote?: (noteId: string, planTitle: string) => void;
  // Demo mode props
  plannerData: DatePlanner | null;
  setPlannerData: React.Dispatch<React.SetStateAction<DatePlanner | null>>;
}

export default function DatePlannerScreen({
  couple,
  isDemoMode,
  isReadOnlyHistory,
  selectedCoupleId,
  currentUserId,
  contextGeneration,
  initialSelectedPlanId,
  onConsumeFocusedPlan,
  onPlansChanged,
  onOpenPiggyGoal,
  onReportDiaryNote,
  plannerData,
  setPlannerData,
}: DatePlannerScreenProps) {
  // Server state (authenticated mode)
  const [plans, setPlans] = useState<DatePlanSummaryResponse[]>([]);
  const [plansPage, setPlansPage] = useState(1);
  const [plansHasNext, setPlansHasNext] = useState(false);
  const [plansTotal, setPlansTotal] = useState(0);
  const [isLoadingMorePlans, setIsLoadingMorePlans] = useState(false);
  const [selectedPlanId, setSelectedPlanId] = useState<string | null>(null);
  const [selectedPlan, setSelectedPlan] = useState<DatePlanDetailResponse | null>(null);
  const [statusFilter, setStatusFilter] = useState<'ALL' | DatePlanStatus>('ALL');
  const [includeArchived, setIncludeArchived] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  const [isLoadingList, setIsLoadingList] = useState(false);
  const [isLoadingDetail, setIsLoadingDetail] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [modalError, setModalError] = useState<string | null>(null);

  // Plan Create / Edit Modal
  const [isPlanModalOpen, setIsPlanModalOpen] = useState(false);
  const [editingPlanId, setEditingPlanId] = useState<string | null>(null);
  const [planTitle, setPlanTitle] = useState('');
  const [planDescription, setPlanDescription] = useState('');
  const [planDate, setPlanDate] = useState(getLocalDateOnlyToday());
  const [planTime, setPlanTime] = useState('18:30');
  const [planLocations, setPlanLocations] = useState<string[]>(['']);
  const [planBudget, setPlanBudget] = useState('');
  const [planCurrency, setPlanCurrency] = useState('VND');
  const [planStatusOnCreate, setPlanStatusOnCreate] = useState<'Draft' | 'Planned'>('Planned');
  const [planCoverFileId, setPlanCoverFileId] = useState<string | null>(null);
  const [planCoverPreviewUrl, setPlanCoverPreviewUrl] = useState<string | null>(null);
  const [isUploadingCover, setIsUploadingCover] = useState(false);
  const [linkedGoalLockInfo, setLinkedGoalLockInfo] = useState<{
    isCurrencyLocked: boolean;
    transactionCount: number;
    currentAmount: number;
    currencyCode: string;
  } | null>(null);

  // Activity Form
  const [showActivityForm, setShowActivityForm] = useState(false);
  const [editingActivityId, setEditingActivityId] = useState<string | null>(null);
  const [actTitle, setActTitle] = useState('');
  const [actStartTime, setActStartTime] = useState('18:00');
  const [actEndTime, setActEndTime] = useState('19:30');
  const [actDescription, setActDescription] = useState('');
  const [actLocation, setActLocation] = useState('');

  // Checklist Form
  const [newChecklistTitle, setNewChecklistTitle] = useState('');
  const [editingChecklistId, setEditingChecklistId] = useState<string | null>(null);
  const [editingChecklistTitle, setEditingChecklistTitle] = useState('');

  // Diary Form (shared with Demo + Server)
  const [diaryMood, setDiaryMood] = useState('💖');
  const [diaryText, setDiaryText] = useState('');
  const [diaryVisibility, setDiaryVisibility] = useState<DiaryVisibility>('CoupleOnly');
  const [editingDiaryId, setEditingDiaryId] = useState<string | null>(null);

  const canQueryServer = !isDemoMode && (couple.isConnected || isReadOnlyHistory);
  const canWriteCouple = isDemoMode || (couple.isConnected && !isReadOnlyHistory);
  const contextKey = `plan-${contextGeneration}-${selectedCoupleId ?? 'active'}`;

  const prevSearchRef = React.useRef(searchQuery);
  const lastLoadedFilterSigRef = React.useRef<string | null>(null);
  const onConsumeFocusedPlanRef = React.useRef(onConsumeFocusedPlan);
  onConsumeFocusedPlanRef.current = onConsumeFocusedPlan;
  const selectedPlanIdRef = React.useRef(selectedPlanId);
  selectedPlanIdRef.current = selectedPlanId;
  const plansPageRef = React.useRef(plansPage);
  plansPageRef.current = plansPage;
  const editingPlanIdRef = React.useRef(editingPlanId);
  editingPlanIdRef.current = editingPlanId;
  const detailLoadSeqRef = React.useRef(0);
  const detailAbortRef = React.useRef<AbortController | null>(null);

  useEffect(() => {
    return () => {
      detailAbortRef.current?.abort();
      detailLoadSeqRef.current += 1;
    };
  }, []);

  useEffect(() => {
    detailAbortRef.current?.abort();
    detailLoadSeqRef.current += 1;
    setPlans([]);
    setPlansPage(1);
    setPlansHasNext(false);
    setPlansTotal(0);
    setSelectedPlanId(null);
    setSelectedPlan(null);
    setIsLoadingDetail(false);
    setError(null);
    setModalError(null);
    setIsPlanModalOpen(false);
    setEditingPlanId(null);
    setLinkedGoalLockInfo(null);
    setShowActivityForm(false);
    setEditingActivityId(null);
    setEditingChecklistId(null);
    setEditingDiaryId(null);
    setDiaryText('');
    prevSearchRef.current = '';
    lastLoadedFilterSigRef.current = null;
  }, [contextGeneration, selectedCoupleId]);

  const loadPlanDetail = async (planId: string) => {
    detailAbortRef.current?.abort();
    const controller = new AbortController();
    detailAbortRef.current = controller;
    const seq = ++detailLoadSeqRef.current;
    const gen = sessionManager.getGeneration();
    setIsLoadingDetail(true);
    setError(null);
    try {
      const detail = await datePlansApi.getById(planId, controller.signal);
      if (
        controller.signal.aborted ||
        seq !== detailLoadSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return null;
      }
      setSelectedPlan(detail);
      setSelectedPlanId(detail.id);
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
        setSelectedPlan(null);
        setSelectedPlanId(null);
      }
      setError(formatApiErrorMessage(err, 'Không thể tải chi tiết kế hoạch hẹn hò.'));
      return null;
    } finally {
      if (seq === detailLoadSeqRef.current && gen === sessionManager.getGeneration()) {
        setIsLoadingDetail(false);
      }
    }
  };

  const loadPlans = async (
    preferPlanId?: string,
    pageCountToLoad = 1,
    appendPage = false,
    consumeFocusId?: string | null,
    isCancelled: () => boolean = () => false,
  ) => {
    if (!canQueryServer) return;
    const gen = sessionManager.getGeneration();
    if (appendPage) {
      setIsLoadingMorePlans(true);
    } else {
      detailAbortRef.current?.abort();
      detailLoadSeqRef.current += 1;
      setIsLoadingDetail(false);
      setIsLoadingList(true);
    }
    setError(null);
    try {
      const listParams = {
        pageSize: DATE_PLAN_PAGE_SIZE,
        status: statusFilter === 'ALL' ? undefined : statusFilter,
        includeArchived: statusFilter === 'Archived' ? true : includeArchived,
        search: searchQuery.trim() || undefined,
        coupleId: selectedCoupleId ?? undefined,
        sortBy: 'plannedAt' as const,
        sortDirection: 'desc' as const,
      };

      if (appendPage) {
        const result = await datePlansApi.list({
          ...listParams,
          pageNumber: pageCountToLoad,
        });
        if (isCancelled() || gen !== sessionManager.getGeneration()) return;
        setPlans((prev) => mergeUniquePlansById(prev, result.items));
        setPlansPage(result.pageNumber);
        setPlansHasNext(result.hasNextPage);
        setPlansTotal(result.totalItems);
        return;
      }

      const pages = Array.from({ length: Math.max(1, pageCountToLoad) }, (_, idx) => idx + 1);
      const results = await Promise.all(
        pages.map((p) => datePlansApi.list({ ...listParams, pageNumber: p })),
      );
      if (isCancelled() || gen !== sessionManager.getGeneration()) return;

      let combined: DatePlanSummaryResponse[] = [];
      for (const r of results) {
        combined = mergeUniquePlansById(combined, r.items);
      }
      const lastResult = results[results.length - 1];
      setPlans(combined);
      setPlansPage(lastResult?.pageNumber ?? 1);
      setPlansHasNext(lastResult?.hasNextPage ?? false);
      setPlansTotal(lastResult?.totalItems ?? combined.length);

      const explicitTargetId = preferPlanId ?? consumeFocusId ?? undefined;
      if (explicitTargetId) {
        await loadPlanDetail(explicitTargetId);
        if (!isCancelled() && gen === sessionManager.getGeneration() && consumeFocusId) {
          onConsumeFocusedPlanRef.current?.();
        }
        return;
      }

      if (combined.length === 0) {
        detailAbortRef.current?.abort();
        detailLoadSeqRef.current += 1;
        setIsLoadingDetail(false);
        setSelectedPlanId(null);
        setSelectedPlan(null);
        return;
      }

      const targetId =
        selectedPlanIdRef.current && combined.some((p) => p.id === selectedPlanIdRef.current)
          ? selectedPlanIdRef.current
          : combined[0].id;

      await loadPlanDetail(targetId);
    } catch (err) {
      if (isCancelled() || isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải danh sách kế hoạch hẹn hò.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsLoadingList(false);
        setIsLoadingMorePlans(false);
      }
    }
  };

  const latestLoadPlansRef = React.useRef(loadPlans);
  latestLoadPlansRef.current = loadPlans;

  useEffect(() => {
    if (!canQueryServer) return;

    const filterSig = `${canQueryServer}|${statusFilter}|${includeArchived}|${searchQuery}|${selectedCoupleId ?? ''}|${contextGeneration}`;
    if (!initialSelectedPlanId && lastLoadedFilterSigRef.current === filterSig) {
      return;
    }

    const isSearchTyping = prevSearchRef.current !== searchQuery;
    prevSearchRef.current = searchQuery;
    lastLoadedFilterSigRef.current = filterSig;

    let cancelled = false;
    let completed = false;
    const focusTarget = initialSelectedPlanId ?? null;

    const execute = async () => {
      await latestLoadPlansRef.current(focusTarget ?? undefined, 1, false, focusTarget, () => cancelled);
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
    selectedCoupleId,
    contextGeneration,
    initialSelectedPlanId,
  ]);

  useEffect(() => {
    if (!canQueryServer) return;
    return realtimeClient.subscribe((event) => {
      if (event.eventType === 'DatePlanChanged' || event.eventType === 'PiggyBankChanged') {
        void latestLoadPlansRef.current(selectedPlanIdRef.current ?? undefined, plansPageRef.current, false);
      }
    });
  }, [canQueryServer]);

  const openCreatePlanModal = () => {
    setEditingPlanId(null);
    setPlanTitle('');
    setPlanDescription('');
    setPlanDate(getLocalDateOnlyToday());
    setPlanTime('18:30');
    setPlanLocations(['']);
    setPlanBudget('');
    setPlanCurrency('VND');
    setPlanStatusOnCreate('Planned');
    setPlanCoverFileId(null);
    setPlanCoverPreviewUrl(null);
    setLinkedGoalLockInfo(null);
    setModalError(null);
    setIsPlanModalOpen(true);
  };

  const openEditPlanModal = (plan: DatePlanDetailResponse) => {
    setEditingPlanId(plan.id);
    setPlanTitle(plan.title);
    setPlanDescription(plan.description ?? '');
    setPlanDate(plan.plannedLocalDate);
    setPlanTime(extractTimeInputFromUtc(plan.plannedAt, plan.timeZoneId || DEFAULT_TIMEZONE));
    const existingLocations =
      plan.locations && plan.locations.length > 0
        ? plan.locations
        : plan.locationName
          ? [plan.locationName]
          : [''];
    setPlanLocations(existingLocations);
    setPlanBudget(plan.budgetAmount !== null && plan.budgetAmount !== undefined ? String(plan.budgetAmount) : '');
    setPlanCurrency(plan.currencyCode ?? 'VND');
    setPlanCoverFileId(plan.coverFileId ?? null);
    setPlanCoverPreviewUrl(plan.coverUrl ?? null);
    setModalError(null);

    if (plan.linkedPiggyGoal) {
      const initialLock = {
        isCurrencyLocked: plan.linkedPiggyGoal.currentAmount > 0,
        transactionCount: plan.linkedPiggyGoal.currentAmount > 0 ? 1 : 0,
        currentAmount: plan.linkedPiggyGoal.currentAmount,
        currencyCode: plan.linkedPiggyGoal.currencyCode,
      };
      setLinkedGoalLockInfo(initialLock);
      const gen = sessionManager.getGeneration();
      const targetPlanId = plan.id;
      void piggyBankApi
        .getGoalById(plan.linkedPiggyGoal.goalId)
        .then((goalDetail) => {
          if (gen !== sessionManager.getGeneration() || editingPlanIdRef.current !== targetPlanId) return;
          setLinkedGoalLockInfo({
            isCurrencyLocked: goalDetail.isCurrencyLocked,
            transactionCount: goalDetail.transactionCount,
            currentAmount: goalDetail.currentAmount,
            currencyCode: goalDetail.currencyCode,
          });
          if (goalDetail.isCurrencyLocked) {
            setPlanCurrency(goalDetail.currencyCode);
          }
        })
        .catch(() => {
          // Keep initial fallback lock info if lookup fails transiently
        });
    } else {
      setLinkedGoalLockInfo(null);
    }

    setIsPlanModalOpen(true);
  };

  const handlePlanLocationChange = (index: number, value: string) => {
    setPlanLocations((prev) => prev.map((item, idx) => (idx === index ? value : item)));
  };

  const handleAddPlanLocation = () => {
    setPlanLocations((prev) => (prev.length >= 30 ? prev : [...prev, '']));
  };

  const handleRemovePlanLocation = (index: number) => {
    setPlanLocations((prev) => {
      if (prev.length <= 1) return [''];
      return prev.filter((_, idx) => idx !== index);
    });
  };

  const handleCoverUpload = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file || isDemoMode) return;
    const gen = sessionManager.getGeneration();
    setIsUploadingCover(true);
    setModalError(null);
    try {
      const uploaded = await filesApi.upload(file, 'DatePlanCover');
      if (gen !== sessionManager.getGeneration()) return;
      setPlanCoverFileId(uploaded.id);
      setPlanCoverPreviewUrl(`/api/files/${uploaded.id}/content`);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setModalError(formatApiErrorMessage(err, 'Không thể tải ảnh bìa Date Plan.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsUploadingCover(false);
      }
    }
  };

  const handleSavePlan = async (e: React.FormEvent) => {
    e.preventDefault();
    const cleanTitle = planTitle.trim();
    if (!cleanTitle) {
      setModalError('Vui lòng nhập tiêu đề kế hoạch.');
      return;
    }

    const targetTimeZone = editingPlanId ? selectedPlan?.timeZoneId || DEFAULT_TIMEZONE : DEFAULT_TIMEZONE;
    const plannedAtUtc = localDateAndTimeToUtcIso(planDate, planTime, targetTimeZone);
    if (!plannedAtUtc) {
      setModalError('Ngày giờ hẹn hò không hợp lệ.');
      return;
    }

    const hasBudgetInput = planBudget.trim() !== '';
    let budgetAmount: number | null = null;
    let currencyCode: string | null = null;
    if (hasBudgetInput) {
      budgetAmount = Number(planBudget.trim());
      currencyCode =
        editingPlanId && linkedGoalLockInfo?.isCurrencyLocked
          ? linkedGoalLockInfo.currencyCode
          : planCurrency.trim().toUpperCase();
      if (Number.isNaN(budgetAmount) || budgetAmount <= 0) {
        setModalError('Ngân sách dự kiến phải lớn hơn 0.');
        return;
      }
      if (!/^[A-Z]{3}$/.test(currencyCode)) {
        setModalError('Mã tiền tệ phải gồm đúng 3 chữ cái viết hoa (ví dụ: VND, USD).');
        return;
      }
    } else if (
      editingPlanId &&
      linkedGoalLockInfo &&
      (linkedGoalLockInfo.isCurrencyLocked || linkedGoalLockInfo.currentAmount > 0)
    ) {
      setModalError(
        '[PIGGY_GOAL_HAS_TRANSACTIONS] Không thể xóa ngân sách vì Heo Đất liên kết đã có giao dịch hoặc số dư tiết kiệm.',
      );
      return;
    }

    const normalizedLocations = planLocations.map((loc) => loc.trim()).filter(Boolean);
    const primaryLocation = normalizedLocations[0] ?? null;

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setModalError(null);
    setError(null);
    try {
      const saved = editingPlanId
        ? await datePlansApi.update(editingPlanId, {
            title: cleanTitle,
            description: planDescription.trim() || null,
            plannedAt: plannedAtUtc,
            locationName: primaryLocation,
            locations: normalizedLocations,
            budgetAmount,
            currencyCode,
            coverFileId: planCoverFileId,
          })
        : await datePlansApi.create({
            title: cleanTitle,
            description: planDescription.trim() || null,
            plannedAt: plannedAtUtc,
            locationName: primaryLocation,
            locations: normalizedLocations,
            budgetAmount,
            currencyCode,
            coverFileId: planCoverFileId,
            status: planStatusOnCreate,
          });

      if (gen !== sessionManager.getGeneration()) return;
      setIsPlanModalOpen(false);
      setEditingPlanId(null);
      setLinkedGoalLockInfo(null);
      await loadPlans(saved.id, plansPageRef.current, false);
      onPlansChanged?.();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setModalError(formatApiErrorMessage(err, 'Không thể lưu kế hoạch hẹn hò.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleTransitionStatus = async (targetStatus: DatePlanStatus) => {
    if (!selectedPlan || !canWriteCouple) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      const updated = await datePlansApi.transitionStatus(selectedPlan.id, targetStatus);
      if (gen !== sessionManager.getGeneration()) return;
      setSelectedPlan(updated);
      await loadPlans(updated.id, plansPageRef.current, false);
      onPlansChanged?.();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể chuyển trạng thái kế hoạch.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  // Activity Handlers
  const openCreateActivity = () => {
    setEditingActivityId(null);
    setActTitle('');
    setActStartTime('18:00');
    setActEndTime('19:30');
    setActDescription('');
    setActLocation('');
    setShowActivityForm(true);
  };

  const openEditActivity = (act: DatePlanActivityResponse) => {
    setEditingActivityId(act.id);
    setActTitle(act.title);
    setActStartTime(formatTimeShort(act.startTime));
    setActEndTime(act.endTime ? formatTimeShort(act.endTime) : '');
    setActDescription(act.description ?? '');
    setActLocation(act.locationName ?? '');
    setShowActivityForm(true);
  };

  const handleSaveActivity = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedPlan || !actTitle.trim()) return;
    const startTime = normalizeTimeToHHmmss(actStartTime);
    const endTime = actEndTime.trim() ? normalizeTimeToHHmmss(actEndTime) : null;

    if (!startTime) {
      setError('Giờ bắt đầu hoạt động không hợp lệ (HH:mm).');
      return;
    }
    if (actEndTime.trim() && !endTime) {
      setError('Giờ kết thúc hoạt động không hợp lệ (HH:mm).');
      return;
    }
    if (endTime && endTime < startTime) {
      setError('Giờ kết thúc không được trước giờ bắt đầu (không hỗ trợ qua ngày).');
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      const payload = {
        title: actTitle.trim(),
        startTime,
        endTime,
        description: actDescription.trim() || null,
        locationName: actLocation.trim() || null,
      };
      if (editingActivityId) {
        await datePlansApi.updateActivity(selectedPlan.id, editingActivityId, payload);
      } else {
        await datePlansApi.addActivity(selectedPlan.id, payload);
      }
      if (gen !== sessionManager.getGeneration()) return;
      setShowActivityForm(false);
      setEditingActivityId(null);
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể lưu hoạt động lịch trình.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleDeleteActivity = async (activityId: string) => {
    if (!selectedPlan) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await datePlansApi.deleteActivity(selectedPlan.id, activityId);
      if (gen !== sessionManager.getGeneration()) return;
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể xóa hoạt động.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  // Checklist Handlers
  const handleAddChecklistItem = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedPlan || !newChecklistTitle.trim()) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await datePlansApi.addChecklistItem(selectedPlan.id, { title: newChecklistTitle.trim() });
      if (gen !== sessionManager.getGeneration()) return;
      setNewChecklistTitle('');
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể thêm mục chuẩn bị.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleUpdateChecklistItem = async (itemId: string) => {
    if (!selectedPlan || !editingChecklistTitle.trim()) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await datePlansApi.updateChecklistItem(selectedPlan.id, itemId, {
        title: editingChecklistTitle.trim(),
      });
      if (gen !== sessionManager.getGeneration()) return;
      setEditingChecklistId(null);
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể cập nhật mục chuẩn bị.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleDeleteChecklistItem = async (itemId: string) => {
    if (!selectedPlan) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await datePlansApi.deleteChecklistItem(selectedPlan.id, itemId);
      if (gen !== sessionManager.getGeneration()) return;
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể xóa mục chuẩn bị.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleToggleServerChecklist = async (itemId: string, currentCompleted: boolean) => {
    if (!selectedPlan) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      const updatedItem = await datePlansApi.completeChecklistItem(
        selectedPlan.id,
        itemId,
        !currentCompleted,
      );
      if (gen !== sessionManager.getGeneration()) return;
      // Use server-calculated progressPercent!
      setSelectedPlan((prev) =>
        prev
          ? {
              ...prev,
              progressPercent: updatedItem.progressPercent,
              checklistItems: prev.checklistItems.map((c) => (c.id === updatedItem.id ? updatedItem : c)),
            }
          : prev,
      );
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể cập nhật tiến độ chuẩn bị.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  // Diary Handlers (Server)
  const handleSaveServerDiary = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedPlan || !diaryText.trim()) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      if (editingDiaryId) {
        await datePlansApi.updateDiaryNote(selectedPlan.id, editingDiaryId, {
          content: diaryText.trim(),
          mood: diaryMood,
          visibility: diaryVisibility,
        });
      } else {
        await datePlansApi.createDiaryNote(selectedPlan.id, {
          content: diaryText.trim(),
          mood: diaryMood,
          visibility: diaryVisibility,
        });
      }
      if (gen !== sessionManager.getGeneration()) return;
      setDiaryText('');
      setEditingDiaryId(null);
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể lưu nhật ký buổi hẹn.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleEditDiaryClick = (note: DatePlanDiaryNoteResponse) => {
    setEditingDiaryId(note.id);
    setDiaryMood(note.mood || '💖');
    setDiaryText(note.content);
    setDiaryVisibility(note.visibility === 'Private' ? 'Private' : 'CoupleOnly');
  };

  const handleDeleteDiaryNote = async (noteId: string) => {
    if (!selectedPlan) return;
    if (!window.confirm('Xóa ghi chú nhật ký này?')) return;
    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await datePlansApi.deleteDiaryNote(selectedPlan.id, noteId);
      if (gen !== sessionManager.getGeneration()) return;
      if (editingDiaryId === noteId) {
        setEditingDiaryId(null);
        setDiaryText('');
      }
      await loadPlanDetail(selectedPlan.id);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể xóa nhật ký.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  // DEMO MODE RENDERING (preserves original Demo interactions & JSX checkbox fix)
  if (isDemoMode) {
    if (!plannerData) {
      return (
        <div className="flex-grow">
          <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
            <div>
              <h2 className="font-headline text-3xl font-bold text-primary">Kế Hoạch Hẹn Hò</h2>
              <p className="font-body text-sm text-on-surface-variant font-medium">
                Cùng nhau chuẩn bị cho những ngày hẹn hò trọn vẹn và đong đầy yêu thương
              </p>
            </div>
          </header>

          <div className="max-w-7xl mx-auto space-y-10 pb-24">
            <section className="mt-4">
              <div className="relative overflow-hidden rounded-3xl bg-white shadow-md p-10 md:p-14 flex flex-col items-center justify-center text-center border border-primary-container/20">
                <div className="p-4 bg-primary-container rounded-full text-primary mb-4 shadow-sm">
                  <Calendar className="w-10 h-10 text-primary" />
                </div>
                <h3 className="font-headline text-2xl font-bold text-primary mb-2">Chưa có kế hoạch hẹn hò</h3>
                <p className="font-body text-sm md:text-base text-on-surface-variant font-medium max-w-lg leading-relaxed mb-6">
                  Hai bạn chưa có kế hoạch hẹn hò nào. Hãy cùng tạo một buổi hẹn thật đáng mong chờ nhé!
                </p>
                <button
                  type="button"
                  onClick={() =>
                    setPlannerData({
                      title: 'Dạo phố & Ăn tối lãng mạn',
                      date: formatDateOnlyDisplay(getLocalDateOnlyToday()),
                      progress: 0,
                      itinerary: [
                        {
                          id: 'demo-act-1',
                          time: '18:30',
                          title: 'Gặp nhau bên hồ',
                          description: 'Cùng đi dạo và chụp vài tấm ảnh kỷ niệm.',
                          icon: 'flower',
                          location: 'Hồ Tây',
                        },
                      ],
                      checklist: [
                        { id: 'demo-chk-1', text: 'Mang theo máy ảnh phim', completed: false },
                        { id: 'demo-chk-2', text: 'Đặt bàn trước 18:00', completed: false },
                      ],
                    })
                  }
                  className="inline-flex items-center gap-2 rounded-full bg-primary px-6 py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/90 cursor-pointer"
                >
                  <Plus className="w-4 h-4" /> Tạo kế hoạch hẹn hò mẫu (Demo)
                </button>
                <div className="absolute -right-12 -top-12 w-48 h-48 bg-primary-container/20 rounded-full blur-3xl pointer-events-none" />
              </div>
            </section>
          </div>
        </div>
      );
    }

    const totalItems = plannerData.checklist.length;
    const completedItems = plannerData.checklist.filter((item) => item.completed).length;
    const calculatedProgress = totalItems > 0 ? Math.round((completedItems / totalItems) * 100) : 0;

    const handleDemoToggleChecklist = (id: string) => {
      const updatedChecklist = plannerData.checklist.map((item) =>
        item.id === id ? { ...item, completed: !item.completed } : item,
      );
      const newCompleted = updatedChecklist.filter((item) => item.completed).length;
      const newProgress = totalItems > 0 ? Math.round((newCompleted / totalItems) * 100) : 0;
      setPlannerData({ ...plannerData, checklist: updatedChecklist, progress: newProgress });
    };

    const handleDemoSaveDiary = (e: React.FormEvent) => {
      e.preventDefault();
      if (!diaryText.trim()) return;
      setPlannerData({
        ...plannerData,
        diaryNotes: {
          mood: diaryMood,
          text: diaryText.trim(),
          date: new Date().toLocaleDateString('vi-VN'),
        },
      });
    };

    return (
      <div className="flex-grow">
        <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
          <div>
            <h2 className="font-headline text-3xl font-bold text-primary">Kế Hoạch Hẹn Hò</h2>
            <p className="font-body text-sm text-on-surface-variant font-medium">
              Cùng nhau chuẩn bị cho những ngày hẹn hò trọn vẹn và đong đầy yêu thương
            </p>
          </div>
        </header>

        <div className="max-w-7xl mx-auto space-y-12 pb-24">
          <section className="mt-4">
            <div className="relative overflow-hidden rounded-3xl bg-white shadow-md p-8 flex flex-col md:flex-row gap-8 items-center border border-primary-container/20">
              <div className="flex-1 z-10">
                <span className="inline-block px-4 py-1.5 rounded-full bg-primary-container text-on-primary-container font-body text-[10px] font-bold tracking-widest mb-4">
                  NEXT ADVENTURE
                </span>
                <h3 className="font-headline text-3xl font-bold text-primary mb-3">{plannerData.title}</h3>
                {plannerData.date && (
                  <p className="text-on-surface-variant font-body text-sm font-semibold flex items-center gap-2">
                    <Calendar className="w-5 h-5 text-primary" />
                    {plannerData.date}
                  </p>
                )}
              </div>
              <div className="absolute -right-12 -top-12 w-48 h-48 bg-primary-container/20 rounded-full blur-3xl pointer-events-none" />
            </div>
          </section>

          <div className="grid grid-cols-1 lg:grid-cols-3 gap-8">
            <section className="lg:col-span-2 space-y-6">
              <h4 className="font-headline text-xl font-bold text-primary flex items-center gap-2">
                <Activity className="w-5 h-5 text-primary" /> Lịch trình buổi hẹn
              </h4>
              <div className="relative space-y-8 before:absolute before:left-6 before:top-2 before:bottom-2 before:w-0.5 before:bg-primary-container">
                {(() => {
                  const activeDemoActivityId = getActiveActivityId(
                    plannerData.itinerary.map((item) => ({
                      id: item.id,
                      startTime: item.time,
                      endTime: item.endTime,
                    })),
                    plannerData.plannedLocalDate ?? plannerData.date,
                    plannerData.timeZoneId,
                    plannerData.status ?? 'Planned',
                  );
                  return plannerData.itinerary.map((activity) => {
                    const isActivityActive = activity.id === activeDemoActivityId;
                    return (
                      <div key={activity.id} className="relative pl-16 group select-none">
                        <div
                          className={`absolute left-3 top-2.5 w-6 h-6 rounded-full border-4 z-10 ${
                            isActivityActive
                              ? 'bg-primary border-primary ring-4 ring-primary-container'
                              : 'bg-white border-primary-container'
                          }`}
                        />
                        <div
                          className={`p-6 rounded-2xl shadow-sm border ${
                            isActivityActive
                              ? 'bg-primary-container text-on-primary-container border-2 border-primary/20'
                              : 'bg-white text-on-surface border-outline-variant/30'
                          }`}
                        >
                          <div className="flex justify-between items-start gap-2 mb-1">
                            <div>
                              <p
                                className={`font-body text-xs font-bold ${
                                  isActivityActive ? 'text-primary' : 'text-primary/70'
                                }`}
                              >
                                {activity.time}
                                {activity.endTime ? ` – ${activity.endTime}` : ''}
                              </p>
                              <h5 className="font-headline text-lg font-bold mt-0.5">{activity.title}</h5>
                            </div>
                            {renderActivityIcon(
                              activity.title,
                              activity.description,
                              activity.location,
                              activity.icon,
                            )}
                          </div>
                          <p
                            className={`font-body text-sm ${
                              isActivityActive ? 'italic text-on-primary-container/90' : 'text-on-surface-variant'
                            }`}
                          >
                            {activity.description}
                          </p>
                        </div>
                      </div>
                    );
                  });
                })()}
              </div>
            </section>

            <aside className="space-y-6">
              <div className="bg-white p-6 rounded-3xl shadow-sm border border-outline-variant/30">
                <h4 className="font-headline text-lg font-bold text-primary mb-4 flex items-center gap-2">
                  <CheckSquare className="w-5 h-5 text-primary" /> Chuẩn bị chu đáo
                </h4>
                <div className="space-y-3.5">
                  {plannerData.checklist.map((item) => (
                    <label key={item.id} className="flex items-center gap-3 cursor-pointer group select-none">
                      <input
                        type="checkbox"
                        checked={item.completed}
                        onChange={() => handleDemoToggleChecklist(item.id)}
                        className="w-5 h-5 rounded-full border-outline text-primary focus:ring-primary cursor-pointer"
                      />
                      <span
                        className={`font-body text-sm font-semibold ${
                          item.completed ? 'line-through text-on-surface-variant/50' : 'text-on-surface'
                        }`}
                      >
                        {item.text}
                      </span>
                    </label>
                  ))}
                </div>
              </div>

              <div className="bg-secondary-container/50 p-6 rounded-3xl border border-secondary/10 select-none">
                <div className="flex justify-between items-center mb-3">
                  <span className="font-body text-xs font-bold text-on-secondary-container">Tiến độ chuẩn bị</span>
                  <span className="font-body text-xs font-bold text-on-secondary-container">{calculatedProgress}%</span>
                </div>
                <div className="h-3 w-full bg-white/50 rounded-full relative">
                  <div
                    className="absolute left-0 top-0 h-full bg-primary rounded-full transition-all duration-750"
                    style={{ width: `${calculatedProgress}%` }}
                  />
                </div>
              </div>
            </aside>
          </div>

          <section className="mt-12">
            <div className="bg-white p-8 rounded-3xl shadow-sm border border-outline-variant/30 space-y-6">
              <div className="flex justify-between items-center">
                <h4 className="font-headline text-2xl font-bold text-primary">Ghi lại dư vị ngọt ngào</h4>
                <PenTool className="w-6 h-6 text-primary" />
              </div>
              {plannerData.diaryNotes ? (
                <div className="bg-primary-container/20 p-6 rounded-2xl border border-primary-container max-w-3xl">
                  <p className="font-headline text-base text-primary italic">"{plannerData.diaryNotes.text}"</p>
                </div>
              ) : (
                <form onSubmit={handleDemoSaveDiary} className="space-y-4">
                  <textarea
                    required
                    rows={3}
                    value={diaryText}
                    onChange={(e) => setDiaryText(e.target.value)}
                    placeholder="Cảm xúc của bạn..."
                    className="w-full bg-surface-container-low p-4 rounded-xl border border-outline-variant/40 text-sm"
                  />
                  <button
                    type="submit"
                    className="bg-primary text-on-primary font-body text-xs font-bold py-3 px-8 rounded-full shadow-md cursor-pointer"
                  >
                    Lưu khoảnh khắc ngọt ngào
                  </button>
                </form>
              )}
            </div>
          </section>
        </div>
      </div>
    );
  }

  // AUTHENTICATED SERVER MODE
  if (!couple.isConnected && !isReadOnlyHistory) {
    return (
      <div className="max-w-3xl mx-auto my-12 rounded-3xl bg-white p-10 text-center shadow-md border border-primary-container/30 space-y-3">
        <Calendar className="w-10 h-10 text-primary/40 mx-auto" />
        <h2 className="font-headline text-2xl font-bold text-primary">Kế Hoạch Hẹn Hò</h2>
        <p className="font-body text-sm text-on-surface-variant">
          Bạn chưa ghép đôi. Hãy ghép đôi để cùng lên lịch hẹn hò hoặc chọn cặp đôi cũ trong Lịch sử.
        </p>
      </div>
    );
  }

  const isPlanEditableCore =
    canWriteCouple &&
    Boolean(selectedPlan) &&
    (selectedPlan?.status === 'Draft' || selectedPlan?.status === 'Planned');
  const isPlanDoneForDiary = canWriteCouple && selectedPlan?.status === 'Done';
  const allowedTransitions = selectedPlan ? getAllowedDatePlanTransitions(selectedPlan.status) : [];

  return (
    <div className="flex-grow">
      {/* Header & Plan Creation CTA */}
      <header className="flex flex-wrap justify-between items-center gap-4 w-full py-6 mb-6 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Kế Hoạch Hẹn Hò</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">
            Cùng nhau chuẩn bị cho những ngày hẹn hò trọn vẹn và đong đầy yêu thương
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => void loadPlans(selectedPlanId ?? undefined, plansPage, false)}
            disabled={isLoadingList}
            className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 cursor-pointer"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isLoadingList ? 'animate-spin' : ''}`} />
            Làm mới
          </button>
          {canWriteCouple && (
            <button
              type="button"
              id="btn-create-date-plan"
              onClick={openCreatePlanModal}
              className="inline-flex items-center gap-1.5 rounded-full bg-primary px-5 py-2.5 text-xs font-bold text-on-primary shadow-md hover:bg-primary/90 cursor-pointer"
            >
              <Plus className="w-4 h-4" />
              Tạo kế hoạch mới
            </button>
          )}
        </div>
      </header>

      {error && (
        <div className="max-w-7xl mx-auto mb-6 rounded-2xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
          {error}
        </div>
      )}

      {/* Filter & Multiple Plan Selector Bar */}
      <div className="max-w-7xl mx-auto mb-8 space-y-4">
        <div className="flex flex-wrap items-center gap-3 bg-white p-4 rounded-2xl border border-outline-variant/25 shadow-sm">
          <input
            type="text"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            placeholder="Tìm kế hoạch theo tiêu đề, địa điểm..."
            className="flex-1 min-w-[200px] rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none focus:border-primary"
          />
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value as 'ALL' | DatePlanStatus)}
            className="rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold outline-none focus:border-primary"
          >
            <option value="ALL">Tất cả trạng thái</option>
            <option value="Draft">Bản nháp (Draft)</option>
            <option value="Planned">Đã lên lịch (Planned)</option>
            <option value="Done">Hoàn thành (Done)</option>
            <option value="Cancelled">Đã hủy (Cancelled)</option>
            <option value="Archived">Đã lưu trữ (Archived)</option>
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

        {plans.length > 0 && (
          <div className="space-y-2">
            {plansTotal > plans.length && (
              <p className="text-[11px] font-bold text-secondary">
                Đang hiển thị {plans.length}/{plansTotal} kế hoạch
              </p>
            )}
            <div className="flex gap-3 overflow-x-auto pb-2 custom-scrollbar">
              {plans.map((p) => {
                const isSelected = p.id === selectedPlanId;
                return (
                  <button
                    key={p.id}
                    type="button"
                    onClick={() => void loadPlanDetail(p.id)}
                    className={`min-w-[220px] max-w-[260px] text-left rounded-2xl border p-3.5 transition shrink-0 cursor-pointer ${
                      isSelected
                        ? 'bg-primary-container/35 border-primary shadow-sm'
                        : 'bg-white border-outline-variant/30 hover:border-primary/40'
                    }`}
                  >
                    <div className="flex items-center justify-between gap-2 mb-1">
                      <span className="rounded-full bg-white px-2.5 py-0.5 text-[10px] font-bold text-primary border border-primary/20">
                        {DATE_PLAN_STATUS_LABELS[p.status] ?? p.status}
                      </span>
                      <span className="text-[10px] font-bold text-on-surface-variant">{p.progressPercent}%</span>
                    </div>
                    <p className="font-headline text-sm font-bold text-primary truncate">{p.title}</p>
                    <p className="font-body text-[11px] text-on-surface-variant mt-0.5">
                      {formatDateOnlyDisplay(p.plannedLocalDate)}
                    </p>
                    {(() => {
                      const summaryLocations =
                        p.locations && p.locations.length > 0
                          ? p.locations
                          : p.locationName
                            ? [p.locationName]
                            : [];
                      if (summaryLocations.length === 0) return null;
                      return (
                        <p className="mt-1 flex items-center gap-1 text-[10px] font-semibold text-primary/80 truncate">
                          <MapPin className="w-3 h-3 shrink-0" />
                          <span className="truncate">{summaryLocations[0]}</span>
                          {summaryLocations.length > 1 && (
                            <span className="shrink-0 rounded-full bg-primary/10 px-1.5 py-0.2 text-[9px] font-bold text-primary">
                              +{summaryLocations.length - 1}
                            </span>
                          )}
                        </p>
                      );
                    })()}
                  </button>
                );
              })}

              {plansHasNext && (
                <button
                  type="button"
                  disabled={isLoadingList || isLoadingMorePlans}
                  onClick={() => void loadPlans(undefined, plansPage + 1, true)}
                  className="min-w-[140px] rounded-2xl border border-dashed border-primary/40 bg-white/80 p-3.5 text-xs font-bold text-primary hover:bg-primary-container/25 disabled:opacity-50 shrink-0 cursor-pointer flex flex-col items-center justify-center gap-1"
                >
                  {isLoadingMorePlans ? <Loader2 className="w-4 h-4 animate-spin" /> : <Plus className="w-4 h-4" />}
                  <span>
                    {isLoadingMorePlans
                      ? 'Đang tải...'
                      : `Xem thêm (${Math.max(1, plansTotal - plans.length)})`}
                  </span>
                </button>
              )}
            </div>
          </div>
        )}
      </div>

      {/* Empty State with Create Button */}
      {isLoadingList && plans.length === 0 ? (
        <div className="flex items-center justify-center py-20 gap-2 text-sm font-semibold text-on-surface-variant">
          <Loader2 className="w-6 h-6 animate-spin text-primary" />
          Đang tải kế hoạch hẹn hò...
        </div>
      ) : !selectedPlan ? (
        <div className="max-w-7xl mx-auto space-y-10 pb-24">
          <section className="mt-4">
            <div className="relative overflow-hidden rounded-3xl bg-white shadow-md p-10 md:p-14 flex flex-col items-center justify-center text-center border border-primary-container/20">
              <div className="p-4 bg-primary-container rounded-full text-primary mb-4 shadow-sm">
                <Calendar className="w-10 h-10 text-primary" />
              </div>
              <h3 className="font-headline text-2xl font-bold text-primary mb-2">Chưa có kế hoạch hẹn hò</h3>
              <p className="font-body text-sm md:text-base text-on-surface-variant font-medium max-w-lg leading-relaxed mb-6">
                Hai bạn chưa có kế hoạch hẹn hò nào phù hợp. Hãy cùng tạo một buổi hẹn thật đáng mong chờ nhé!
              </p>
              {canWriteCouple && (
                <button
                  type="button"
                  id="btn-empty-create-date-plan"
                  onClick={openCreatePlanModal}
                  className="inline-flex items-center gap-2 rounded-full bg-primary px-6 py-3 text-sm font-bold text-on-primary shadow-md hover:bg-primary/90 cursor-pointer"
                >
                  <Plus className="w-4 h-4" />
                  Tạo kế hoạch hẹn hò đầu tiên
                </button>
              )}
              <div className="absolute -right-12 -top-12 w-48 h-48 bg-primary-container/20 rounded-full blur-3xl pointer-events-none" />
            </div>
          </section>

          <section className="mt-8">
            <div className="bg-white p-8 rounded-3xl shadow-sm border border-outline-variant/30 space-y-6">
              <div className="flex justify-between items-center">
                <div>
                  <h4 className="font-headline text-2xl font-bold text-primary">Ghi lại dư vị ngọt ngào</h4>
                  <p className="font-body text-xs text-on-surface-variant font-medium">
                    Nhật ký chia sẻ cảm xúc sau buổi tối hẹn hò
                  </p>
                </div>
                <PenTool className="w-6 h-6 text-primary" />
              </div>
              <div className="bg-surface-container-low p-8 rounded-2xl border border-dashed border-outline-variant/30 flex flex-col items-center justify-center text-center">
                <BookOpen className="w-10 h-10 text-primary/30 mb-3" />
                <p className="font-body text-sm font-semibold text-on-surface-variant">
                  Hãy tạo một buổi hẹn trước, hoàn thành buổi hẹn (Done), rồi lưu lại những cảm xúc đáng nhớ của hai bạn nhé!
                </p>
              </div>
            </div>
          </section>
        </div>
      ) : (
        <div className="max-w-7xl mx-auto space-y-12 pb-24">
          {!plans.some((p) => p.id === selectedPlan.id) && (
            <div className="rounded-2xl border border-secondary/30 bg-secondary-container/25 px-4 py-3 flex flex-wrap items-center justify-between gap-2 text-xs font-semibold text-primary">
              <span>
                Đang mở kế hoạch được liên kết ngoài danh sách mặc định (Trạng thái:{' '}
                <strong>{DATE_PLAN_STATUS_LABELS[selectedPlan.status] ?? selectedPlan.status}</strong>).
              </span>
              {selectedPlan.status === 'Archived' && !includeArchived && (
                <button
                  type="button"
                  onClick={() => setIncludeArchived(true)}
                  className="rounded-full bg-white px-3 py-1 text-[11px] font-bold text-secondary border border-secondary/30 hover:bg-secondary hover:text-on-secondary cursor-pointer"
                >
                  Hiện kế hoạch đã lưu trữ
                </button>
              )}
            </div>
          )}
          {/* Hero Summary Card */}
          <section className="mt-4">
            <div className="relative overflow-hidden rounded-3xl bg-white shadow-md p-8 flex flex-col md:flex-row gap-8 items-center border border-primary-container/20">
              <div className="flex-1 z-10 space-y-3">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="inline-block px-4 py-1.5 rounded-full bg-primary-container text-on-primary-container font-body text-[10px] font-bold tracking-widest uppercase">
                    {DATE_PLAN_STATUS_LABELS[selectedPlan.status] ?? selectedPlan.status} ({selectedPlan.status})
                  </span>
                  {isLoadingDetail && <Loader2 className="w-4 h-4 animate-spin text-primary" />}
                </div>

                <h3 className="font-headline text-3xl font-bold text-primary">{selectedPlan.title}</h3>

                {selectedPlan.description && (
                  <p className="font-body text-sm text-on-surface-variant">{selectedPlan.description}</p>
                )}

                <div className="flex flex-wrap gap-4 text-on-surface-variant font-body text-xs font-semibold">
                  <span className="flex items-center gap-1.5">
                    <Calendar className="w-4 h-4 text-primary" />
                    {formatDateOnlyDisplay(selectedPlan.plannedLocalDate)} •{' '}
                    {formatUtcDateTime(selectedPlan.plannedAt, selectedPlan.timeZoneId || 'Asia/Ho_Chi_Minh')} (
                    {selectedPlan.timeZoneId})
                  </span>
                  {(() => {
                    const heroLocations =
                      selectedPlan.locations && selectedPlan.locations.length > 0
                        ? selectedPlan.locations
                        : selectedPlan.locationName
                          ? [selectedPlan.locationName]
                          : [];
                    if (heroLocations.length === 0) return null;
                    if (heroLocations.length === 1) {
                      return (
                        <span className="flex items-center gap-1.5">
                          <MapPin className="w-4 h-4 text-primary" />
                          {heroLocations[0]}
                        </span>
                      );
                    }
                    return (
                      <div className="w-full flex flex-wrap items-center gap-1.5">
                        <span className="inline-flex items-center gap-1 text-primary font-bold mr-1">
                          <MapPin className="w-4 h-4" />
                          Lộ trình ({heroLocations.length}):
                        </span>
                        {heroLocations.map((loc, idx) => (
                          <span
                            key={`${idx}-${loc}`}
                            className="inline-flex items-center gap-1 rounded-full bg-surface-container-low border border-outline-variant/40 px-2.5 py-0.5 text-[11px] font-semibold text-on-surface"
                          >
                            <span className="font-bold text-primary">{idx + 1}.</span>
                            {loc}
                          </span>
                        ))}
                      </div>
                    );
                  })()}
                  {selectedPlan.budgetAmount !== null &&
                    selectedPlan.budgetAmount !== undefined &&
                    selectedPlan.currencyCode && (
                      <span className="flex items-center gap-1.5 text-secondary">
                        <Wallet className="w-4 h-4" />
                        Ngân sách: {formatMoney(selectedPlan.budgetAmount, selectedPlan.currencyCode)}
                      </span>
                    )}
                </div>

                {selectedPlan.linkedPiggyGoal && (
                  <div className="rounded-2xl border border-secondary/25 bg-secondary-container/20 p-4 space-y-2.5">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div className="flex items-center gap-2">
                        <PiggyIcon className="w-4 h-4 text-secondary shrink-0" />
                        <span className="text-xs font-bold text-primary">
                          Heo Đất đồng bộ: {selectedPlan.title}
                        </span>
                        <span className="rounded-full bg-white px-2.5 py-0.5 text-[10px] font-bold text-secondary border border-secondary/20">
                          {selectedPlan.linkedPiggyGoal.status}
                        </span>
                      </div>
                      {onOpenPiggyGoal && (
                        <button
                          type="button"
                          onClick={() => onOpenPiggyGoal(selectedPlan.linkedPiggyGoal!.goalId)}
                          className="inline-flex items-center gap-1 rounded-full bg-white px-3 py-1 text-[11px] font-bold text-secondary border border-secondary/30 hover:bg-secondary hover:text-on-secondary transition cursor-pointer"
                        >
                          <ExternalLink className="w-3 h-3" /> Mở Heo Đất
                        </button>
                      )}
                    </div>
                    <div className="flex items-center justify-between text-xs font-bold text-on-surface-variant">
                      <span>
                        Đã tích: {formatMoney(selectedPlan.linkedPiggyGoal.currentAmount, selectedPlan.linkedPiggyGoal.currencyCode)}
                      </span>
                      <span>
                        Mục tiêu: {formatMoney(selectedPlan.linkedPiggyGoal.targetAmount, selectedPlan.linkedPiggyGoal.currencyCode)} (
                        {Math.min(
                          100,
                          Math.round(
                            (selectedPlan.linkedPiggyGoal.currentAmount /
                              Math.max(1, selectedPlan.linkedPiggyGoal.targetAmount)) *
                              100,
                          ),
                        )}
                        %)
                      </span>
                    </div>
                    <div className="h-2 w-full rounded-full bg-white/90 overflow-hidden">
                      <div
                        className="h-full bg-secondary rounded-full transition-all"
                        style={{
                          width: `${Math.min(
                            100,
                            Math.round(
                              (selectedPlan.linkedPiggyGoal.currentAmount /
                                Math.max(1, selectedPlan.linkedPiggyGoal.targetAmount)) *
                                100,
                            ),
                          )}%`,
                        }}
                      />
                    </div>
                  </div>
                )}

                {/* Plan Edit & Status Transition Controls */}
                {canWriteCouple && (
                  <div className="flex flex-wrap items-center gap-2 pt-2">
                    {isPlanEditableCore && (
                      <button
                        type="button"
                        onClick={() => openEditPlanModal(selectedPlan)}
                        className="inline-flex items-center gap-1 rounded-full border border-outline-variant bg-white px-3.5 py-1.5 text-xs font-bold text-primary hover:bg-primary-container/30 cursor-pointer"
                      >
                        <Pencil className="w-3.5 h-3.5" /> Chỉnh sửa kế hoạch
                      </button>
                    )}

                    {allowedTransitions.map((nextStatus) => (
                      <button
                        key={nextStatus}
                        type="button"
                        disabled={isMutating}
                        onClick={() => void handleTransitionStatus(nextStatus)}
                        className={`rounded-full px-3.5 py-1.5 text-xs font-bold transition cursor-pointer disabled:opacity-50 ${
                          nextStatus === 'Archived' || nextStatus === 'Cancelled'
                            ? 'border border-outline-variant bg-surface-container-low text-on-surface-variant hover:text-error'
                            : 'bg-secondary text-on-secondary hover:opacity-90'
                        }`}
                      >
                        Chuyển → {DATE_PLAN_STATUS_LABELS[nextStatus] ?? nextStatus}
                      </button>
                    ))}
                  </div>
                )}
              </div>

              {selectedPlan.coverUrl ? (
                <div className="w-full md:w-80 h-48 rounded-2xl overflow-hidden z-10 shrink-0 shadow-sm border border-outline-variant/10 bg-surface-container">
                  <AuthImage
                    className="w-full h-full object-cover filter saturate-90"
                    src={selectedPlan.coverUrl}
                    alt={selectedPlan.title}
                    contextKey={contextKey}
                  />
                </div>
              ) : null}

              <div className="absolute -right-12 -top-12 w-48 h-48 bg-primary-container/20 rounded-full blur-3xl pointer-events-none" />
            </div>
          </section>

          {/* Main Timeline Planner & Checklist Grid */}
          <div className="grid grid-cols-1 lg:grid-cols-3 gap-8">
            {/* Left Area: The Itinerary Timeline */}
            <section className="lg:col-span-2 space-y-6">
              <div className="flex items-center justify-between gap-2">
                <h4 className="font-headline text-xl font-bold text-primary flex items-center gap-2">
                  <Activity className="w-5 h-5 text-primary" /> Lịch trình buổi hẹn
                </h4>
                {isPlanEditableCore && (
                  <button
                    type="button"
                    onClick={openCreateActivity}
                    className="inline-flex items-center gap-1 rounded-full bg-primary-container/50 px-3.5 py-1.5 text-xs font-bold text-primary hover:bg-primary-container cursor-pointer"
                  >
                    <Plus className="w-3.5 h-3.5" /> Thêm hoạt động
                  </button>
                )}
              </div>

              {showActivityForm && isPlanEditableCore && (
                <form
                  onSubmit={handleSaveActivity}
                  className="bg-white p-5 rounded-2xl border border-primary/30 shadow-sm space-y-3"
                >
                  <div className="flex justify-between items-center">
                    <h5 className="font-headline text-base font-bold text-primary">
                      {editingActivityId ? 'Cập nhật hoạt động' : 'Thêm hoạt động mới'}
                    </h5>
                    <button
                      type="button"
                      onClick={() => setShowActivityForm(false)}
                      className="text-on-surface-variant hover:text-primary cursor-pointer"
                    >
                      <X className="w-4 h-4" />
                    </button>
                  </div>

                  <div className="grid sm:grid-cols-3 gap-3">
                    <input
                      type="text"
                      required
                      maxLength={180}
                      placeholder="Tên hoạt động *"
                      value={actTitle}
                      onChange={(e) => setActTitle(e.target.value)}
                      className="sm:col-span-1 rounded-full border border-outline-variant bg-surface-container-low px-3.5 py-2 text-xs font-semibold outline-none focus:border-primary"
                    />
                    <div className="flex items-center gap-2">
                      <label className="text-[11px] font-bold text-secondary shrink-0">Từ:</label>
                      <input
                        type="time"
                        required
                        value={actStartTime}
                        onChange={(e) => setActStartTime(e.target.value)}
                        className="w-full rounded-full border border-outline-variant bg-surface-container-low px-3 py-1.5 text-xs outline-none"
                      />
                    </div>
                    <div className="flex items-center gap-2">
                      <label className="text-[11px] font-bold text-secondary shrink-0">Đến:</label>
                      <input
                        type="time"
                        value={actEndTime}
                        onChange={(e) => setActEndTime(e.target.value)}
                        className="w-full rounded-full border border-outline-variant bg-surface-container-low px-3 py-1.5 text-xs outline-none"
                      />
                    </div>
                  </div>

                  <div className="grid sm:grid-cols-2 gap-3">
                    <input
                      type="text"
                      maxLength={250}
                      placeholder="Địa điểm (tùy chọn)"
                      value={actLocation}
                      onChange={(e) => setActLocation(e.target.value)}
                      className="rounded-full border border-outline-variant bg-surface-container-low px-3.5 py-2 text-xs outline-none"
                    />
                    <input
                      type="text"
                      maxLength={1000}
                      placeholder="Mô tả chi tiết (tùy chọn)"
                      value={actDescription}
                      onChange={(e) => setActDescription(e.target.value)}
                      className="rounded-full border border-outline-variant bg-surface-container-low px-3.5 py-2 text-xs outline-none"
                    />
                  </div>

                  <div className="flex justify-end gap-2">
                    <button
                      type="submit"
                      disabled={isMutating}
                      className="rounded-full bg-primary px-5 py-2 text-xs font-bold text-on-primary cursor-pointer"
                    >
                      {editingActivityId ? 'Cập nhật' : 'Lưu hoạt động'}
                    </button>
                  </div>
                </form>
              )}

              {selectedPlan.activities.length > 0 ? (
                <div className="relative space-y-8 before:absolute before:left-6 before:top-2 before:bottom-2 before:w-0.5 before:bg-primary-container">
                  {(() => {
                    const activeActivityId = getActiveActivityId(
                      selectedPlan.activities,
                      selectedPlan.plannedLocalDate,
                      selectedPlan.timeZoneId,
                      selectedPlan.status,
                    );
                    return selectedPlan.activities.map((activity) => {
                      const isActivityActive = activity.id === activeActivityId;
                      return (
                        <div key={activity.id} className="relative pl-16 group">
                          <div
                            className={`absolute left-3 top-2.5 w-6 h-6 rounded-full border-4 transition-all z-10 ${
                              isActivityActive
                                ? 'bg-primary border-primary ring-4 ring-primary-container'
                                : 'bg-white border-primary-container'
                            }`}
                          />
                          <div
                            className={`p-6 rounded-2xl shadow-sm border transition-all duration-300 ${
                              isActivityActive
                                ? 'bg-primary-container text-on-primary-container border-2 border-primary/20'
                                : 'bg-white text-on-surface border-outline-variant/30 hover:border-primary/20'
                            }`}
                          >
                            <div className="flex justify-between items-start gap-2 mb-2">
                              <div>
                                <p className={`font-body text-xs font-bold ${isActivityActive ? 'text-primary' : 'text-primary/70'}`}>
                                  {formatTimeShort(activity.startTime)}
                                  {activity.endTime ? ` – ${formatTimeShort(activity.endTime)}` : ''}
                                </p>
                                <h5 className="font-headline text-lg font-bold mt-0.5">{activity.title}</h5>
                              </div>
                              <div className="flex items-center gap-1.5">
                                {renderActivityIcon(activity.title, activity.description, activity.locationName)}
                                {isPlanEditableCore && (
                                  <>
                                    <button
                                      type="button"
                                      onClick={() => openEditActivity(activity)}
                                      className="p-1 rounded-full hover:bg-white/70 text-primary cursor-pointer"
                                      title="Sửa hoạt động"
                                    >
                                      <Pencil className="w-3.5 h-3.5" />
                                    </button>
                                    <button
                                      type="button"
                                      disabled={isMutating}
                                      onClick={() => void handleDeleteActivity(activity.id)}
                                      className="p-1 rounded-full hover:bg-error-container text-error cursor-pointer"
                                      title="Xóa hoạt động"
                                    >
                                      <Trash2 className="w-3.5 h-3.5" />
                                    </button>
                                  </>
                                )}
                              </div>
                            </div>

                            {activity.description && (
                              <p className={`font-body text-sm ${isActivityActive ? 'italic text-on-primary-container/90' : 'text-on-surface-variant'}`}>
                                {activity.description}
                              </p>
                            )}

                            {activity.locationName && (
                              <div
                                className={`mt-4 flex items-center gap-1.5 text-xs font-bold w-fit px-3 py-1 rounded-full ${
                                  isActivityActive ? 'bg-white/50 text-on-primary-container' : 'bg-tertiary-container/30 text-on-tertiary-container'
                                }`}
                              >
                                <MapPin className="w-3.5 h-3.5 shrink-0" />
                                <span>{activity.locationName}</span>
                              </div>
                            )}
                          </div>
                        </div>
                      );
                    });
                  })()}
                </div>
              ) : (
                <div className="bg-white p-8 rounded-3xl border border-dashed border-outline-variant/30 flex flex-col items-center justify-center text-center">
                  <Activity className="w-8 h-8 text-primary/30 mb-2" />
                  <p className="font-body text-sm font-semibold text-on-surface-variant max-w-md">
                    Chưa có hoạt động nào trong lịch trình.
                  </p>
                </div>
              )}
            </section>

            {/* Right Area: Checklist & Server-Calculated Progress */}
            <aside className="space-y-6">
              <div className="bg-white p-6 rounded-3xl shadow-sm border border-outline-variant/30 space-y-4">
                <h4 className="font-headline text-lg font-bold text-primary flex items-center gap-2">
                  <CheckSquare className="w-5 h-5 text-primary" /> Chuẩn bị chu đáo
                </h4>

                {!isPlanEditableCore && (
                  <p className="rounded-xl bg-surface-container-low px-3 py-2 text-[11px] font-semibold text-on-surface-variant">
                    Checklist chỉ sửa được khi kế hoạch ở trạng thái Bản nháp (Draft) hoặc Đã lên lịch (Planned) và cặp đôi đang kết nối.
                  </p>
                )}

                {selectedPlan.checklistItems.length > 0 ? (
                  <div className="space-y-3">
                    {selectedPlan.checklistItems.map((item) => {
                      const isEditing = editingChecklistId === item.id;
                      if (isEditing) {
                        return (
                          <div key={item.id} className="flex items-center gap-2">
                            <input
                              type="text"
                              maxLength={300}
                              value={editingChecklistTitle}
                              onChange={(e) => setEditingChecklistTitle(e.target.value)}
                              className="flex-1 rounded-full border border-primary px-3 py-1.5 text-xs outline-none"
                            />
                            <button
                              type="button"
                              onClick={() => void handleUpdateChecklistItem(item.id)}
                              className="rounded-full bg-primary px-3 py-1.5 text-[11px] font-bold text-on-primary cursor-pointer"
                            >
                              Lưu
                            </button>
                            <button
                              type="button"
                              onClick={() => setEditingChecklistId(null)}
                              className="text-xs text-on-surface-variant cursor-pointer"
                            >
                              Hủy
                            </button>
                          </div>
                        );
                      }

                      return (
                        <div key={item.id} className="flex items-center justify-between gap-2">
                          <label className="flex items-center gap-3 cursor-pointer group select-none flex-1 min-w-0">
                            <input
                              type="checkbox"
                              disabled={!isPlanEditableCore || isMutating}
                              checked={item.isCompleted}
                              onChange={() => void handleToggleServerChecklist(item.id, item.isCompleted)}
                              className="w-5 h-5 rounded-full border-outline text-primary focus:ring-primary cursor-pointer disabled:opacity-50"
                            />
                            <span
                              className={`font-body text-sm font-semibold transition-colors duration-300 truncate ${
                                item.isCompleted ? 'line-through text-on-surface-variant/50' : 'text-on-surface'
                              }`}
                            >
                              {item.title}
                            </span>
                          </label>

                          {isPlanEditableCore && (
                            <div className="flex items-center gap-1 shrink-0">
                              <button
                                type="button"
                                onClick={() => {
                                  setEditingChecklistId(item.id);
                                  setEditingChecklistTitle(item.title);
                                }}
                                className="p-1 text-on-surface-variant/60 hover:text-primary cursor-pointer"
                              >
                                <Pencil className="w-3.5 h-3.5" />
                              </button>
                              <button
                                type="button"
                                disabled={isMutating}
                                onClick={() => void handleDeleteChecklistItem(item.id)}
                                className="p-1 text-on-surface-variant/50 hover:text-error cursor-pointer"
                              >
                                <Trash2 className="w-3.5 h-3.5" />
                              </button>
                            </div>
                          )}
                        </div>
                      );
                    })}
                  </div>
                ) : (
                  <div className="py-6 text-center border border-dashed border-outline-variant/30 rounded-2xl px-4">
                    <p className="font-body text-xs font-semibold text-on-surface-variant">
                      Chưa có việc cần chuẩn bị.
                    </p>
                  </div>
                )}

                {isPlanEditableCore && (
                  <form onSubmit={handleAddChecklistItem} className="flex gap-2 pt-2 border-t border-outline-variant/15">
                    <input
                      type="text"
                      maxLength={300}
                      value={newChecklistTitle}
                      onChange={(e) => setNewChecklistTitle(e.target.value)}
                      placeholder="Thêm mục chuẩn bị..."
                      className="flex-1 rounded-full border border-outline-variant bg-surface-container-low px-3.5 py-2 text-xs font-semibold outline-none focus:border-primary"
                    />
                    <button
                      type="submit"
                      disabled={isMutating || !newChecklistTitle.trim()}
                      className="rounded-full bg-primary px-4 py-2 text-xs font-bold text-on-primary disabled:opacity-50 cursor-pointer"
                    >
                      Thêm
                    </button>
                  </form>
                )}
              </div>

              {/* Dynamic Planning Progress Heart Slider (Server progressPercent) */}
              <div className="bg-secondary-container/50 p-6 rounded-3xl border border-secondary/10 select-none">
                <div className="flex justify-between items-center mb-3">
                  <span className="font-body text-xs font-bold text-on-secondary-container">Tiến độ chuẩn bị</span>
                  <span className="font-body text-xs font-bold text-on-secondary-container">
                    {selectedPlan.progressPercent}%
                  </span>
                </div>
                <div className="h-3 w-full bg-white/50 rounded-full relative">
                  <div
                    className="absolute left-0 top-0 h-full bg-primary rounded-full transition-all duration-750"
                    style={{ width: `${selectedPlan.progressPercent}%` }}
                  />
                  <div
                    className="absolute top-1/2 -translate-y-1/2 bg-white rounded-full p-1 shadow-md transition-all duration-750"
                    style={{
                      left:
                        selectedPlan.progressPercent === 0
                          ? '0px'
                          : selectedPlan.progressPercent >= 100
                            ? 'calc(100% - 22px)'
                            : `calc(${selectedPlan.progressPercent}% - 11px)`,
                    }}
                  >
                    <Heart className="w-3.5 h-3.5 text-primary fill-primary heart-pulse" />
                  </div>
                </div>
                <p className="text-[11px] font-semibold mt-4 text-on-secondary-container/80 italic text-center leading-relaxed">
                  {selectedPlan.checklistItems.length === 0
                    ? 'Khi có việc cần chuẩn bị, tiến độ của hai bạn sẽ hiện ở đây.'
                    : selectedPlan.progressPercent === 100
                      ? 'Tuyệt vời! Mọi chuẩn bị đã sẵn sàng cho buổi tối đặc biệt của đôi mình 💖'
                      : 'Gần xong rồi, cùng chuẩn bị chu đáo cho ngày hẹn hò nhé...'}
                </p>
              </div>
            </aside>
          </div>

          {/* POST-DATE DIARY WRITING SECTION */}
          <section className="mt-12 animate-in fade-in duration-500">
            <div className="bg-white p-8 rounded-3xl shadow-sm border border-outline-variant/30 space-y-6">
              <div className="flex justify-between items-center">
                <div>
                  <h4 className="font-headline text-2xl font-bold text-primary">Ghi lại dư vị ngọt ngào</h4>
                  <p className="font-body text-xs text-on-surface-variant font-medium">
                    Nhật ký sau buổi hẹn (Chỉ ghi khi kế hoạch đã Hoàn thành - Done; ghi chú Private chỉ tác giả thấy)
                  </p>
                </div>
                <PenTool className="w-6 h-6 text-primary" />
              </div>

              {/* Existing Visible Diary Notes */}
              {selectedPlan.diaryNotes.length > 0 && (
                <div className="grid gap-4 md:grid-cols-2">
                  {selectedPlan.diaryNotes.map((note) => {
                    const isAuthor = note.userId === currentUserId;
                    const canModifyNote = isAuthor && isPlanDoneForDiary;
                    return (
                      <article
                        key={note.id}
                        className="bg-primary-container/20 p-5 rounded-2xl border border-primary-container space-y-2"
                      >
                        <div className="flex items-start justify-between gap-2">
                          <div className="flex items-center gap-2">
                            <span className="text-2xl">{note.mood || '💖'}</span>
                            <div>
                              <h5 className="font-headline text-sm font-bold text-primary">
                                {isAuthor ? 'Cảm xúc của bạn' : 'Cảm xúc của người ấy'}
                              </h5>
                              <p className="text-[10px] text-on-surface-variant font-semibold">
                                {formatUtcDateTime(note.writtenAt)}
                              </p>
                            </div>
                          </div>

                          <div className="flex items-center gap-1.5">
                            <span className="inline-flex items-center gap-1 rounded-full bg-white px-2.5 py-0.5 text-[10px] font-bold text-secondary border border-outline-variant/30">
                              {note.visibility === 'Private' ? (
                                <>
                                  <Lock className="w-3 h-3" /> Private
                                </>
                              ) : (
                                <>
                                  <Eye className="w-3 h-3" /> CoupleOnly
                                </>
                              )}
                            </span>

                            {canModifyNote && (
                              <>
                                <button
                                  type="button"
                                  onClick={() => handleEditDiaryClick(note)}
                                  className="p-1 text-primary hover:bg-white rounded-full cursor-pointer"
                                  title="Sửa nhật ký"
                                >
                                  <Pencil className="w-3.5 h-3.5" />
                                </button>
                                <button
                                  type="button"
                                  disabled={isMutating}
                                  onClick={() => void handleDeleteDiaryNote(note.id)}
                                  className="p-1 text-error hover:bg-error-container rounded-full cursor-pointer"
                                  title="Xóa nhật ký"
                                >
                                  <Trash2 className="w-3.5 h-3.5" />
                                </button>
                              </>
                            )}
                            {!isDemoMode && onReportDiaryNote && (
                              <button
                                type="button"
                                onClick={() => onReportDiaryNote(note.id, selectedPlan.title)}
                                className="p-1 text-on-surface-variant hover:text-rose-600 hover:bg-white rounded-full cursor-pointer"
                                title="Báo cáo ghi chú nhật ký"
                              >
                                <Flag className="w-3.5 h-3.5" />
                              </button>
                            )}
                          </div>
                        </div>

                        <p className="font-headline text-sm text-primary italic leading-relaxed">"{note.content}"</p>
                      </article>
                    );
                  })}
                </div>
              )}

              {/* Create / Edit Diary Form */}
              {isPlanDoneForDiary ? (
                <form onSubmit={handleSaveServerDiary} className="grid grid-cols-1 md:grid-cols-2 gap-6 pt-4 border-t border-outline-variant/15">
                  <div className="space-y-4">
                    <label className="block font-body text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                      Tâm trạng hôm nay
                    </label>
                    <div className="flex flex-wrap gap-2.5">
                      {['✨', '🌙', '💖', '🍷', '🌸', '🍿'].map((emoji) => (
                        <button
                          key={emoji}
                          type="button"
                          onClick={() => setDiaryMood(emoji)}
                          className={`w-11 h-11 rounded-full border flex items-center justify-center text-xl transition-all hover:scale-105 cursor-pointer ${
                            diaryMood === emoji
                              ? 'bg-primary-container border-primary shadow-sm scale-110'
                              : 'bg-white border-primary-container/35 hover:bg-primary-container/10'
                          }`}
                        >
                          {emoji}
                        </button>
                      ))}
                    </div>

                    <div>
                      <label className="block font-body text-xs font-bold text-on-surface-variant uppercase tracking-wider mb-2">
                        Quyền riêng tư nhật ký
                      </label>
                      <div className="flex gap-2">
                        <button
                          type="button"
                          onClick={() => setDiaryVisibility('CoupleOnly')}
                          className={`flex-1 flex items-center justify-center gap-1.5 rounded-full border py-2 px-3 text-xs font-bold cursor-pointer ${
                            diaryVisibility === 'CoupleOnly'
                              ? 'bg-primary text-on-primary border-primary'
                              : 'bg-white text-on-surface-variant border-outline-variant'
                          }`}
                        >
                          <Eye className="w-3.5 h-3.5" /> Chia sẻ (CoupleOnly)
                        </button>
                        <button
                          type="button"
                          onClick={() => setDiaryVisibility('Private')}
                          className={`flex-1 flex items-center justify-center gap-1.5 rounded-full border py-2 px-3 text-xs font-bold cursor-pointer ${
                            diaryVisibility === 'Private'
                              ? 'bg-tertiary text-on-tertiary border-tertiary'
                              : 'bg-white text-on-surface-variant border-outline-variant'
                          }`}
                        >
                          <Lock className="w-3.5 h-3.5" /> Chỉ mình tôi (Private)
                        </button>
                      </div>
                    </div>
                  </div>

                  <div className="space-y-2">
                    <label className="block font-body text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                      {editingDiaryId ? 'Chỉnh sửa cảm xúc' : 'Lời nhắn, cảm xúc sau buổi hẹn...'}
                    </label>
                    <textarea
                      required
                      maxLength={3000}
                      rows={4}
                      value={diaryText}
                      onChange={(e) => setDiaryText(e.target.value)}
                      placeholder="Ánh mắt người ấy lấp lánh phản chiếu ngàn ánh sao bên hồ..."
                      className="w-full bg-surface-container-low p-4 rounded-xl border border-outline-variant/40 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm italic"
                    />
                  </div>

                  <div className="md:col-span-2 flex justify-end gap-3 pt-2">
                    {editingDiaryId && (
                      <button
                        type="button"
                        onClick={() => {
                          setEditingDiaryId(null);
                          setDiaryText('');
                        }}
                        className="rounded-full border border-outline-variant px-6 py-3 text-xs font-bold text-on-surface-variant cursor-pointer"
                      >
                        Hủy sửa
                      </button>
                    )}
                    <button
                      type="submit"
                      disabled={isMutating}
                      className="bg-primary text-on-primary hover:bg-primary/95 disabled:opacity-60 font-body text-xs font-bold py-3 px-8 rounded-full shadow-md hover:scale-[1.01] transition-transform flex items-center gap-1.5 cursor-pointer"
                    >
                      <Save className="w-4 h-4" />
                      {editingDiaryId ? 'Cập nhật nhật ký' : 'Lưu khoảnh khắc ngọt ngào'}
                    </button>
                  </div>
                </form>
              ) : (
                <div className="rounded-2xl bg-surface-container-low p-5 border border-dashed border-outline-variant/35 text-xs font-semibold text-on-surface-variant">
                  {selectedPlan.status === 'Archived' || isReadOnlyHistory
                    ? 'Kế hoạch đã lưu trữ / lịch sử ở chế độ chỉ đọc nên không thể viết hoặc sửa nhật ký.'
                    : 'Chuyển trạng thái kế hoạch sang Hoàn thành (Done) để mở khóa viết nhật ký buổi hẹn.'}
                </div>
              )}
            </div>
          </section>
        </div>
      )}

      {/* Create / Edit Date Plan Modal */}
      {isPlanModalOpen && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-4">
          <div className="bg-white rounded-3xl p-6 md:p-8 max-w-lg w-full shadow-2xl border border-primary-container max-h-[92vh] overflow-y-auto custom-scrollbar">
            <div className="flex justify-between items-center mb-5">
              <h3 className="font-headline text-xl font-bold text-primary">
                {editingPlanId ? 'Cập nhật Kế Hoạch Hẹn Hò' : 'Tạo Kế Hoạch Hẹn Hò Mới'}
              </h3>
              <button
                type="button"
                onClick={() => {
                  setIsPlanModalOpen(false);
                  setModalError(null);
                }}
                className="text-on-surface-variant hover:text-primary p-1 cursor-pointer"
              >
                <X className="w-5 h-5" />
              </button>
            </div>

            <form onSubmit={handleSavePlan} className="space-y-4">
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Tiêu đề buổi hẹn *</label>
                <input
                  type="text"
                  required
                  maxLength={200}
                  value={planTitle}
                  onChange={(e) => setPlanTitle(e.target.value)}
                  placeholder="Ví dụ: Picnic hoàng hôn cuối tuần"
                  className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2.5 text-sm font-semibold outline-none focus:border-primary"
                />
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Ngày hẹn (YYYY-MM-DD) *</label>
                  <input
                    type="date"
                    required
                    value={planDate}
                    onChange={(e) => setPlanDate(e.target.value)}
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none"
                  />
                </div>
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Giờ hẹn (Asia/Ho_Chi_Minh) *</label>
                  <input
                    type="time"
                    required
                    value={planTime}
                    onChange={(e) => setPlanTime(e.target.value)}
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none"
                  />
                </div>
              </div>

              <div>
                <div className="flex items-center justify-between gap-2 mb-1.5">
                  <label className="block text-xs font-bold text-on-surface-variant">Địa điểm (tùy chọn)</label>
                  <button
                    type="button"
                    onClick={handleAddPlanLocation}
                    disabled={planLocations.length >= 30}
                    className="inline-flex items-center gap-1 rounded-full bg-primary-container/45 px-2.5 py-1 text-[11px] font-bold text-primary hover:bg-primary-container disabled:opacity-50 cursor-pointer"
                  >
                    <Plus className="w-3.5 h-3.5" />
                    Thêm địa điểm
                  </button>
                </div>

                <div className="space-y-2">
                  {planLocations.map((loc, index) => (
                    <div key={index} className="flex items-center gap-2">
                      {planLocations.length > 1 && (
                        <span className="inline-flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-primary-container/50 text-[11px] font-bold text-primary">
                          {index + 1}
                        </span>
                      )}
                      <input
                        type="text"
                        maxLength={250}
                        value={loc}
                        onChange={(e) => handlePlanLocationChange(index, e.target.value)}
                        placeholder={
                          index === 0 ? 'Ví dụ: Chợ Đà Lạt' : `Địa điểm tiếp theo (${index + 1})...`
                        }
                        className="flex-1 rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none focus:border-primary"
                      />
                      {index === planLocations.length - 1 && planLocations.length < 30 && (
                        <button
                          type="button"
                          onClick={handleAddPlanLocation}
                          title="Thêm địa điểm tiếp theo"
                          aria-label="Thêm địa điểm tiếp theo"
                          className="inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-full border border-primary/30 bg-primary-container/35 text-primary hover:bg-primary-container cursor-pointer"
                        >
                          <Plus className="w-4 h-4" />
                        </button>
                      )}
                      {(planLocations.length > 1 || loc.trim().length > 0) && (
                        <button
                          type="button"
                          onClick={() => handleRemovePlanLocation(index)}
                          title="Xóa địa điểm này"
                          aria-label="Xóa địa điểm này"
                          className="inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-full border border-outline-variant/50 text-on-surface-variant hover:border-error/40 hover:text-error cursor-pointer"
                        >
                          <X className="w-3.5 h-3.5" />
                        </button>
                      )}
                    </div>
                  ))}
                </div>
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Ngân sách (tùy chọn)</label>
                  <input
                    type="number"
                    step="0.01"
                    min="0.01"
                    value={planBudget}
                    onChange={(e) => setPlanBudget(e.target.value)}
                    placeholder="Ví dụ: 500000"
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none"
                  />
                </div>
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Tiền tệ (3 chữ hoa)</label>
                  <input
                    type="text"
                    maxLength={3}
                    disabled={Boolean(editingPlanId && linkedGoalLockInfo?.isCurrencyLocked)}
                    value={planCurrency}
                    onChange={(e) => setPlanCurrency(e.target.value.toUpperCase())}
                    placeholder="VND"
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-semibold outline-none uppercase disabled:opacity-50"
                  />
                </div>
              </div>
              {editingPlanId &&
              linkedGoalLockInfo &&
              (linkedGoalLockInfo.isCurrencyLocked || linkedGoalLockInfo.currentAmount > 0) ? (
                <div className="rounded-2xl border border-amber-300 bg-amber-50 px-3.5 py-2.5 text-[11px] font-semibold text-amber-900 space-y-1">
                  <p>
                    Heo Đất liên kết đã phát sinh giao dịch (số dư hiện tại:{' '}
                    <strong>{formatMoney(linkedGoalLockInfo.currentAmount, linkedGoalLockInfo.currencyCode)}</strong>).
                    Đơn vị tiền tệ <strong>{linkedGoalLockInfo.currencyCode}</strong> đã bị khóa và không thể xóa trắng ngân sách.
                  </p>
                  {planBudget.trim() !== '' &&
                    !Number.isNaN(Number(planBudget.trim())) &&
                    Number(planBudget.trim()) < linkedGoalLockInfo.currentAmount && (
                      <p className="text-error font-bold">
                        Cảnh báo: Ngân sách mới ({formatMoney(Number(planBudget.trim()), linkedGoalLockInfo.currencyCode)})
                        nhỏ hơn số tiền đã tiết kiệm ({formatMoney(linkedGoalLockInfo.currentAmount, linkedGoalLockInfo.currencyCode)}).
                      </p>
                    )}
                </div>
              ) : (
                <p className="text-[11px] font-medium text-secondary -mt-1">
                  Khi nhập Ngân sách, hệ thống sẽ tự động tạo và đồng bộ mục tiêu tiết kiệm bên Heo Đất (Piggy).
                </p>
              )}

              {!editingPlanId && (
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Trạng thái khởi tạo</label>
                  <select
                    value={planStatusOnCreate}
                    onChange={(e) => setPlanStatusOnCreate(e.target.value as 'Draft' | 'Planned')}
                    className="w-full rounded-full border border-outline-variant bg-surface-container-low px-4 py-2 text-xs font-bold outline-none"
                  >
                    <option value="Planned">Đã lên lịch (Planned)</option>
                    <option value="Draft">Bản nháp (Draft)</option>
                  </select>
                </div>
              )}

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Ảnh bìa buổi hẹn (tùy chọn)</label>
                <div className="flex items-center gap-3">
                  <label className="inline-flex items-center gap-1.5 rounded-full border border-primary/30 bg-primary-container/25 px-4 py-2 text-xs font-bold text-primary cursor-pointer">
                    {isUploadingCover ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Upload className="w-3.5 h-3.5" />}
                    <span>{isUploadingCover ? 'Đang tải...' : 'Tải ảnh bìa'}</span>
                    <input
                      type="file"
                      accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
                      className="hidden"
                      disabled={isUploadingCover}
                      onChange={handleCoverUpload}
                    />
                  </label>
                  {planCoverPreviewUrl && (
                    <div className="flex items-center gap-2">
                      <AuthImage
                        src={planCoverPreviewUrl}
                        alt="Cover preview"
                        className="w-12 h-12 rounded-xl object-cover border border-outline-variant/40"
                        contextKey={contextKey}
                      />
                      <button
                        type="button"
                        onClick={() => {
                          setPlanCoverFileId(null);
                          setPlanCoverPreviewUrl(null);
                        }}
                        className="text-xs font-bold text-error cursor-pointer"
                      >
                        Gỡ
                      </button>
                    </div>
                  )}
                </div>
              </div>

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Mô tả (tùy chọn)</label>
                <textarea
                  rows={3}
                  maxLength={2000}
                  value={planDescription}
                  onChange={(e) => setPlanDescription(e.target.value)}
                  placeholder="Kế hoạch chi tiết..."
                  className="w-full rounded-2xl border border-outline-variant bg-surface-container-low p-3 text-xs outline-none"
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
                  disabled={isMutating || isUploadingCover}
                  className="flex-1 rounded-full bg-primary py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/95 disabled:opacity-60 cursor-pointer"
                >
                  {isMutating ? 'Đang lưu...' : editingPlanId ? 'Cập nhật kế hoạch' : 'Tạo kế hoạch'}
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setIsPlanModalOpen(false);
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
