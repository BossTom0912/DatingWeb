import React from 'react';
import { ImageOff } from 'lucide-react';
import { useAuthBlobUrl } from '../hooks/useAuthBlobUrl';

interface AuthImageProps {
  src?: string | null;
  alt: string;
  className?: string;
  fallbackSrc?: string;
  fallbackLabel?: string;
  contextKey?: string;
}

export default function AuthImage({
  src,
  alt,
  className = '',
  fallbackSrc,
  fallbackLabel,
  contextKey,
}: AuthImageProps) {
  const { resolvedSrc, isLoading, hasError } = useAuthBlobUrl(src, contextKey);

  if (isLoading) {
    return (
      <div
        className={`flex items-center justify-center bg-surface-container animate-pulse text-on-surface-variant/40 ${className}`}
        aria-label={`Đang tải ${alt}`}
      />
    );
  }

  if (resolvedSrc && !hasError) {
    return <img src={resolvedSrc} alt={alt} className={className} />;
  }

  if (!src && fallbackSrc) {
    return <img src={fallbackSrc} alt={alt} className={className} />;
  }

  return (
    <div
      className={`flex flex-col items-center justify-center bg-surface-container-low text-on-surface-variant/50 p-2 text-center ${className}`}
      title={hasError ? 'Không thể tải ảnh riêng tư' : alt}
    >
      <ImageOff className="w-5 h-5 shrink-0" />
      {fallbackLabel ? (
        <span className="mt-1 text-[10px] font-semibold leading-tight">{fallbackLabel}</span>
      ) : null}
    </div>
  );
}
