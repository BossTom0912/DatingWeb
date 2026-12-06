export const DEFAULT_TIMEZONE = 'Asia/Ho_Chi_Minh';
const DEFAULT_TIMEZONE_FALLBACK_OFFSET_MINUTES = 7 * 60;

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

function getTimeZoneOffsetMinutesAtUtc(utcDate: Date, timeZone: string): number | null {
  try {
    const parts = new Intl.DateTimeFormat('en-US', {
      timeZone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hourCycle: 'h23',
    }).formatToParts(utcDate);

    const readPart = (type: Intl.DateTimeFormatPartTypes) =>
      Number(parts.find((p) => p.type === type)?.value);

    const year = readPart('year');
    const month = readPart('month');
    const day = readPart('day');
    const hour = readPart('hour');
    const minute = readPart('minute');
    const second = readPart('second');

    if ([year, month, day, hour, minute, second].some((v) => Number.isNaN(v))) {
      return null;
    }

    const asUtcMs = Date.UTC(year, month - 1, day, hour, minute, second);
    return Math.round((asUtcMs - utcDate.getTime()) / 60_000);
  } catch {
    return null;
  }
}

/**
 * Convert a YYYY-MM-DD date and HH:mm time in the target IANA timezone (default `Asia/Ho_Chi_Minh`)
 * or explicit UTC offset (e.g. `+07:00`, `Z`) into a UTC ISO 8601 string.
 */
export function localDateAndTimeToUtcIso(
  dateOnly: string,
  timeHHmm: string,
  timeZoneOrOffset: string = DEFAULT_TIMEZONE,
): string | null {
  const d = dateOnly.trim();
  const t = normalizeTimeToHHmmss(timeHHmm);
  if (!/^\d{4}-\d{2}-\d{2}$/.test(d) || !t) return null;

  const targetZone = timeZoneOrOffset.trim() || DEFAULT_TIMEZONE;
  if (targetZone === 'Z' || /^[+-]\d{2}:\d{2}$/.test(targetZone)) {
    const parsed = new Date(`${d}T${t}${targetZone}`);
    return Number.isNaN(parsed.getTime()) ? null : parsed.toISOString();
  }

  const [yearStr, monthStr, dayStr] = d.split('-');
  const [hourStr, minuteStr, secondStr] = t.split(':');
  const wallUtcMs = Date.UTC(
    Number(yearStr),
    Number(monthStr) - 1,
    Number(dayStr),
    Number(hourStr),
    Number(minuteStr),
    Number(secondStr),
  );
  if (Number.isNaN(wallUtcMs)) return null;

  // Iterative offset resolution handles arbitrary IANA timezones accurately, including DST boundaries.
  const initialOffsetMin = getTimeZoneOffsetMinutesAtUtc(new Date(wallUtcMs), targetZone);
  if (initialOffsetMin === null) {
    const fallbackUtc = new Date(wallUtcMs - DEFAULT_TIMEZONE_FALLBACK_OFFSET_MINUTES * 60_000);
    return Number.isNaN(fallbackUtc.getTime()) ? null : fallbackUtc.toISOString();
  }

  let resolvedMs = wallUtcMs - initialOffsetMin * 60_000;
  const refinedOffsetMin = getTimeZoneOffsetMinutesAtUtc(new Date(resolvedMs), targetZone);
  if (refinedOffsetMin !== null && refinedOffsetMin !== initialOffsetMin) {
    resolvedMs = wallUtcMs - refinedOffsetMin * 60_000;
  }

  const parsed = new Date(resolvedMs);
  return Number.isNaN(parsed.getTime()) ? null : parsed.toISOString();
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
