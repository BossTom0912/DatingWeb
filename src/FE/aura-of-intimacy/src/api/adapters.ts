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

const FRIENDLY_API_ERROR_MESSAGES: Record<string, string> = {
  COUPLE_CONCURRENCY_CONFLICT:
    '[COUPLE_CONCURRENCY_CONFLICT] Thông tin cặp đôi vừa được cập nhật ở nơi khác. Vui lòng tải lại dữ liệu mới nhất trước khi thử lại.',
  DATE_PLAN_CONCURRENCY_CONFLICT:
    '[DATE_PLAN_CONCURRENCY_CONFLICT] Kế hoạch hẹn hò vừa được thay đổi ở nơi khác. Vui lòng tải lại dữ liệu mới nhất trước khi lưu thay đổi.',
  FOOD_ITEM_CONCURRENCY_CONFLICT:
    '[FOOD_ITEM_CONCURRENCY_CONFLICT] Danh sách món ăn vừa được cập nhật ở nơi khác. Vui lòng tải lại dữ liệu mới nhất trước khi thử lại.',
  MEMORY_CONCURRENCY_CONFLICT:
    '[MEMORY_CONCURRENCY_CONFLICT] Kỷ niệm này vừa được chỉnh sửa ở nơi khác. Vui lòng tải lại dữ liệu mới nhất trước khi tiếp tục.',
  FILE_CONCURRENCY_CONFLICT:
    '[FILE_CONCURRENCY_CONFLICT] Tệp tin vừa bị thay đổi bởi thao tác khác. Vui lòng tải lại dữ liệu mới nhất rồi thử lại.',
  INVITATION_ACCEPT_CONCURRENCY_CONFLICT:
    '[INVITATION_ACCEPT_CONCURRENCY_CONFLICT] Lời mời ghép đôi vừa được xử lý hoặc thay đổi trạng thái. Vui lòng tải lại danh sách lời mời mới nhất.',
  REPORT_CONCURRENCY_CONFLICT:
    '[REPORT_CONCURRENCY_CONFLICT] Báo cáo vi phạm này vừa được xử lý ở nơi khác. Vui lòng tải lại dữ liệu mới nhất trước khi thao tác tiếp.',
  SUPPORT_TICKET_CONCURRENCY_CONFLICT:
    '[SUPPORT_TICKET_CONCURRENCY_CONFLICT] Phiếu hỗ trợ này vừa được cập nhật ở nơi khác. Vui lòng tải lại dữ liệu mới nhất trước khi thao tác tiếp.',
  AUTH_PERMISSION_REQUIRED:
    '[AUTH_PERMISSION_REQUIRED] Bạn không có quyền thực hiện thao tác hoặc tải tệp này. Vui lòng kiểm tra lại quyền tài khoản của bạn.',
  REPORT_TARGET_NOT_FOUND:
    '[REPORT_TARGET_NOT_FOUND] Không thể gửi báo cáo vì người dùng này không phải đối tác hiện tại, đối tác cũ hoặc người tham gia lời mời ghép đôi hợp lệ của bạn.',
};

export function formatApiErrorMessage(error: unknown, fallback: string): string {
  if (error instanceof ApiRequestError) {
    if (error.code === 'COMMON_RATE_LIMITED' || error.status === 429) {
      const detailSeconds = error.details?.retryAfterSeconds;
      const parsedDetailSeconds =
        typeof detailSeconds === 'number' && Number.isFinite(detailSeconds) && detailSeconds > 0
          ? Math.ceil(detailSeconds)
          : typeof detailSeconds === 'string' && Number.isFinite(Number(detailSeconds)) && Number(detailSeconds) > 0
            ? Math.ceil(Number(detailSeconds))
            : null;
      const waitSeconds = error.retryAfterSeconds ?? parsedDetailSeconds;
      if (waitSeconds && waitSeconds > 0) {
        return `Bạn thao tác quá nhanh. Vui lòng đợi ${waitSeconds} giây rồi thử lại nhé.`;
      }
      return 'Bạn thao tác quá nhanh. Vui lòng đợi ít phút rồi thử lại nhé.';
    }
    if (error.code === 'AUTH_PASSWORD_RESET_CODE_INVALID') {
      return 'Mã xác nhận đặt lại mật khẩu không chính xác. Vui lòng kiểm tra lại 6 chữ số trong email.';
    }
    if (error.code === 'AUTH_PASSWORD_RESET_CODE_EXPIRED') {
      return 'Mã xác nhận đã hết hiệu lực. Vui lòng bấm gửi lại mã mới để tiếp tục.';
    }
    if (error.code === 'AUTH_PASSWORD_RESET_TOO_MANY_ATTEMPTS') {
      return 'Bạn đã nhập sai mã xác nhận quá nhiều lần. Vui lòng yêu cầu gửi mã mới để đặt lại mật khẩu.';
    }
    if (error.code === 'AUTH_PASSWORD_RESET_RESEND_TOO_SOON') {
      return 'Mã xác nhận vừa được gửi gần đây. Vui lòng đợi thêm ít giây trước khi yêu cầu gửi lại.';
    }
    if (error.code === 'AUTH_CURRENT_PASSWORD_INVALID') {
      return 'Mật khẩu hiện tại chưa chính xác. Vui lòng kiểm tra và nhập lại.';
    }
    if (error.code === 'AUTH_NEW_PASSWORD_SAME_AS_CURRENT') {
      return 'Mật khẩu mới phải khác với mật khẩu bạn đang sử dụng.';
    }
    if (error.code === 'COUPLE_DISCONNECTION_COOLDOWN_ACTIVE' && error.details?.nextAllowedAt) {
      const nextTime = formatUtcDateTime(String(error.details.nextAllowedAt));
      return `[${error.code}] Bạn đang trong thời gian chờ sau lần từ chối trước. Có thể gửi lại sau: ${nextTime}.`;
    }
    if (error.code === 'PIGGY_GOAL_CURRENCY_LOCKED') {
      return `[${error.code}] Không thể thay đổi đơn vị tiền tệ vì mục tiêu Heo Đất liên kết đã có giao dịch.`;
    }
    if (error.code === 'PIGGY_GOAL_HAS_TRANSACTIONS') {
      return `[${error.code}] Không thể xóa ngân sách khi mục tiêu Heo Đất liên kết đã có giao dịch hoặc số dư tiết kiệm.`;
    }
    if (error.code === 'PIGGY_GOAL_LINKED_TO_ACTIVE_DATE_PLAN') {
      return `[${error.code}] Mục tiêu Heo Đất đang đồng bộ với kế hoạch hẹn hò đang hoạt động. Vui lòng chỉnh sửa ngân sách từ tab Kế hoạch.`;
    }
    if (
      error.code === 'PIGGY_TARGET_BELOW_CURRENT_AMOUNT' ||
      error.code === 'DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT' ||
      error.code === 'PIGGY_TARGET_BELOW_CURRENT' ||
      error.code === 'PIGGY_BUDGET_BELOW_CURRENT' ||
      error.code === 'PIGGY_AMOUNT_BELOW_CURRENT' ||
      (error.code === 'VALIDATION_OUT_OF_RANGE' &&
        (error.field === 'budgetAmount' || error.field === 'targetAmount') &&
        /current|saved|balance/i.test(error.message))
    ) {
      return `[${error.code}] Ngân sách / mục tiêu mới không thể thấp hơn số tiền đã tiết kiệm trong Heo Đất.`;
    }
    const mappedMessage = FRIENDLY_API_ERROR_MESSAGES[error.code];
    if (mappedMessage) {
      return mappedMessage;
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
