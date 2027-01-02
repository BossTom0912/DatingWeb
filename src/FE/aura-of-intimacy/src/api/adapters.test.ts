import { describe, expect, it } from 'vitest';
import { formatApiErrorMessage } from './adapters';
import { ApiRequestError } from './types';

describe('formatApiErrorMessage', () => {
  it('formats HTTP 429 and COMMON_RATE_LIMITED with explicit Retry-After seconds', () => {
    const errWithRetryAfter = new ApiRequestError(
      'COMMON_RATE_LIMITED',
      'Too many requests',
      429,
      null,
      null,
      false,
      45,
    );
    expect(formatApiErrorMessage(errWithRetryAfter, 'Fallback')).toBe(
      'Bạn thao tác quá nhanh. Vui lòng đợi 45 giây rồi thử lại nhé.',
    );

    const errWithDetailSeconds = new ApiRequestError(
      'API_HTTP_429',
      'Rate limit exceeded',
      429,
      null,
      { retryAfterSeconds: '12.2' },
      false,
      null,
    );
    expect(formatApiErrorMessage(errWithDetailSeconds, 'Fallback')).toBe(
      'Bạn thao tác quá nhanh. Vui lòng đợi 13 giây rồi thử lại nhé.',
    );

    const errWithoutSeconds = new ApiRequestError('COMMON_RATE_LIMITED', 'Slow down', 429);
    expect(formatApiErrorMessage(errWithoutSeconds, 'Fallback')).toBe(
      'Bạn thao tác quá nhanh. Vui lòng đợi ít phút rồi thử lại nhé.',
    );
  });

  it('formats all 8 *_CONCURRENCY_CONFLICT codes with friendly Vietnamese reload guidance', () => {
    const conflictCodes = [
      'COUPLE_CONCURRENCY_CONFLICT',
      'DATE_PLAN_CONCURRENCY_CONFLICT',
      'FOOD_ITEM_CONCURRENCY_CONFLICT',
      'MEMORY_CONCURRENCY_CONFLICT',
      'FILE_CONCURRENCY_CONFLICT',
      'INVITATION_ACCEPT_CONCURRENCY_CONFLICT',
      'REPORT_CONCURRENCY_CONFLICT',
      'SUPPORT_TICKET_CONCURRENCY_CONFLICT',
    ] as const;

    for (const code of conflictCodes) {
      const err = new ApiRequestError(code, 'Raw BE conflict message', 409);
      const formatted = formatApiErrorMessage(err, 'Fallback');
      expect(formatted).toContain(`[${code}]`);
      expect(formatted).toContain('tải lại');
      expect(formatted).not.toBe(`[${code}] Raw BE conflict message`);
    }
  });

  it('formats AUTH_PERMISSION_REQUIRED and REPORT_TARGET_NOT_FOUND with friendly Vietnamese messages', () => {
    const permErr = new ApiRequestError('AUTH_PERMISSION_REQUIRED', 'Forbidden', 403);
    const permMsg = formatApiErrorMessage(permErr, 'Fallback');
    expect(permMsg).toContain('[AUTH_PERMISSION_REQUIRED]');
    expect(permMsg).toContain('không có quyền');

    const reportTargetErr = new ApiRequestError('REPORT_TARGET_NOT_FOUND', 'Not found', 404);
    const reportTargetMsg = formatApiErrorMessage(reportTargetErr, 'Fallback');
    expect(reportTargetMsg).toContain('[REPORT_TARGET_NOT_FOUND]');
    expect(reportTargetMsg).toContain('đối tác');
  });

  it('preserves existing PIGGY_GOAL_CONCURRENCY_CONFLICT formatting used by PiggyBankScreen and E2E', () => {
    const piggyErr = new ApiRequestError(
      'PIGGY_GOAL_CONCURRENCY_CONFLICT',
      'Số dư mục tiêu đã thay đổi do giao dịch mới từ đối tác.',
      409,
    );
    expect(formatApiErrorMessage(piggyErr, 'Fallback')).toBe(
      '[PIGGY_GOAL_CONCURRENCY_CONFLICT] Số dư mục tiêu đã thay đổi do giao dịch mới từ đối tác.',
    );
  });

  it('handles AbortError, standard Error, and unknown fallback values safely', () => {
    expect(formatApiErrorMessage(new DOMException('Aborted', 'AbortError'), 'Fallback')).toBe('');
    expect(formatApiErrorMessage(new Error('Network down'), 'Fallback')).toBe('Network down');
    expect(formatApiErrorMessage({ unexpected: true }, 'Đã có lỗi')).toBe('[UI_UNEXPECTED_ERROR] Đã có lỗi');
  });
});
