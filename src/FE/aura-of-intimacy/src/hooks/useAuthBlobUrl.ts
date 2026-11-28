import { useEffect, useState } from 'react';
import { apiFetchAuthenticatedBlob, isPrivateApiFileUrl } from '../api/client';
import { sessionManager } from '../api/sessionManager';

export interface AuthImageState {
  resolvedSrc: string | null;
  isLoading: boolean;
  hasError: boolean;
}

/**
 * Fetches private `/api/files/{id}/content` images with Bearer authorization into an
 * in-memory `blob:` URL, automatically revoking object URLs on unmount, src change,
 * or context/user/couple generation change.
 */
export function useAuthBlobUrl(src?: string | null, contextKey?: string): AuthImageState {
  const [state, setState] = useState<AuthImageState>(() => ({
    resolvedSrc: src && !isPrivateApiFileUrl(src) ? src : null,
    isLoading: Boolean(src && isPrivateApiFileUrl(src)),
    hasError: false,
  }));

  useEffect(() => {
    const trimmed = src?.trim() ?? '';
    if (!trimmed) {
      setState({ resolvedSrc: null, isLoading: false, hasError: false });
      return;
    }

    if (!isPrivateApiFileUrl(trimmed)) {
      setState({ resolvedSrc: trimmed, isLoading: false, hasError: false });
      return;
    }

    const generation = sessionManager.getGeneration();
    const slot = sessionManager.acquireBlobSlot(trimmed, generation, async () => {
      const blob = await apiFetchAuthenticatedBlob(trimmed, generation);
      return URL.createObjectURL(blob);
    });

    if (slot.cachedUrl) {
      setState({ resolvedSrc: slot.cachedUrl, isLoading: false, hasError: false });
      return () => {
        slot.release();
      };
    }

    let cancelled = false;
    setState({ resolvedSrc: null, isLoading: true, hasError: false });

    slot.promise
      ?.then((blobUrl) => {
        if (cancelled || generation !== sessionManager.getGeneration()) return;
        setState({ resolvedSrc: blobUrl, isLoading: false, hasError: false });
      })
      .catch((err) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        if (cancelled || generation !== sessionManager.getGeneration()) return;
        setState({ resolvedSrc: null, isLoading: false, hasError: true });
      });

    return () => {
      cancelled = true;
      slot.release();
    };
  }, [src, contextKey]);

  return state;
}
