import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  Heart,
  MapPin,
  Search,
  Plus,
  Minus,
  MapPinPlus,
  Calendar,
  Compass,
  Lock,
  Pencil,
  Trash2,
  Loader2,
  RefreshCw,
  Flag,
} from 'lucide-react';
import { MemoryLocation, Couple } from '../types';
import { memoriesApi } from '../api/endpoints';
import {
  adaptServerMemoryToView,
  formatApiErrorMessage,
  formatMemoryGpsLabel,
  isAbortError,
} from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import { MemoryVisibility } from '../api/types';
import AuthImage from './AuthImage';

const MEMORY_PAGE_SIZE = 50;

function mergeUniqueMemoriesById(
  existing: MemoryLocation[],
  incoming: MemoryLocation[],
): MemoryLocation[] {
  const seen = new Set(existing.map((m) => m.id));
  const merged = [...existing];
  for (const item of incoming) {
    if (!seen.has(item.id)) {
      seen.add(item.id);
      merged.push(item);
    }
  }
  return merged;
}

function hasMemoryViewChanged(a: MemoryLocation, b: MemoryLocation): boolean {
  if (
    a.name !== b.name ||
    a.location !== b.location ||
    a.date !== b.date ||
    a.rawDate !== b.rawDate ||
    a.image !== b.image ||
    a.type !== b.type ||
    (a.description ?? '') !== (b.description ?? '') ||
    (a.visibility ?? 'CoupleOnly') !== (b.visibility ?? 'CoupleOnly') ||
    Boolean(a.isFavorite) !== Boolean(b.isFavorite) ||
    (a.latitude ?? null) !== (b.latitude ?? null) ||
    (a.longitude ?? null) !== (b.longitude ?? null) ||
    a.coordinates.x !== b.coordinates.x ||
    a.coordinates.y !== b.coordinates.y
  ) {
    return true;
  }
  const imgsA = a.images ?? [];
  const imgsB = b.images ?? [];
  if (imgsA.length !== imgsB.length) return true;
  for (let i = 0; i < imgsA.length; i += 1) {
    if (
      imgsA[i].id !== imgsB[i].id ||
      imgsA[i].fileId !== imgsB[i].fileId ||
      imgsA[i].contentUrl !== imgsB[i].contentUrl
    ) {
      return true;
    }
  }
  return false;
}

interface MemoryMapScreenProps {
  couple: Couple;
  isDemoMode: boolean;
  isReadOnlyHistory: boolean;
  selectedCoupleId: string | null;
  currentUserId: string | null;
  contextGeneration: number;
  refreshNonce: number;
  visitedMemories: MemoryLocation[];
  setVisitedMemories: React.Dispatch<React.SetStateAction<MemoryLocation[]>>;
  onMemoriesChanged?: () => void;
  onAddMemoryClick: () => void;
  onEditMemoryClick: (memory: MemoryLocation) => void;
  onReportMemory?: (memoryId: string, title: string) => void;
}

