const DEFAULT_TIMEZONE = 'Asia/Ho_Chi_Minh';

/**
 * Return today's YYYY-MM-DD in local browser calendar without UTC shift.
 */
export function getLocalDateOnlyToday(): string {
  const now = new Date();
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

/**
 * Format a DateOnly string (YYYY-MM-DD) for display (DD/MM/YYYY) purely via string manipulation,
 * avoiding timezone day-shifting bugs from `new Date("YYYY-MM-DD")`.
 */
export function formatDateOnlyDisplay(dateOnly?: string | null): string {
  if (!dateOnly) return '—';
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(dateOnly.trim());
  if (!match) return dateOnly;
  return `${match[3]}/${match[2]}/${match[1]}`;
}

/**
 * Format a UTC ISO datetime string into local / target IANA timezone display.
 */
export function formatUtcDateTime(
  utcIso?: string | null,
  timeZone: string = DEFAULT_TIMEZONE,
  options?: Intl.DateTimeFormatOptions,
): string {
  if (!utcIso) return '—';
  const parsed = new Date(utcIso);
  if (Number.isNaN(parsed.getTime())) return utcIso;

  try {
    return new Intl.DateTimeFormat('vi-VN', {
      timeZone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      hour12: false,
      ...options,
    }).format(parsed);
  } catch {
    return parsed.toLocaleString('vi-VN');
  }
}

/**
 * Extract local HH:mm (for <input type="time">) from a UTC ISO datetime string in the given timezone.
 */
export function extractTimeInputFromUtc(utcIso?: string | null, timeZone: string = DEFAULT_TIMEZONE): string {
  if (!utcIso) return '18:00';
  const parsed = new Date(utcIso);
  if (Number.isNaN(parsed.getTime())) return '18:00';

  try {
    const parts = new Intl.DateTimeFormat('en-GB', {
      timeZone,
      hour: '2-digit',
      minute: '2-digit',
      hour12: false,
    }).formatToParts(parsed);
    const hour = parts.find((p) => p.type === 'hour')?.value ?? '18';
    const minute = parts.find((p) => p.type === 'minute')?.value ?? '00';
    return `${hour}:${minute}`;
  } catch {
    return `${String(parsed.getHours()).padStart(2, '0')}:${String(parsed.getMinutes()).padStart(2, '0')}`;
  }
}

/**
 * Convert a local YYYY-MM-DD date and HH:mm time (assumed in browser local or +07:00) into UTC ISO 8601 string.
 */
export function localDateAndTimeToUtcIso(dateOnly: string, timeHHmm: string, offset = '+07:00'): string | null {
  const d = dateOnly.trim();
  const t = normalizeTimeToHHmmss(timeHHmm);
  if (!/^\d{4}-\d{2}-\d{2}$/.test(d) || !t) return null;

  const isoWithOffset = `${d}T${t}${offset}`;
  const parsed = new Date(isoWithOffset);
  if (Number.isNaN(parsed.getTime())) return null;
  return parsed.toISOString();
}

/**
 * Normalize HH:mm or HH:mm:ss to HH:mm:ss.
 */
export function normalizeTimeToHHmmss(raw?: string | null): string | null {
  if (!raw) return null;
  const trimmed = raw.trim();
  if (/^\d{2}:\d{2}:\d{2}$/.test(trimmed)) return trimmed;
  if (/^\d{2}:\d{2}$/.test(trimmed)) return `${trimmed}:00`;
  return null;
}

/**
 * Format HH:mm:ss into HH:mm for UI display.
 */
export function formatTimeShort(hhmmss?: string | null): string {
  if (!hhmmss) return '';
  const match = /^(\d{2}:\d{2})/.exec(hhmmss.trim());
  return match ? match[1] : hhmmss;
}

/**
 * Format a UTC ISO string into Vietnamese "Thứ X, ngày D tháng M" label.
 */
export function formatFriendlyDayMonth(utcIso?: string | null, timeZone: string = DEFAULT_TIMEZONE): string {
  if (!utcIso) return '—';
  const parsed = new Date(utcIso);
  if (Number.isNaN(parsed.getTime())) return utcIso;
  try {
    const weekday = new Intl.DateTimeFormat('vi-VN', { timeZone, weekday: 'long' }).format(parsed);
    const day = new Intl.DateTimeFormat('vi-VN', { timeZone, day: 'numeric' }).format(parsed);
    const month = new Intl.DateTimeFormat('vi-VN', { timeZone, month: 'numeric' }).format(parsed);
    const cap = weekday.charAt(0).toUpperCase() + weekday.slice(1);
    return `${cap}, ngày ${day} tháng ${month}`;
  } catch {
    return parsed.toLocaleDateString('vi-VN');
  }
}
