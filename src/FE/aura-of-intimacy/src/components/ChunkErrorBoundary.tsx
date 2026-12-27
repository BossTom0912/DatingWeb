import React, { Component, ErrorInfo, ReactNode } from 'react';
import { AlertTriangle, RefreshCw, RotateCcw, WifiOff } from 'lucide-react';

export interface ChunkErrorBoundaryProps {
  children: ReactNode;
  /** Changing this key clears an existing error state (e.g. when switching tab or workspace). */
  resetKey?: string | number;
  /** Fullscreen for top-level consoles/landing, embedded for in-app tabs, modal for lazy overlays. */
  variant?: 'fullscreen' | 'embedded' | 'modal';
  /** Short Vietnamese label describing the section that failed to load. */
  sectionLabel?: string;
  /** Called when the user clicks "Thử lại", when resetKey clears a previous error, or on unmount while errored. */
  onRetry?: () => void;
  /** Optional escape action for fullscreen/modal fallbacks (e.g. back to User App, logout, or close modal). */
  onEscape?: () => void;
  /** Label for the optional escape button. */
  escapeLabel?: string;
}

interface ChunkErrorBoundaryState {
  hasError: boolean;
  error: Error | null;
  prevResetKey: string | number | undefined;
}

const CHUNK_ERROR_PATTERNS: RegExp[] = [
  /Loading (CSS )?chunk .+ failed/i,
  /Failed to fetch dynamically imported module/i,
  /Importing a module script failed/i,
  /error loading dynamically imported module/i,
  /Unable to preload CSS/i,
  /Failed to load module script/i,
];

export function isChunkLoadError(error: unknown): boolean {
  if (!error) return false;
  if (typeof error === 'object' && 'name' in error && (error as { name?: unknown }).name === 'ChunkLoadError') {
    return true;
  }
  const message =
    typeof error === 'string'
      ? error
      : error instanceof Error
        ? error.message
        : typeof error === 'object' && 'message' in error
          ? String((error as { message?: unknown }).message ?? '')
          : '';
  return CHUNK_ERROR_PATTERNS.some((pattern) => pattern.test(message));
}

export default class ChunkErrorBoundary extends Component<ChunkErrorBoundaryProps, ChunkErrorBoundaryState> {
  private skipNextAutoResetCallback = false;

  state: ChunkErrorBoundaryState = {
    hasError: false,
    error: null,
    prevResetKey: this.props.resetKey,
  };

  static getDerivedStateFromError(error: Error): Partial<ChunkErrorBoundaryState> {
    return { hasError: true, error };
  }

  static getDerivedStateFromProps(
    props: ChunkErrorBoundaryProps,
    state: ChunkErrorBoundaryState,
  ): Partial<ChunkErrorBoundaryState> | null {
    if (props.resetKey !== state.prevResetKey) {
      if (state.hasError) {
        return {
          hasError: false,
          error: null,
          prevResetKey: props.resetKey,
        };
      }
      return { prevResetKey: props.resetKey };
    }
    return null;
  }

  componentDidCatch(error: Error, errorInfo: ErrorInfo) {
    console.error('[ChunkErrorBoundary]', error, errorInfo);
  }

  componentDidUpdate(prevProps: ChunkErrorBoundaryProps, prevState: ChunkErrorBoundaryState) {
    if (prevState.hasError && !this.state.hasError) {
      if (this.skipNextAutoResetCallback) {
        this.skipNextAutoResetCallback = false;
        return;
      }
      // Reset failed lazy wrapper for the section that previously errored when resetKey changed.
      prevProps.onRetry?.();
    }
  }

  componentWillUnmount() {
    if (this.state.hasError) {
      this.props.onRetry?.();
    }
  }

  private handleRetry = () => {
    this.skipNextAutoResetCallback = true;
    this.props.onRetry?.();
    this.setState({ hasError: false, error: null });
  };