export default function MemoryMapScreen({
  couple,
  isDemoMode,
  isReadOnlyHistory,
  selectedCoupleId,
  currentUserId,
  contextGeneration,
  refreshNonce,
  visitedMemories,
  setVisitedMemories,
  onMemoriesChanged,
  onAddMemoryClick,
  onEditMemoryClick,
  onReportMemory,
}: MemoryMapScreenProps) {
  const [activeSubTab, setActiveSubTab] = useState<'visited' | 'wishlist'>('visited');
  const [visibilityFilter, setVisibilityFilter] = useState<'All' | MemoryVisibility>('All');
  const [favoriteOnly, setFavoriteOnly] = useState(false);
  const [selectedMemory, setSelectedMemory] = useState<MemoryLocation | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  const [zoomLevel, setZoomLevel] = useState(1);

  const [serverMemories, setServerMemories] = useState<MemoryLocation[]>([]);
  const [memPage, setMemPage] = useState(1);
  const [memHasNext, setMemHasNext] = useState(false);
  const [memTotal, setMemTotal] = useState(0);
  const [isLoadingMore, setIsLoadingMore] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const memPageRef = useRef(memPage);
  memPageRef.current = memPage;
  const prevFilterSigRef = useRef<string | null>(null);
  const prevSearchRef = useRef(searchQuery);
  const loadSeqRef = useRef(0);
  const listAbortRef = useRef<AbortController | null>(null);
  const detailAbortRef = useRef<AbortController | null>(null);

  const canQueryServer = !isDemoMode && (couple.isConnected || isReadOnlyHistory);
  const canWrite = isDemoMode || (couple.isConnected && !isReadOnlyHistory);
  const contextKey = `mem-${contextGeneration}-${selectedCoupleId ?? 'active'}`;

  useEffect(() => {
    return () => {
      listAbortRef.current?.abort();
      detailAbortRef.current?.abort();
    };
  }, []);

  const loadMemories = async (
    pageCountToLoad = 1,
    appendPage = false,
    isCancelled: () => boolean = () => false,
  ) => {
    if (!canQueryServer) {
      listAbortRef.current?.abort();
      loadSeqRef.current += 1;
      memPageRef.current = 1;
      setServerMemories([]);
      setMemPage(1);
      setMemHasNext(false);
      setMemTotal(0);
      setIsLoading(false);
      setIsLoadingMore(false);
      return;
    }

    if (!appendPage) {
      listAbortRef.current?.abort();
    }
    const controller = new AbortController();
    listAbortRef.current = controller;
    const seq = ++loadSeqRef.current;

    const gen = sessionManager.getGeneration();
    if (appendPage) {
      setIsLoadingMore(true);
    } else {
      setIsLoading(true);
    }
    setError(null);
    try {
      const baseQuery = {
        pageSize: MEMORY_PAGE_SIZE,
        type: activeSubTab === 'wishlist' ? ('Wishlist' as const) : ('Visited' as const),
        visibility: visibilityFilter === 'All' ? undefined : visibilityFilter,
        isFavorite: favoriteOnly ? true : undefined,
        search: searchQuery.trim() || undefined,
        coupleId: selectedCoupleId ?? undefined,
        sortBy: 'memoryDate' as const,
        sortDirection: 'desc' as const,
      };

      if (appendPage) {
        const result = await memoriesApi.list(
          {
            ...baseQuery,
            pageNumber: pageCountToLoad,
          },
          controller.signal,
        );
        if (
          isCancelled() ||
          controller.signal.aborted ||
          seq !== loadSeqRef.current ||
          gen !== sessionManager.getGeneration()
        ) {
          return;
        }
        const adapted = result.items.map(adaptServerMemoryToView);
        setServerMemories((prev) => mergeUniqueMemoriesById(prev, adapted));
        memPageRef.current = result.pageNumber;
        setMemPage(result.pageNumber);
        setMemHasNext(result.hasNextPage);
        setMemTotal(result.totalItems);
        return;
      }

      const pages = Array.from({ length: Math.max(1, pageCountToLoad) }, (_, idx) => idx + 1);
      const results = await Promise.all(
        pages.map((p) => memoriesApi.list({ ...baseQuery, pageNumber: p }, controller.signal)),
      );
      if (
        isCancelled() ||
        controller.signal.aborted ||
        seq !== loadSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return;
      }

      let combined: MemoryLocation[] = [];
      for (const r of results) {
        combined = mergeUniqueMemoriesById(combined, r.items.map(adaptServerMemoryToView));
      }
      const last = results[results.length - 1];
      const nextPage = last?.pageNumber ?? 1;
      memPageRef.current = nextPage;
      setServerMemories(combined);
      setMemPage(nextPage);
      setMemHasNext(last?.hasNextPage ?? false);
      setMemTotal(last?.totalItems ?? combined.length);
    } catch (err) {
      if (
        isCancelled() ||
        controller.signal.aborted ||
        isAbortError(err) ||
        seq !== loadSeqRef.current ||
        gen !== sessionManager.getGeneration()
      ) {
        return;
      }
      setError(formatApiErrorMessage(err, 'Không thể tải danh sách kỷ niệm từ máy chủ.'));
    } finally {
      if (gen === sessionManager.getGeneration() && seq === loadSeqRef.current) {
        setIsLoading(false);
        setIsLoadingMore(false);
      }
    }
  };

  const latestLoadMemoriesRef = useRef(loadMemories);
  latestLoadMemoriesRef.current = loadMemories;

  useEffect(() => {
    listAbortRef.current?.abort();
    detailAbortRef.current?.abort();
    loadSeqRef.current += 1;
    memPageRef.current = 1;
    setSelectedMemory(null);
    setError(null);
    setServerMemories([]);
    setMemPage(1);
    setMemHasNext(false);
    setMemTotal(0);
    setIsLoading(false);
    setIsLoadingMore(false);
    prevFilterSigRef.current = null;
  }, [contextGeneration, selectedCoupleId]);

  useEffect(() => {
    if (!canQueryServer) return;

    const filterSig = `${activeSubTab}|${visibilityFilter}|${favoriteOnly}|${searchQuery}|${selectedCoupleId ?? ''}|${contextGeneration}`;
    const isFilterChanged = prevFilterSigRef.current !== filterSig;
    const isSearchTyping = prevSearchRef.current !== searchQuery;
    prevSearchRef.current = searchQuery;

    if (isFilterChanged) {
      listAbortRef.current?.abort();
      detailAbortRef.current?.abort();
      loadSeqRef.current += 1;
      memPageRef.current = 1;
      setSelectedMemory(null);
      setServerMemories([]);
      setMemPage(1);
      setMemHasNext(false);
      setMemTotal(0);
      setIsLoadingMore(false);
      setIsLoading(true);
    }

    const targetPages = isFilterChanged ? 1 : memPageRef.current;
    prevFilterSigRef.current = filterSig;

    let cancelled = false;
    let completed = false;

    const execute = async () => {
      await latestLoadMemoriesRef.current(targetPages, false, () => cancelled);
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
        if (!completed && prevFilterSigRef.current === filterSig) {
          prevFilterSigRef.current = null;
        }
      };
    }

    void execute();
    return () => {
      cancelled = true;
      if (!completed && prevFilterSigRef.current === filterSig) {
        prevFilterSigRef.current = null;
      }
    };
  }, [
    canQueryServer,
    activeSubTab,
    visibilityFilter,
    favoriteOnly,
    searchQuery,
    selectedCoupleId,
    contextGeneration,
    refreshNonce,
  ]);

  const displayedMemories = useMemo(() => {
    if (!isDemoMode) return serverMemories;
    const currentTab = visitedMemories.filter((m) => m.type === activeSubTab);
    const trimmed = searchQuery.trim().toLowerCase();
    return currentTab.filter((memory) => {
      if (favoriteOnly && !memory.isFavorite) return false;
      if (!trimmed) return true;
      return (
        memory.name.toLowerCase().includes(trimmed) ||
        memory.location.toLowerCase().includes(trimmed)
      );
    });
  }, [isDemoMode, serverMemories, visitedMemories, activeSubTab, searchQuery, favoriteOnly]);

  const isTabEmpty = displayedMemories.length === 0 && !searchQuery.trim() && !favoriteOnly && visibilityFilter === 'All';
  const isSearchEmpty = displayedMemories.length === 0 && !isTabEmpty;

  const handleSelectMemory = async (memory: MemoryLocation) => {
    setSelectedMemory(memory);
    if (isDemoMode) return;

    detailAbortRef.current?.abort();
    const controller = new AbortController();
    detailAbortRef.current = controller;

    const gen = sessionManager.getGeneration();
    try {
      const detail = await memoriesApi.getById(memory.id, controller.signal);
      if (controller.signal.aborted || gen !== sessionManager.getGeneration()) return;
      setSelectedMemory((current) =>
        current && current.id === memory.id ? adaptServerMemoryToView(detail) : current,
      );
    } catch (err) {
      if (controller.signal.aborted || isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải chi tiết kỷ niệm.'));
    }
  };

  useEffect(() => {
    if (!selectedMemory) return;
    const match = displayedMemories.find((m) => m.id === selectedMemory.id);
    if (!match) {
      setSelectedMemory(null);
      return;
    }
    if (hasMemoryViewChanged(selectedMemory, match)) {
      setSelectedMemory(match);
    }
  }, [displayedMemories, selectedMemory]);

  const handleTabChange = (tab: 'visited' | 'wishlist') => {
    if (tab === activeSubTab) return;
    listAbortRef.current?.abort();
    detailAbortRef.current?.abort();
    loadSeqRef.current += 1;
    memPageRef.current = 1;
    setActiveSubTab(tab);
    setSelectedMemory(null);
    if (!isDemoMode) {
      setServerMemories([]);
      setMemPage(1);
      setMemHasNext(false);
      setMemTotal(0);
      setIsLoadingMore(false);
    }
  };

  const handleToggleFavorite = async (memory: MemoryLocation, e: React.MouseEvent) => {
    e.stopPropagation();
    if (!canWrite) return;

    if (isDemoMode) {
      const nextFavorite = !memory.isFavorite;
      setVisitedMemories((prev) =>
        prev.map((m) => (m.id === memory.id ? { ...m, isFavorite: nextFavorite } : m)),
      );
      if (selectedMemory?.id === memory.id) {
        setSelectedMemory((prev) => (prev ? { ...prev, isFavorite: nextFavorite } : prev));
      }
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      const updated = await memoriesApi.toggleFavorite(memory.id);
      if (gen !== sessionManager.getGeneration()) return;
      const adapted = adaptServerMemoryToView(updated);
      setServerMemories((prev) => prev.map((m) => (m.id === adapted.id ? adapted : m)));
      if (selectedMemory?.id === adapted.id) {
        setSelectedMemory(adapted);
      }
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể cập nhật trạng thái yêu thích.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleDeleteMemory = async (memory: MemoryLocation) => {
    if (!canWrite || isDemoMode) return;
    if (!window.confirm(`Xóa kỷ niệm "${memory.name}"?`)) return;

    const gen = sessionManager.getGeneration();
    setIsMutating(true);
    setError(null);
    try {
      await memoriesApi.delete(memory.id);
      if (gen !== sessionManager.getGeneration()) return;
      setSelectedMemory(null);
      await loadMemories(memPageRef.current, false);
      onMemoriesChanged?.();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể xóa kỷ niệm.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsMutating(false);
      }
    }
  };

  const handleZoomIn = () => setZoomLevel((prev) => Math.min(prev + 0.2, 1.8));
  const handleZoomOut = () => setZoomLevel((prev) => Math.max(prev - 0.2, 0.8));

  const isSelectedVisible = Boolean(
    selectedMemory && displayedMemories.some((m) => m.id === selectedMemory.id),
  );

  if (!isDemoMode && !couple.isConnected && !isReadOnlyHistory) {
    return (
      <div className="max-w-3xl mx-auto my-12 rounded-3xl bg-white p-10 text-center shadow-md border border-primary-container/30 space-y-3">
        <MapPin className="w-10 h-10 text-primary/40 mx-auto" />
        <h2 className="font-headline text-2xl font-bold text-primary">Bản đồ Kỷ niệm</h2>
        <p className="font-body text-sm text-on-surface-variant">
          Bạn chưa ghép đôi. Hãy ghép đôi để tạo kỷ niệm mới hoặc chọn một cặp đôi cũ trong Lịch sử để xem lại.
        </p>
      </div>
    );
  }

  return (
    <div className="flex-grow">
      {/* Top Header */}
      <header className="flex flex-wrap justify-between items-center gap-4 w-full py-6 mb-6 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Bản đồ Kỷ niệm</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">
            Bản đồ ghi dấu bước chân và những giấc mơ đi chung của tụi mình
          </p>
        </div>

        {!isDemoMode && (
          <div className="flex flex-wrap items-center gap-2">
            <select
              value={visibilityFilter}
              onChange={(e) => setVisibilityFilter(e.target.value as 'All' | MemoryVisibility)}
              className="rounded-full border border-outline-variant bg-white px-3.5 py-2 text-xs font-bold text-on-surface outline-none focus:border-primary"
            >
              <option value="All">Mọi quyền hiển thị</option>
              <option value="CoupleOnly">CoupleOnly (Chung)</option>
              <option value="Private">Private (Chỉ mình tôi)</option>
            </select>

            <button
              type="button"
              onClick={() => setFavoriteOnly((prev) => !prev)}
              className={`inline-flex items-center gap-1 rounded-full border px-3.5 py-2 text-xs font-bold cursor-pointer ${
                favoriteOnly
                  ? 'bg-primary text-on-primary border-primary'
                  : 'bg-white text-on-surface-variant border-outline-variant'
              }`}
            >
              <Heart className={`w-3.5 h-3.5 ${favoriteOnly ? 'fill-current' : ''}`} />
              Yêu thích
            </button>

            <button
              type="button"
              onClick={() => void loadMemories(memPage, false)}
              disabled={isLoading}
              className="inline-flex items-center gap-1 rounded-full border border-outline-variant bg-white px-3 py-2 text-xs font-bold text-primary hover:bg-primary-container/25 cursor-pointer"
            >
              <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
            </button>
          </div>
        )}
      </header>

      {error && (
        <div className="max-w-7xl mx-auto mb-4 rounded-2xl bg-error-container px-4 py-3 text-xs font-semibold text-on-error-container">
          {error}
        </div>
      )}

      {/* Grid Layout: Left Map, Right Feed */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 lg:gap-8 max-w-7xl mx-auto lg:h-[620px]">
        {/* LEFT CANVAS: MAP AREA (8 Columns) */}
        <div className="lg:col-span-8 relative bg-surface-container-low rounded-3xl overflow-hidden shadow-md flex flex-col border border-outline-variant/30 h-[420px] sm:h-[480px] lg:h-full">
          {/* MAP STATE TABS Overlay */}
          <div className="absolute top-4 left-4 z-20 flex bg-white/70 backdrop-blur-md p-1.5 rounded-full shadow-md border border-white/40">
            <button
              id="tab-visited"
              onClick={() => handleTabChange('visited')}
              className={`px-6 py-2 rounded-full font-body text-xs font-bold transition-all duration-300 cursor-pointer ${
                activeSubTab === 'visited'
                  ? 'bg-primary text-on-primary shadow-sm'
                  : 'text-on-surface-variant hover:bg-white/40'
              }`}
            >
              Đã đi 🎉
            </button>
            <button
              id="tab-wishlist"
              onClick={() => handleTabChange('wishlist')}
              className={`px-6 py-2 rounded-full font-body text-xs font-bold transition-all duration-300 cursor-pointer ${
                activeSubTab === 'wishlist'
                  ? 'bg-secondary text-on-secondary shadow-sm'
                  : 'text-on-surface-variant hover:bg-white/40'
              }`}
            >
              Muốn đi ⭐
            </button>
          </div>

          {/* ZOOM CONTROLS Overlay */}
          <div className="absolute right-4 top-4 z-20 flex flex-col space-y-2">
            <button
              onClick={handleZoomIn}
              className="w-10 h-10 bg-white/90 backdrop-blur-sm rounded-full shadow-md flex items-center justify-center text-primary hover:bg-white active:scale-95 transition-all cursor-pointer border border-outline-variant/10"
            >
              <Plus className="w-5 h-5" />
            </button>
            <button
              onClick={handleZoomOut}
              className="w-10 h-10 bg-white/90 backdrop-blur-sm rounded-full shadow-md flex items-center justify-center text-primary hover:bg-white active:scale-95 transition-all cursor-pointer border border-outline-variant/10"
            >
              <Minus className="w-5 h-5" />
            </button>
          </div>

          {/* CUSTOM VECTOR MAP CANVAS */}
          <div className="flex-1 w-full relative bg-[#eef1e6] map-texture overflow-hidden">
            <div
              className="absolute inset-0 opacity-45 transition-transform duration-500"
              style={{ transform: `scale(${zoomLevel})` }}
            >
              <svg height="100%" width="100%" viewBox="0 0 800 600" preserveAspectRatio="none">
                <path d="M0,120 Q120,80 250,180 T500,90 T800,160 V600 H0 Z" fill="#d8e2dc" />
                <path d="M0,420 Q180,360 380,450 T800,390 V600 H0 Z" fill="#c9d5b1" />
                <circle cx="200" cy="150" r="4" fill="#a7b89d" opacity="0.5" />
                <circle cx="450" cy="300" r="6" fill="#a7b89d" opacity="0.3" />
                <circle cx="650" cy="120" r="5" fill="#a7b89d" opacity="0.4" />
              </svg>
            </div>

            {isLoading && displayedMemories.length === 0 ? (
              <div className="absolute inset-0 flex items-center justify-center pointer-events-none z-10 p-4">
                <div className="bg-white/85 backdrop-blur-md px-6 py-4 rounded-2xl shadow-md flex items-center gap-2 text-xs font-semibold text-primary">
                  <Loader2 className="w-4 h-4 animate-spin" />
                  Đang tải bản đồ kỷ niệm...
                </div>
              </div>
            ) : isTabEmpty ? (
              <div className="absolute inset-0 flex items-center justify-center pointer-events-none z-10 p-4">
                <div className="bg-white/85 backdrop-blur-md px-6 py-4 rounded-2xl shadow-md border border-primary-container/30 text-center max-w-xs">
                  <MapPin className="w-8 h-8 text-primary/40 mx-auto mb-2" />
                  <p className="font-body text-xs font-semibold text-on-surface-variant">
                    Hãy thêm địa điểm vào hành trình của bạn nhé.
                  </p>
                </div>
              </div>
            ) : null}

            {/* INTERACTIVE MARKERS LAYER */}
            <div
              className="absolute inset-0 z-10 transition-all duration-500"
              style={{ transform: `scale(${zoomLevel})` }}
            >
              {displayedMemories.map((memory) => {
                const isSelected = selectedMemory?.id === memory.id;
                return (
                  <div
                    key={memory.id}
                    className="absolute group cursor-pointer transition-all duration-300"
                    style={{
                      top: `${memory.coordinates.y}%`,
                      left: `${memory.coordinates.x}%`,
                      transform: 'translate(-50%, -50%)',
                    }}
                    onClick={() => void handleSelectMemory(memory)}
                  >
                    <div className="relative">
                      <div
                        className={`p-1.5 rounded-full shadow-xl transition-all ${
                          isSelected
                            ? 'bg-primary text-white scale-125 ring-4 ring-primary-container'
                            : 'bg-white text-primary hover:bg-primary-container hover:text-on-primary-container scale-100 hover:scale-110'
                        }`}
                      >
                        <Heart className="w-5 h-5 fill-current text-current heart-pulse" />
                      </div>

                      <div className="absolute -bottom-10 left-1/2 -translate-x-1/2 bg-white px-3 py-1.5 rounded-full shadow-lg text-xs font-bold text-on-surface whitespace-nowrap opacity-0 group-hover:opacity-100 pointer-events-none transition-opacity duration-300 border border-outline-variant/30 flex items-center gap-1">
                        <MapPin className="w-3 h-3 text-primary shrink-0" />
                        {memory.name}
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>

            {/* PIN MEMORY DETAIL OVERLAY WINDOW */}
            {isSelectedVisible && selectedMemory && (
              <div className="absolute bottom-20 left-4 right-4 md:left-6 md:right-6 bg-white/95 backdrop-blur-md p-5 rounded-2xl shadow-2xl z-30 border border-primary-container/40 flex flex-col md:flex-row gap-4 max-w-2xl mx-auto transform animate-in fade-in slide-in-from-bottom-5">
                <div className="w-full md:w-44 space-y-2 shrink-0">
                  <div className="w-full h-28 rounded-xl overflow-hidden bg-surface-container">
                    <AuthImage
                      className="w-full h-full object-cover"
                      src={selectedMemory.image}
                      fallbackSrc={isDemoMode ? 'https://images.unsplash.com/photo-1518199266791-5375a83190b7?q=80&w=600&auto=format&fit=cover' : undefined}
                      fallbackLabel="Chưa có ảnh"
                      alt={selectedMemory.name}
                      contextKey={contextKey}
                    />
                  </div>
                  {!isDemoMode && (selectedMemory.images?.length ?? 0) > 1 && (
                    <div className="flex gap-1.5 overflow-x-auto pb-1">
                      {selectedMemory.images!.slice(1, 5).map((img) => (
                        <AuthImage
                          key={img.id}
                          src={img.contentUrl}
                          alt={img.originalFileName}
                          className="w-9 h-9 rounded-lg object-cover border border-outline-variant/30 shrink-0"
                          contextKey={contextKey}
                        />
                      ))}
                    </div>
                  )}
                </div>

                <div className="flex-grow flex flex-col justify-between min-w-0">
                  <div>
                    <div className="flex justify-between items-start gap-2">
                      <div className="min-w-0">
                        <h4 className="font-headline text-lg font-bold text-primary truncate">
                          {selectedMemory.name}
                        </h4>
                        {!isDemoMode && (
                          <span className="inline-flex items-center gap-1 text-[10px] font-bold text-secondary">
                            {selectedMemory.visibility === 'Private' && <Lock className="w-3 h-3" />}
                            {selectedMemory.visibility === 'Private' ? 'Private (Chỉ mình tôi)' : 'CoupleOnly'}
                          </span>
                        )}
                      </div>
                      <button
                        type="button"
                        disabled={!canWrite || isMutating}
                        onClick={(e) => void handleToggleFavorite(selectedMemory, e)}
                        className="text-primary hover:scale-110 transition-transform cursor-pointer shrink-0 disabled:opacity-40 disabled:cursor-not-allowed"
                        title={!canWrite ? 'Chế độ chỉ đọc' : 'Yêu thích'}
                      >
                        <Heart className={`w-5 h-5 ${selectedMemory.isFavorite ? 'fill-primary' : ''}`} />
                      </button>
                    </div>
                    <p className="font-body text-xs text-on-surface-variant font-bold flex items-center gap-1 mt-1">
                      <MapPin className="w-3.5 h-3.5 text-primary shrink-0" /> {selectedMemory.location}
                    </p>
                    {!isDemoMode && (
                      <p className="font-body text-[11px] text-on-surface-variant/80 font-semibold mt-0.5">
                        GPS: {formatMemoryGpsLabel(selectedMemory.latitude, selectedMemory.longitude)}
                      </p>
                    )}
                    <p className="font-body text-xs text-on-surface-variant line-clamp-2 italic mt-1.5">
                      "{selectedMemory.description || 'Nơi lưu giữ kỉ niệm hạnh phúc bên nhau của chúng mình.'}"
                    </p>
                  </div>

                  <div className="flex flex-wrap justify-between items-center gap-2 mt-3 pt-2 border-t border-outline-variant/20">
                    <span className="font-body text-[10px] font-bold text-primary/70 uppercase tracking-widest flex items-center gap-1">
                      <Calendar className="w-3 h-3" /> {selectedMemory.date}
                    </span>

                    <div className="flex items-center gap-2">
                      {!isDemoMode &&
                        canWrite &&
                        (selectedMemory.visibility === 'CoupleOnly' ||
                          selectedMemory.createdByUserId === currentUserId) && (
                          <>
                            <button
                              type="button"
                              onClick={() => onEditMemoryClick(selectedMemory)}
                              className="inline-flex items-center gap-1 rounded-full border border-outline-variant px-2.5 py-1 text-[11px] font-bold text-primary hover:bg-primary-container/30 cursor-pointer"
                            >
                              <Pencil className="w-3 h-3" /> Sửa
                            </button>
                            <button
                              type="button"
                              disabled={isMutating}
                              onClick={() => void handleDeleteMemory(selectedMemory)}
                              className="inline-flex items-center gap-1 rounded-full border border-error/30 px-2.5 py-1 text-[11px] font-bold text-error hover:bg-error-container/30 cursor-pointer"
                            >
                              <Trash2 className="w-3 h-3" /> Xóa
                            </button>
                          </>
                        )}
                      {!isDemoMode && onReportMemory && (
                        <button
                          type="button"
                          onClick={() => onReportMemory(selectedMemory.id, selectedMemory.name)}
                          className="inline-flex items-center gap-1 rounded-full border border-outline-variant/60 px-2.5 py-1 text-[11px] font-bold text-on-surface-variant hover:text-rose-600 hover:border-rose-300 cursor-pointer"
                          title="Báo cáo nội dung vi phạm"
                        >
                          <Flag className="w-3 h-3" /> Báo cáo
                        </button>
                      )}
                      <button
                        type="button"
                        onClick={() => setSelectedMemory(null)}
                        className="font-body text-xs font-bold text-on-surface-variant hover:text-primary cursor-pointer"
                      >
                        Đóng
                      </button>
                    </div>
                  </div>
                </div>
              </div>
            )}

            {/* MAP SEARCH BAR FLOATING Overlay */}
            <div className="absolute bottom-6 left-1/2 -translate-x-1/2 w-[85%] max-w-md z-20">
              <div className="bg-white/95 backdrop-blur-md rounded-full px-5 py-3.5 flex items-center shadow-xl border border-primary-container">
                <Search className="w-5 h-5 text-primary mr-3 shrink-0" />
                <input
                  type="text"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder="Tìm kiếm địa điểm kỷ niệm..."
                  className="bg-transparent border-none focus:ring-0 focus:outline-none w-full text-sm font-body font-semibold placeholder:text-on-surface-variant/40"
                />
                <Compass className="w-5 h-5 text-on-surface-variant/40 hover:text-primary cursor-pointer shrink-0 ml-2" />
              </div>
            </div>
          </div>
        </div>

        {/* RIGHT COLUMN: SPOT JOURNAL / RECENT LIST (4 Columns) */}
        <div className="lg:col-span-4 flex flex-col lg:h-full lg:overflow-hidden space-y-4">
          <div className="flex items-center justify-between shrink-0">
            <h3 className="font-headline text-xl font-bold text-primary">
              Danh sách (
              {!isDemoMode && memTotal > displayedMemories.length
                ? `${displayedMemories.length}/${memTotal}`
                : displayedMemories.length}
              )
            </h3>
            <span className="font-body text-xs font-semibold text-on-surface-variant/70 uppercase tracking-widest">
              {activeSubTab === 'visited' ? 'Đã đi' : 'Muốn đi'}
            </span>
          </div>

          <div className="max-h-[420px] lg:max-h-none lg:flex-1 overflow-y-auto custom-scrollbar pr-1 space-y-3">
            {displayedMemories.length > 0 ? (
              <>
                {displayedMemories.map((spot) => (
                  <div
                    key={spot.id}
                    onClick={() => void handleSelectMemory(spot)}
                    className={`bg-white p-3.5 rounded-2xl shadow-sm border transition-all cursor-pointer group flex gap-3 ${
                      selectedMemory?.id === spot.id
                        ? 'border-primary ring-2 ring-primary-container bg-primary-container/5'
                        : 'border-outline-variant/30 hover:border-primary/45'
                    }`}
                  >
                    <div className="w-16 h-16 rounded-xl overflow-hidden bg-surface-container shrink-0">
                      <AuthImage
                        className="w-full h-full object-cover filter saturate-90 group-hover:scale-105 transition-transform"
                        src={spot.image}
                        fallbackSrc={isDemoMode ? 'https://images.unsplash.com/photo-1518199266791-5375a83190b7?q=80&w=600&auto=format&fit=cover' : undefined}
                        fallbackLabel="Ảnh"
                        alt={spot.name}
                        contextKey={contextKey}
                      />
                    </div>
                    <div className="flex-1 min-w-0 flex flex-col justify-between">
                      <div>
                        <div className="flex items-center gap-1">
                          <h4 className="font-headline text-sm font-bold text-on-surface truncate group-hover:text-primary transition-colors">
                            {spot.name}
                          </h4>
                          {!isDemoMode && spot.visibility === 'Private' && (
                            <Lock className="w-3 h-3 text-tertiary shrink-0" />
                          )}
                        </div>
                        <p className="font-body text-[10px] text-on-surface-variant font-bold flex items-center gap-0.5 mt-0.5 truncate">
                          <MapPin className="w-3.5 h-3.5 text-primary shrink-0" /> {spot.location}
                        </p>
                        {!isDemoMode && (
                          <p className="font-body text-[10px] text-on-surface-variant/70 truncate">
                            GPS: {formatMemoryGpsLabel(spot.latitude, spot.longitude)}
                          </p>
                        )}
                      </div>
                      <div className="flex justify-between items-center mt-1">
                        <span className="text-[9px] uppercase tracking-wider font-bold text-primary/60">
                          {spot.date}
                        </span>
                        <button
                          type="button"
                          disabled={!canWrite || isMutating}
                          onClick={(e) => void handleToggleFavorite(spot, e)}
                          className="text-primary/70 hover:text-primary p-0.5 cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed"
                        >
                          <Heart className={`w-3.5 h-3.5 ${spot.isFavorite ? 'fill-primary text-primary' : ''}`} />
                        </button>
                      </div>
                    </div>
                  </div>
                ))}

                {!isDemoMode && memHasNext && (
                  <button
                    type="button"
                    disabled={isLoading || isLoadingMore}
                    onClick={() => void loadMemories(memPage + 1, true)}
                    className="w-full rounded-full border border-outline-variant bg-white py-2.5 text-xs font-bold text-primary hover:bg-primary-container/20 disabled:opacity-50 cursor-pointer"
                  >
                    {isLoadingMore
                      ? 'Đang tải thêm...'
                      : `Xem thêm kỷ niệm (${displayedMemories.length}/${memTotal})`}
                  </button>
                )}
              </>
            ) : !isDemoMode && isLoading ? (
              <div className="rounded-2xl border border-outline-variant/25 bg-white/50 p-8 flex items-center justify-center gap-2 text-xs font-semibold text-on-surface-variant">
                <RefreshCw className="w-4 h-4 animate-spin text-primary" />
                <span>Đang tải danh sách kỷ niệm...</span>
              </div>
            ) : isTabEmpty ? (
              <div className="border-2 border-dashed border-primary/20 rounded-2xl p-8 flex flex-col items-center justify-center text-center opacity-70 bg-white/30">
                <MapPinPlus className="w-10 h-10 text-primary/30 mb-3" />
                <p className="font-body text-xs font-semibold text-on-surface-variant">
                  Hãy thêm địa điểm vào hành trình của bạn nhé.
                </p>
              </div>
            ) : isSearchEmpty ? (
              <div className="border-2 border-dashed border-outline-variant/30 rounded-2xl p-8 flex flex-col items-center justify-center text-center bg-white/30">
                <Search className="w-10 h-10 text-on-surface-variant/30 mb-3" />
                <p className="font-body text-xs font-semibold text-on-surface-variant">
                  Không tìm thấy địa điểm nào phù hợp với bộ lọc hiện tại.
                </p>
              </div>
            ) : null}
          </div>

          {/* ADD NEW MEMORY BUTTON AT BOTTOM */}
          <button
            type="button"
            disabled={!canWrite}
            onClick={onAddMemoryClick}
            className="w-full bg-secondary-container hover:bg-secondary-container/90 disabled:opacity-45 disabled:cursor-not-allowed text-on-secondary-container font-body text-sm font-bold py-4 rounded-2xl shadow-sm hover:shadow flex items-center justify-center gap-2 active:scale-95 transition-all cursor-pointer shrink-0 border border-secondary/15"
          >
            <MapPinPlus className="w-4 h-4" />
            <span>{canWrite ? 'Thêm địa điểm kỷ niệm mới' : 'Chế độ chỉ đọc (Lịch sử)'}</span>
          </button>
        </div>
      </div>
    </div>
  );
}
