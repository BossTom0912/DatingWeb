import {
  ApiRequestError,
  CoupleDetailResponse,
  CurrentCoupleResponse,
  CurrentProfileResponse,
  DatePlanStatus,
  MemoryDetailResponse,
  MemorySummaryResponse,
} from './types';
import { Couple, MemoryLocation } from '../types';
import { formatDateOnlyDisplay, formatUtcDateTime } from '../utils/dateTime';

export const DEFAULT_USER_AVATAR_FALLBACK =
  'https://images.unsplash.com/photo-1534528741775-53994a69daeb?q=80&w=200&auto=format&fit=cover';
export const DEFAULT_PARTNER_AVATAR_FALLBACK =
  'https://images.unsplash.com/photo-1507003211169-0a1dd7228f2d?q=80&w=200&auto=format&fit=cover';

export function formatApiErrorMessage(error: unknown, fallback: string): string {
  if (error instanceof ApiRequestError) {
    if (error.code === 'COUPLE_DISCONNECTION_COOLDOWN_ACTIVE' && error.details?.nextAllowedAt) {
      const nextTime = formatUtcDateTime(String(error.details.nextAllowedAt));
      return `[${error.code}] Bạn đang trong thời gian chờ sau lần từ chối trước. Có thể gửi lại sau: ${nextTime}.`;
    }
    return `[${error.code}] ${error.message}`;
  }
  if (error instanceof DOMException && error.name === 'AbortError') {
    return '';
  }
  if (error instanceof Error && error.message) {
    return error.message;
  }
  return `[UI_UNEXPECTED_ERROR] ${fallback}`;
}

export function isAbortError(error: unknown): boolean {
  return error instanceof DOMException && error.name === 'AbortError';
}

/**
 * Deterministic visual pin placement on the artistic SVG map canvas.
 * IMPORTANT (D03): When real GPS is missing, we NEVER fabricate lat/lon; we only derive
 * visual percentage placement on the decorative map from the memory ID.
 */
export function deriveMapPinCoordinates(
  id: string,
  latitude?: number | null,
  longitude?: number | null,
): { x: number; y: number } {
  if (
    typeof latitude === 'number' &&
    typeof longitude === 'number' &&
    Number.isFinite(latitude) &&
    Number.isFinite(longitude)
  ) {
    const x = Math.max(12, Math.min(88, ((longitude + 180) / 360) * 76 + 12));
    const y = Math.max(15, Math.min(85, ((90 - latitude) / 180) * 70 + 15));
    return { x: Number(x.toFixed(2)), y: Number(y.toFixed(2)) };
  }

  let hash = 2166136261;
  for (let i = 0; i < id.length; i += 1) {
    hash ^= id.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  const x = 18 + (Math.abs(hash) % 64);
  const y = 18 + (Math.abs(hash >> 8) % 60);
  return { x, y };
}

export function formatMemoryGpsLabel(latitude?: number | null, longitude?: number | null): string {
  if (
    typeof latitude === 'number' &&
    typeof longitude === 'number' &&
    Number.isFinite(latitude) &&
    Number.isFinite(longitude)
  ) {
    return `${latitude.toFixed(6)}, ${longitude.toFixed(6)}`;
  }
  return 'Chưa có GPS (Unknown)';
}

export function adaptServerMemoryToView(m: MemorySummaryResponse | MemoryDetailResponse): MemoryLocation {
  const firstImage = m.images?.[0]?.contentUrl ?? ('coverImageUrl' in m ? m.coverImageUrl : null) ?? '';
  return {
    id: m.id,
    name: m.title,
    location: m.locationName?.trim() || 'Chưa ghi địa điểm',
    date: formatDateOnlyDisplay(m.memoryDate),
    rawDate: m.memoryDate,
    image: firstImage,
    type: m.type === 'Wishlist' ? 'wishlist' : 'visited',
    description: m.note ?? undefined,
    coordinates: deriveMapPinCoordinates(m.id, m.latitude, m.longitude),
    latitude: m.latitude ?? null,
    longitude: m.longitude ?? null,
    visibility: m.visibility === 'Private' ? 'Private' : 'CoupleOnly',
    createdByUserId: m.createdByUserId,
    images: m.images ?? [],
    isFavorite: m.isFavorite,
  };
}

export function adaptServerCoupleToView(
  profile: CurrentProfileResponse,
  currentCouple: CurrentCoupleResponse | CoupleDetailResponse | null,
  isHistoricalReadOnly = false,
): Couple {
  if (!currentCouple) {
    return {
      name1: profile.displayName,
      name2: '',
      startDate: '',
      avatar1: profile.avatarUrl ?? '',
      avatar2: '',
      id1: profile.auraId,
      id2: '',
      isConnected: false,
      profileCompleted: Boolean(profile.bio || profile.birthDate || profile.avatarFileId),
    };
  }

  const self = currentCouple.members.find((m) => m.userId === profile.id);
  const partner = currentCouple.members.find((m) => m.userId !== profile.id);

  return {
    coupleId: currentCouple.id,
    name1: self?.displayName ?? profile.displayName,
    name2: partner?.displayName ?? 'Người ấy',
    startDate: currentCouple.relationshipStartDate,
    avatar1: self?.avatarUrl ?? profile.avatarUrl ?? '',
    avatar2: partner?.avatarUrl ?? '',
    id1: profile.auraId,
    id2: '',
    isConnected: !isHistoricalReadOnly && currentCouple.status === 'Active',
    daysTogether: currentCouple.daysTogether,
    coupleStatus: currentCouple.status,
    endedAt: 'endedAt' in currentCouple ? currentCouple.endedAt ?? null : null,
    profileCompleted: true,
  };
}

export function formatMoney(amount: number, currencyCode = 'VND'): string {
  const code = (currencyCode || 'VND').toUpperCase();
  if (code === 'VND') {
    return `${amount.toLocaleString('vi-VN')} VND`;
  }
  try {
    return new Intl.NumberFormat('vi-VN', {
      style: 'currency',
      currency: code,
      maximumFractionDigits: 2,
    }).format(amount);
  } catch {
    return `${amount.toLocaleString('vi-VN')} ${code}`;
  }
}

export function getAllowedDatePlanTransitions(status: DatePlanStatus | string): DatePlanStatus[] {
  switch (status) {
    case 'Draft':
      return ['Planned', 'Cancelled', 'Archived'];
    case 'Planned':
      return ['Done', 'Cancelled', 'Archived'];
    case 'Done':
      return ['Archived'];
    case 'Cancelled':
      return ['Archived'];
    default:
      return [];
  }
}

export const DATE_PLAN_STATUS_LABELS: Record<string, string> = {
  Draft: 'Bản nháp',
  Planned: 'Đã lên lịch',
  Done: 'Đã hoàn thành',
  Cancelled: 'Đã hủy',
  Archived: 'Đã lưu trữ',
};

export const DISCONNECTION_STATUS_LABELS: Record<string, string> = {
  PendingPartnerApproval: 'Đang chờ người ấy phản hồi',
  PartnerApproved: 'Đã đồng ý hủy ghép đôi',
  PartnerRejected: 'Người ấy chưa đồng ý hủy ghép đôi',
  PendingAdminReview: 'Đang chờ Admin xem xét',
  AdminApproved: 'Admin đã xác nhận hủy ghép đôi',
  AdminRejected: 'Admin chưa chấp thuận yêu cầu',
  Withdrawn: 'Đã rút yêu cầu',
  Expired: 'Yêu cầu đã hết hạn',
};