  private handleReloadPage = () => {
    if (typeof window !== 'undefined') {
      window.location.reload();
    }
  };

  render() {
    if (!this.state.hasError) {
      return this.props.children;
    }

    const { variant = 'embedded', sectionLabel = 'màn hình này', onEscape, escapeLabel } = this.props;
    const isChunkError = isChunkLoadError(this.state.error);
    const isFullscreen = variant === 'fullscreen';
    const isModal = variant === 'modal';

    const containerClass = isFullscreen
      ? 'min-h-screen bg-background flex items-center justify-center p-6 font-body'
      : isModal
        ? 'fixed inset-0 z-[60] bg-black/35 backdrop-blur-[2px] flex items-center justify-center p-6 font-body'
        : 'min-h-[60vh] flex items-center justify-center p-6 font-body';

    const cardClass = isFullscreen || isModal
      ? 'w-full max-w-md rounded-3xl border border-outline-variant/40 bg-white p-8 shadow-xl text-center space-y-5'
      : 'w-full max-w-md rounded-3xl border border-outline-variant/40 bg-white/95 p-8 shadow-md text-center space-y-5';

    return (
      <div className={containerClass} role="alert" aria-live="assertive">
        <div className={cardClass}>
          <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-full bg-primary-container/60 text-primary">
            {isChunkError ? <WifiOff className="h-7 w-7" /> : <AlertTriangle className="h-7 w-7 text-error" />}
          </div>

          <div className="space-y-2">
            <h2 className="font-headline text-2xl font-bold text-primary">
              {isChunkError ? `Không thể tải ${sectionLabel}` : 'Đã xảy ra sự cố hiển thị'}
            </h2>
            <p className="text-sm leading-relaxed text-on-surface-variant">
              {isChunkError
                ? 'Kết nối mạng có thể đang bị gián đoạn hoặc ứng dụng vừa được cập nhật phiên bản mới. Dữ liệu và phiên đăng nhập của bạn vẫn an toàn.'
                : `Rất tiếc, ${sectionLabel} gặp lỗi trong quá trình hiển thị. Bạn có thể thử tải lại phần này hoặc tải lại toàn bộ trang.`}
            </p>
          </div>

          {this.state.error?.message && (
            <details className="rounded-xl border border-outline-variant/30 bg-surface-container-low/50 text-left">
              <summary className="cursor-pointer select-none px-4 py-2 text-[11px] font-bold text-on-surface-variant hover:text-primary">
                Chi tiết kỹ thuật
              </summary>
              <p className="border-t border-outline-variant/20 bg-error-container/40 px-4 py-2.5 text-[11px] font-mono text-on-error-container rounded-b-xl break-words">
                {this.state.error.message}
              </p>
            </details>
          )}

          <div className="flex flex-col sm:flex-row gap-2.5 pt-1">
            <button
              type="button"
              onClick={this.handleReloadPage}
              className="flex-1 inline-flex items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 text-xs font-bold text-on-primary shadow-md hover:bg-primary/90 transition-colors cursor-pointer"
            >
              <RefreshCw className="h-4 w-4" />
              <span>Tải lại trang</span>
            </button>
            <button
              type="button"
              onClick={this.handleRetry}
              className="flex-1 inline-flex items-center justify-center gap-2 rounded-full border border-outline-variant bg-white px-5 py-3 text-xs font-bold text-on-surface-variant hover:text-primary hover:border-primary/40 transition-colors cursor-pointer"
            >
              <RotateCcw className="h-4 w-4" />
              <span>Thử lại</span>
            </button>
          </div>

          {(isFullscreen || isModal) && onEscape && escapeLabel && (
            <div className="pt-1">
              <button
                type="button"
                onClick={onEscape}
                className="text-xs font-semibold text-on-surface-variant hover:text-primary underline underline-offset-4 transition-colors cursor-pointer"
              >
                {escapeLabel}
              </button>
            </div>
          )}
        </div>
      </div>
    );
  }
}
